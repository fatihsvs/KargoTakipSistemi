// KargoWeb/Saga/SagaKuyrugu.cs
//
// Saga kaydı ve veritabanı yedek kuyruğu.
//   Üretici  : Yayinla()       → kaydı BEKLIYOR olarak yazar, mesajı RabbitMQ'ya gönderir
//                               (RabbitMQ'ya ulaşılamazsa kayıt tabloda bekler)
//   Tüketici : Sahiplen(id)    → RabbitMQ'dan gelen mesajın kaydını alır (BEKLIYOR → ISLENIYOR)
//              SiradakiniAl()  → yedek: RabbitMQ'dan gelmemiş kaydı tablodan alır
//   İkisi de kaydı tek bir atomik UPDATE ile sahiplenir: aynı saga iki yoldan gelse bile bir kez işlenir.
// Aynı tablo saga günlüğü olarak da kullanılır: her adım Adimlar sütununa eklenir.

using System;
using System.Collections.Generic;
using System.Configuration;
using System.Data.SqlClient;
using System.Globalization;

namespace KargoWeb.Saga {

	public class SagaAdimi {
		public string Tip { get; set; }      // OK | HATA | TELAFI | UYARI | BILGI
		public DateTime Zaman { get; set; }
		public string Metin { get; set; }
	}

	public class SagaKaydi {
		public int Id { get; set; }
		public string MesajTipi { get; set; }
		public string TakipNo { get; set; }
		public string OncekiKargoDurumu { get; set; }
		public string KuriyeNotu { get; set; }
		public string HataSimulasyonu { get; set; }
		public string KorelasyonId { get; set; }
		public string Durum { get; set; }
		public string IadeNo { get; set; }
		public DateTime OlusturmaTarihi { get; set; }
		public DateTime? TamamlanmaTarihi { get; set; }
		public List<SagaAdimi> Adimlar { get; set; }

		public bool DevamEdiyor {
			get { return Durum == SagaKuyrugu.Bekliyor || Durum == SagaKuyrugu.Isleniyor; }
		}
	}

	public static class SagaKuyrugu {
		public const string Bekliyor = "BEKLIYOR";
		public const string Isleniyor = "ISLENIYOR";
		public const string Tamamlandi = "TAMAMLANDI";
		public const string TelafiEdildi = "TELAFI_EDILDI";
		public const string Hata = "HATA";

		private const string Kolonlar =
			"Id, MesajTipi, TakipNo, OncekiKargoDurumu, KuriyeNotu, HataSimulasyonu, " +
			"KorelasyonId, Durum, Adimlar, IadeNo, OlusturmaTarihi, TamamlanmaTarihi";

		private const string TarihBicimi = "yyyy-MM-dd HH:mm:ss";

		private static string Baglanti {
			get { return ConfigurationManager.ConnectionStrings["KargoDb"].ConnectionString; }
		}

		// ── ÜRETİCİ ─────────────────────────────────────────────
		public static int Yayinla(string mesajTipi, string takipNo, string oncekiDurum,
		                          string kuriyeNotu, string hataSimulasyonu, string korelasyonId) {
			string ilkAdimlar =
				Satir("OK", "Adım 1 - KargoService: Kargo durumu TESLIM_EDILMEDI yapıldı (önceki durum: " + oncekiDurum + ")") +
				Satir("BILGI", "Saga kaydı veritabanına yazıldı (saga günlüğü)");

			int id;
			const string sql = @"INSERT INTO SagaKuyrugu
				(MesajTipi, TakipNo, OncekiKargoDurumu, KuriyeNotu, HataSimulasyonu, KorelasyonId, Durum, Adimlar)
				OUTPUT INSERTED.Id
				VALUES (@MesajTipi, @TakipNo, @Onceki, @Not, @Sim, @Kor, 'BEKLIYOR', @Adimlar)";

			using (var conn = new SqlConnection(Baglanti))
			using (var cmd = new SqlCommand(sql, conn)) {
				cmd.Parameters.AddWithValue("@MesajTipi", mesajTipi);
				cmd.Parameters.AddWithValue("@TakipNo", takipNo);
				cmd.Parameters.AddWithValue("@Onceki", BosIseNull(oncekiDurum));
				cmd.Parameters.AddWithValue("@Not", BosIseNull(kuriyeNotu));
				cmd.Parameters.AddWithValue("@Sim", BosIseNull(hataSimulasyonu));
				cmd.Parameters.AddWithValue("@Kor", BosIseNull(korelasyonId));
				cmd.Parameters.AddWithValue("@Adimlar", ilkAdimlar);
				conn.Open();
				id = (int)cmd.ExecuteScalar();
			}

			// Mesajı RabbitMQ'ya gönder. Ulaşılamazsa kullanıcıya hata verilmez:
			// kayıt BEKLIYOR olarak kalır ve saga tüketicisi onu veritabanı yedeğinden alır.
			if (RabbitMqKuyrugu.Tanimli) {
				string adimTipi, adimMetni;
				try {
					RabbitMqKuyrugu.Gonder(id, takipNo, mesajTipi, korelasyonId);
					adimTipi = "BILGI";
					adimMetni = "Mesaj RabbitMQ kuyruğuna gönderildi (" + RabbitMqKuyrugu.KuyrukAdi + ")";
				} catch (Exception ex) {
					adimTipi = "UYARI";
					adimMetni = "RabbitMQ'ya ulaşılamadı: " + RabbitMqKuyrugu.AsilNeden(ex) + ". Mesaj veritabanı yedek kuyruğundan işlenecek.";
				}
				try { AdimEkle(id, adimTipi, adimMetni); } catch { /* günlük satırı yazılamasa da saga sürer */ }
			}
			return id;
		}

		// ── TÜKETİCİ ────────────────────────────────────────────
		// RabbitMQ'dan gelen mesajın kaydını sahiplenir. Kayıt artık BEKLIYOR değilse
		// (yedek yoldan alınmış ya da işlenmişse) null döner ve mesaj tekrar işlenmez.
		public static SagaKaydi Sahiplen(int id) {
			string sql = @"
				UPDATE SagaKuyrugu WITH (ROWLOCK)
				SET Durum = 'ISLENIYOR', IslemeTarihi = GETDATE()
				OUTPUT " + InsertedKolonlar() + @"
				WHERE Id = @Id AND Durum = 'BEKLIYOR';";

			using (var conn = new SqlConnection(Baglanti))
			using (var cmd = new SqlCommand(sql, conn)) {
				cmd.Parameters.AddWithValue("@Id", id);
				conn.Open();
				using (var dr = cmd.ExecuteReader()) {
					return dr.Read() ? Oku(dr) : null;
				}
			}
		}

		// Yedek yol: sıradaki BEKLIYOR kaydı tablodan alır. enAzBeklemeSaniye > 0 ise yalnız
		// o kadar süredir bekleyen (yani RabbitMQ'dan gelmemiş) kayıtlar alınır.
		public static SagaKaydi SiradakiniAl(int enAzBeklemeSaniye = 0) {
			string sql = @"
				;WITH siradaki AS (
					SELECT TOP (1) * FROM SagaKuyrugu WITH (ROWLOCK, UPDLOCK, READPAST)
					WHERE Durum = 'BEKLIYOR'
					  AND OlusturmaTarihi <= DATEADD(SECOND, -@Bekleme, GETDATE())
					ORDER BY Id)
				UPDATE siradaki
				SET Durum = 'ISLENIYOR', IslemeTarihi = GETDATE()
				OUTPUT " + InsertedKolonlar() + ";";

			using (var conn = new SqlConnection(Baglanti))
			using (var cmd = new SqlCommand(sql, conn)) {
				cmd.Parameters.AddWithValue("@Bekleme", enAzBeklemeSaniye);
				conn.Open();
				using (var dr = cmd.ExecuteReader()) {
					return dr.Read() ? Oku(dr) : null;
				}
			}
		}

		public static void AdimEkle(int id, string tip, string metin) {
			const string sql = "UPDATE SagaKuyrugu SET Adimlar = ISNULL(Adimlar, N'') + @Satir WHERE Id = @Id";
			using (var conn = new SqlConnection(Baglanti))
			using (var cmd = new SqlCommand(sql, conn)) {
				cmd.Parameters.AddWithValue("@Satir", Satir(tip, metin));
				cmd.Parameters.AddWithValue("@Id", id);
				conn.Open();
				cmd.ExecuteNonQuery();
			}
		}

		public static void Bitir(int id, string durum, string iadeNo) {
			const string sql = @"UPDATE SagaKuyrugu
				SET Durum = @Durum, IadeNo = ISNULL(@IadeNo, IadeNo), TamamlanmaTarihi = GETDATE()
				WHERE Id = @Id";
			using (var conn = new SqlConnection(Baglanti))
			using (var cmd = new SqlCommand(sql, conn)) {
				cmd.Parameters.AddWithValue("@Durum", durum);
				cmd.Parameters.AddWithValue("@IadeNo", BosIseNull(iadeNo));
				cmd.Parameters.AddWithValue("@Id", id);
				conn.Open();
				cmd.ExecuteNonQuery();
			}
		}

		// Uygulama işlem ortasında kapandıysa yarım kalan kayıtlar sonsuza kadar
		// ISLENIYOR'da kalmasın diye açılışta HATA olarak işaretlenir.
		public static void YarimKalanlariKapat() {
			const string sql = @"UPDATE SagaKuyrugu
				SET Durum = 'HATA', TamamlanmaTarihi = GETDATE(),
				    Adimlar = ISNULL(Adimlar, N'') + @Satir
				WHERE Durum = 'ISLENIYOR'";
			using (var conn = new SqlConnection(Baglanti))
			using (var cmd = new SqlCommand(sql, conn)) {
				cmd.Parameters.AddWithValue("@Satir",
					Satir("UYARI", "Uygulama yeniden başladığı için işlem yarıda kaldı. Kargo ve iade durumunu kontrol edin."));
				conn.Open();
				cmd.ExecuteNonQuery();
			}
		}

		public static SagaKaydi SonKayit(string takipNo) {
			string sql = "SELECT TOP (1) " + Kolonlar + " FROM SagaKuyrugu WHERE TakipNo = @T ORDER BY Id DESC";
			using (var conn = new SqlConnection(Baglanti))
			using (var cmd = new SqlCommand(sql, conn)) {
				cmd.Parameters.AddWithValue("@T", takipNo);
				conn.Open();
				using (var dr = cmd.ExecuteReader()) {
					return dr.Read() ? Oku(dr) : null;
				}
			}
		}

		// ── YARDIMCILAR ─────────────────────────────────────────
		// Adimlar sütunu satır satır "TIP|yyyy-MM-dd HH:mm:ss|metin" biçiminde tutulur
		private static string Satir(string tip, string metin) {
			string temiz = (metin ?? "").Replace("\r", " ").Replace("\n", " ");
			return tip + "|" + DateTime.Now.ToString(TarihBicimi, CultureInfo.InvariantCulture) + "|" + temiz + "\n";
		}

		private static List<SagaAdimi> AdimlariAyristir(string ham) {
			var liste = new List<SagaAdimi>();
			if (string.IsNullOrEmpty(ham)) return liste;
			foreach (var satir in ham.Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries)) {
				var p = satir.Split(new[] { '|' }, 3);
				if (p.Length < 3) continue;
				DateTime zaman;
				DateTime.TryParseExact(p[1], TarihBicimi, CultureInfo.InvariantCulture, DateTimeStyles.None, out zaman);
				liste.Add(new SagaAdimi { Tip = p[0], Zaman = zaman, Metin = p[2] });
			}
			return liste;
		}

		private static SagaKaydi Oku(SqlDataReader dr) {
			return new SagaKaydi {
				Id = Convert.ToInt32(dr["Id"]),
				MesajTipi = dr["MesajTipi"].ToString(),
				TakipNo = dr["TakipNo"].ToString(),
				OncekiKargoDurumu = dr["OncekiKargoDurumu"] as string,
				KuriyeNotu = dr["KuriyeNotu"] as string,
				HataSimulasyonu = dr["HataSimulasyonu"] as string,
				KorelasyonId = dr["KorelasyonId"] as string,
				Durum = dr["Durum"].ToString(),
				IadeNo = dr["IadeNo"] as string,
				OlusturmaTarihi = Convert.ToDateTime(dr["OlusturmaTarihi"]),
				TamamlanmaTarihi = dr["TamamlanmaTarihi"] == DBNull.Value
					? (DateTime?)null : Convert.ToDateTime(dr["TamamlanmaTarihi"]),
				Adimlar = AdimlariAyristir(dr["Adimlar"] as string)
			};
		}

		// "Id, MesajTipi, ..." → "INSERTED.Id, INSERTED.MesajTipi, ..."
		private static string InsertedKolonlar() {
			var parcalar = Kolonlar.Split(',');
			for (int i = 0; i < parcalar.Length; i++)
				parcalar[i] = "INSERTED." + parcalar[i].Trim();
			return string.Join(", ", parcalar);
		}

		private static object BosIseNull(string deger) {
			return string.IsNullOrEmpty(deger) ? (object)DBNull.Value : deger;
		}
	}
}
