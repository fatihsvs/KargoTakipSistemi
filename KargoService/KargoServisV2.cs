// KargoService/KargoServisV2.cs
using System;
using System.Collections.Generic;
using System.Data.SqlClient;
using System.ServiceModel;

namespace KargoService {
	[ServiceBehavior(
		InstanceContextMode = InstanceContextMode.PerCall,
		ConcurrencyMode = ConcurrencyMode.Single,
		Namespace = "http://kargoservice.com/v2")]
	public class KargoServisV2: IKargoServisV2 {
		private static readonly string BaglantiDizesi =
			System.Configuration.ConfigurationManager
				  .ConnectionStrings["KargoDb"].ConnectionString;

		private const string SERVIS_ADI = "KargoServisV2";

		public KargoOlusturSonucV2 KargoOlusturV2(KargoOlusturIstekV2 istek) {
			string korId = KorelasyonHelper.YeniKorelasyonId();
			KorelasyonHelper.Log(korId, SERVIS_ADI, "KargoOlusturV2",
				"V2 isteği alındı. AliciAdi=" + (istek?.AliciAdi ?? "null"));

			if (istek == null || string.IsNullOrEmpty(istek.AliciAdi))
				return new KargoOlusturSonucV2 { Basarili = false, Mesaj = "Geçersiz istek verisi." };

			string takipNo = "KRG-" + DateTime.Now.ToString("yyMMdd") +
							 "-" + new Random().Next(10000, 99999);

			decimal kargoUcreti = UcretHesapla(istek.AgirlikKg, istek.KargoTuru, istek.OncelikliTeslimat);
			decimal sigortaPrimi = istek.SigortaTutari > 0 ? Math.Round(istek.SigortaTutari * 0.005m, 2) : 0;
			decimal toplamUcret = kargoUcreti + sigortaPrimi;
			DateTime tahminiTeslim = TahminiTeslimHesapla(istek.KargoTuru, istek.OncelikliTeslimat);

			using (SqlConnection conn = new SqlConnection(BaglantiDizesi)) {
				conn.Open();
				string sql = @"INSERT INTO Kargolar
                    (TakipNo, GondericiAdi, GondericiAdres, GondericiTelefon,
                     AliciAdi, AliciAdres, AliciTelefon,
                     AgirlikKg, IcerikAciklama, BeyanDegeri, KargoTuru,
                     GuncelDurum, KargoUcreti, TahminiTeslim, OlusturmaTarihi,
                     OzelTalimat)
                    VALUES
                    (@TakipNo,@GondericiAdi,@GondericiAdres,@GondericiTelefon,
                     @AliciAdi,@AliciAdres,@AliciTelefon,
                     @AgirlikKg,@IcerikAciklama,@BeyanDegeri,@KargoTuru,
                     @GuncelDurum,@KargoUcreti,@TahminiTeslim,@OlusturmaTarihi,
                     @OzelTalimat)";

				using (SqlCommand cmd = new SqlCommand(sql, conn)) {
					cmd.Parameters.AddWithValue("@TakipNo", takipNo);
					cmd.Parameters.AddWithValue("@GondericiAdi", istek.GondericiAdi);
					cmd.Parameters.AddWithValue("@GondericiAdres", istek.GondericiAdres);
					cmd.Parameters.AddWithValue("@GondericiTelefon", istek.GondericiTelefon ?? "");
					cmd.Parameters.AddWithValue("@AliciAdi", istek.AliciAdi);
					cmd.Parameters.AddWithValue("@AliciAdres", istek.AliciAdres);
					cmd.Parameters.AddWithValue("@AliciTelefon", istek.AliciTelefon ?? "");
					cmd.Parameters.AddWithValue("@AgirlikKg", istek.AgirlikKg);
					cmd.Parameters.AddWithValue("@IcerikAciklama", istek.IcerikAciklama ?? "");
					cmd.Parameters.AddWithValue("@BeyanDegeri", istek.BeyanDegeri);
					cmd.Parameters.AddWithValue("@KargoTuru", istek.KargoTuru ?? "STANDART");
					cmd.Parameters.AddWithValue("@GuncelDurum", KargoDurum.Olusturuldu);
					cmd.Parameters.AddWithValue("@KargoUcreti", toplamUcret);
					cmd.Parameters.AddWithValue("@TahminiTeslim", tahminiTeslim);
					cmd.Parameters.AddWithValue("@OlusturmaTarihi", DateTime.Now);
					cmd.Parameters.AddWithValue("@OzelTalimat",
						string.IsNullOrEmpty(istek.OzelTalimat) ? (object)DBNull.Value : istek.OzelTalimat);
					cmd.ExecuteNonQuery();
				}

				DurumKaydet(conn, takipNo, KargoDurum.Olusturuldu,
					string.Format("Kargo sisteme kaydedildi. Sigorta: {0} TL, Öncelikli: {1}",
						sigortaPrimi, istek.OncelikliTeslimat ? "Evet" : "Hayır"), "Merkez");
			}

			KorelasyonHelper.Log(korId, SERVIS_ADI, "KargoOlusturV2",
				string.Format("V2 kargo oluşturuldu. TakipNo={0} Toplam={1}", takipNo, toplamUcret));

			AsyncBildirimKuyrugu.Ekle(korId, takipNo, "KARGO_OLUSTURULDU_V2",
				string.Format("V2 kargo alındı. TakipNo={0} Sigorta={1} Oncelik={2}",
					takipNo, sigortaPrimi, istek.OncelikliTeslimat ? "Evet" : "Hayır"));

			return new KargoOlusturSonucV2 {
				Basarili = true,
				TakipNo = takipNo,
				Mesaj = "Kargo v2 ile başarıyla oluşturuldu.",
				TahminiTeslimTarihi = tahminiTeslim,
				KargoUcreti = kargoUcreti,
				SigortaPrimi = sigortaPrimi,
				ToplamUcret = toplamUcret,
				OncelikSeviyesi = istek.OncelikliTeslimat ? "ONCELIKLI" : "NORMAL"
			};
		}

		public KargoDurumSonuc KargoDurumSorgula(string takipNo) {
			using (SqlConnection conn = new SqlConnection(BaglantiDizesi)) {
				conn.Open();
				string sql = @"SELECT TakipNo, GondericiAdi, AliciAdi, AliciAdres,
                                      GuncelDurum, OlusturmaTarihi, TeslimTarihi,
                                      KonumBilgisi, TeslimEdildi, IptalEdildi
                               FROM Kargolar WHERE TakipNo = @TakipNo";

				using (SqlCommand cmd = new SqlCommand(sql, conn)) {
					cmd.Parameters.AddWithValue("@TakipNo", takipNo);
					using (SqlDataReader dr = cmd.ExecuteReader()) {
						if (dr.Read())
							return new KargoDurumSonuc {
								TakipNo = dr["TakipNo"].ToString(),
								GondericiAdi = dr["GondericiAdi"].ToString(),
								AliciAdi = dr["AliciAdi"].ToString(),
								AliciAdres = dr["AliciAdres"].ToString(),
								GuncelDurum = dr["GuncelDurum"].ToString(),
								OlusturmaTarihi = Convert.ToDateTime(dr["OlusturmaTarihi"]),
								TeslimTarihi = dr["TeslimTarihi"] == DBNull.Value
													? (DateTime?)null
													: Convert.ToDateTime(dr["TeslimTarihi"]),
								KonumBilgisi = dr["KonumBilgisi"].ToString(),
								TeslimEdildi = Convert.ToBoolean(dr["TeslimEdildi"]),
								IptalEdildi = Convert.ToBoolean(dr["IptalEdildi"])
							};
					}
				}
			}
			return null;
		}

		public List<KargoDurumSonuc> KargoListele(string gondericiFirma) {
			var liste = new List<KargoDurumSonuc>();
			using (SqlConnection conn = new SqlConnection(BaglantiDizesi)) {
				conn.Open();
				string sql = @"SELECT TakipNo, GondericiAdi, AliciAdi, AliciAdres,
                                      GuncelDurum, OlusturmaTarihi, TeslimTarihi,
                                      KonumBilgisi, TeslimEdildi, IptalEdildi
                               FROM Kargolar
                               WHERE (@GondericiFirma IS NULL OR GondericiAdi LIKE '%' + @GondericiFirma + '%')
                               ORDER BY OlusturmaTarihi DESC";

				using (SqlCommand cmd = new SqlCommand(sql, conn)) {
					cmd.Parameters.AddWithValue("@GondericiFirma",
						string.IsNullOrEmpty(gondericiFirma) ? (object)DBNull.Value : gondericiFirma);
					using (SqlDataReader dr = cmd.ExecuteReader()) {
						while (dr.Read())
							liste.Add(new KargoDurumSonuc {
								TakipNo = dr["TakipNo"].ToString(),
								GondericiAdi = dr["GondericiAdi"].ToString(),
								AliciAdi = dr["AliciAdi"].ToString(),
								AliciAdres = dr["AliciAdres"].ToString(),
								GuncelDurum = dr["GuncelDurum"].ToString(),
								OlusturmaTarihi = Convert.ToDateTime(dr["OlusturmaTarihi"]),
								TeslimTarihi = dr["TeslimTarihi"] == DBNull.Value
													? (DateTime?)null
													: Convert.ToDateTime(dr["TeslimTarihi"]),
								KonumBilgisi = dr["KonumBilgisi"].ToString(),
								TeslimEdildi = Convert.ToBoolean(dr["TeslimEdildi"]),
								IptalEdildi = Convert.ToBoolean(dr["IptalEdildi"])
							});
					}
				}
			}
			return liste;
		}

		public bool KargoDurumGuncelle(string takipNo, string yeniDurum, string aciklama) {
			using (SqlConnection conn = new SqlConnection(BaglantiDizesi)) {
				conn.Open();
				bool teslimEdildi = (yeniDurum == KargoDurum.TeslimEdildi);
				string sql = @"UPDATE Kargolar
                               SET GuncelDurum = @YeniDurum,
                                   TeslimEdildi = @TeslimEdildi,
                                   TeslimTarihi = @TeslimTarihi
                               WHERE TakipNo = @TakipNo AND IptalEdildi = 0";

				using (SqlCommand cmd = new SqlCommand(sql, conn)) {
					cmd.Parameters.AddWithValue("@YeniDurum", yeniDurum);
					cmd.Parameters.AddWithValue("@TeslimEdildi", teslimEdildi);
					cmd.Parameters.AddWithValue("@TeslimTarihi",
						teslimEdildi ? (object)DateTime.Now : DBNull.Value);
					cmd.Parameters.AddWithValue("@TakipNo", takipNo);
					if (cmd.ExecuteNonQuery() == 0)
						return false;
				}
				DurumKaydet(conn, takipNo, yeniDurum, aciklama ?? yeniDurum, "");
				return true;
			}
		}

		public bool KargoIptal(string takipNo, string iptalNedeni) {
			using (SqlConnection conn = new SqlConnection(BaglantiDizesi)) {
				conn.Open();
				string sql = @"UPDATE Kargolar
                               SET IptalEdildi = 1, GuncelDurum = @Durum
                               WHERE TakipNo = @TakipNo AND TeslimEdildi = 0";
				using (SqlCommand cmd = new SqlCommand(sql, conn)) {
					cmd.Parameters.AddWithValue("@Durum", KargoDurum.Iptal);
					cmd.Parameters.AddWithValue("@TakipNo", takipNo);
					if (cmd.ExecuteNonQuery() == 0)
						return false;
				}
				DurumKaydet(conn, takipNo, KargoDurum.Iptal, "İptal: " + iptalNedeni, "");
				return true;
			}
		}

		public List<KargoDurumGecmis> DurumGecmisiGetir(string takipNo) {
			var liste = new List<KargoDurumGecmis>();
			using (SqlConnection conn = new SqlConnection(BaglantiDizesi)) {
				conn.Open();
				string sql = @"SELECT Durum, Aciklama, Konum, Tarih
                               FROM KargoDurumGecmisi
                               WHERE TakipNo = @TakipNo ORDER BY Tarih ASC";
				using (SqlCommand cmd = new SqlCommand(sql, conn)) {
					cmd.Parameters.AddWithValue("@TakipNo", takipNo);
					using (SqlDataReader dr = cmd.ExecuteReader())
						while (dr.Read())
							liste.Add(new KargoDurumGecmis {
								Durum = dr["Durum"].ToString(),
								Aciklama = dr["Aciklama"].ToString(),
								Konum = dr["Konum"].ToString(),
								Tarih = Convert.ToDateTime(dr["Tarih"])
							});
				}
			}
			return liste;
		}

		public KullaniciDogrulamaSonuc KullaniciDogrula(string kullaniciAdi, string sifre) {
			try {
				using (SqlConnection conn = new SqlConnection(BaglantiDizesi)) {
					conn.Open();
					string sql = @"SELECT KullaniciAdi, Rol FROM Kullanicilar
                                   WHERE KullaniciAdi = @K AND Sifre = @S AND Aktif = 1";
					using (SqlCommand cmd = new SqlCommand(sql, conn)) {
						cmd.Parameters.AddWithValue("@K", kullaniciAdi);
						cmd.Parameters.AddWithValue("@S", sifre);
						using (SqlDataReader dr = cmd.ExecuteReader())
							if (dr.Read())
								return new KullaniciDogrulamaSonuc {
									Basarili = true,
									KullaniciAdi = dr["KullaniciAdi"].ToString(),
									Rol = dr["Rol"].ToString(),
									Mesaj = "Giriş başarılı."
								};
					}
				}
			} catch (Exception ex) {
				return new KullaniciDogrulamaSonuc { Basarili = false, Mesaj = "Hata: " + ex.Message };
			}
			return new KullaniciDogrulamaSonuc { Basarili = false, Mesaj = "Kullanıcı adı veya şifre yanlış." };
		}

		private void DurumKaydet(SqlConnection conn, string takipNo,
								  string durum, string aciklama, string konum) {
			string sql = @"INSERT INTO KargoDurumGecmisi (TakipNo, Durum, Aciklama, Konum, Tarih)
                           VALUES (@TakipNo, @Durum, @Aciklama, @Konum, @Tarih)";
			using (SqlCommand cmd = new SqlCommand(sql, conn)) {
				cmd.Parameters.AddWithValue("@TakipNo", takipNo);
				cmd.Parameters.AddWithValue("@Durum", durum);
				cmd.Parameters.AddWithValue("@Aciklama", aciklama);
				cmd.Parameters.AddWithValue("@Konum", konum ?? "");
				cmd.Parameters.AddWithValue("@Tarih", DateTime.Now);
				cmd.ExecuteNonQuery();
			}
		}

		private decimal UcretHesapla(decimal agirlik, string kargoTuru, bool oncelikli) {
			decimal birimUcret = kargoTuru == "HIZLI" ? 15m : kargoTuru == "GECE" ? 20m : 10m;
			decimal ucret = Math.Max(birimUcret, agirlik * birimUcret);
			return oncelikli ? ucret * 1.5m : ucret;
		}

		private DateTime TahminiTeslimHesapla(string kargoTuru, bool oncelikli) {
			int gun = kargoTuru == "HIZLI" ? 1 : kargoTuru == "GECE" ? 0 : 3;
			return oncelikli ? DateTime.Now.AddHours(4) : DateTime.Now.AddDays(gun);
		}
	}
}