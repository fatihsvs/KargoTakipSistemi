// KargoService/KargoServis.cs — Loglama + Korelasyon ID eklenmiş hali
using System;
using System.Collections.Generic;
using System.Data.SqlClient;
using System.ServiceModel;

namespace KargoService {
	[ServiceBehavior(
		InstanceContextMode = InstanceContextMode.PerCall,
		ConcurrencyMode = ConcurrencyMode.Single,
		Namespace = "http://kargoservice.com/v1")]
	public class KargoServis: IKargoServis {
		private static readonly string BaglantiDizesi =
			System.Configuration.ConfigurationManager
				  .ConnectionStrings["KargoDb"].ConnectionString;

		private const string SERVIS_ADI = "KargoServis";

		public KargoOlusturSonuc KargoOlustur(KargoOlusturIstek istek) {
			string korId = KorelasyonHelper.YeniKorelasyonId();
			KorelasyonHelper.Log(korId, SERVIS_ADI, "KargoOlustur",
				"İstek alındı. AliciAdi=" + (istek?.AliciAdi ?? "null"));

			if (istek == null || string.IsNullOrEmpty(istek.AliciAdi)) {
				KorelasyonHelper.Log(korId, SERVIS_ADI, "KargoOlustur",
					"Geçersiz istek verisi.", "WARN");
				return new KargoOlusturSonuc { Basarili = false, Mesaj = "Geçersiz istek verisi." };
			}

			string takipNo = "KRG-" + DateTime.Now.ToString("yyMMdd") +
							 "-" + new Random().Next(10000, 99999);

			decimal ucret = UcretHesapla(istek.AgirlikKg, istek.KargoTuru);
			DateTime tahminiTeslim = TahminiTeslimHesapla(istek.KargoTuru);

			try {
				using (SqlConnection conn = new SqlConnection(BaglantiDizesi)) {
					conn.Open();
					string sql = @"INSERT INTO Kargolar
                        (TakipNo, GondericiAdi, GondericiAdres, GondericiTelefon,
                         AliciAdi, AliciAdres, AliciTelefon,
                         AgirlikKg, IcerikAciklama, BeyanDegeri, KargoTuru,
                         GuncelDurum, KargoUcreti, TahminiTeslim, OlusturmaTarihi)
                        VALUES
                        (@TakipNo,@GondericiAdi,@GondericiAdres,@GondericiTelefon,
                         @AliciAdi,@AliciAdres,@AliciTelefon,
                         @AgirlikKg,@IcerikAciklama,@BeyanDegeri,@KargoTuru,
                         @GuncelDurum,@KargoUcreti,@TahminiTeslim,@OlusturmaTarihi)";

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
						cmd.Parameters.AddWithValue("@KargoUcreti", ucret);
						cmd.Parameters.AddWithValue("@TahminiTeslim", tahminiTeslim);
						cmd.Parameters.AddWithValue("@OlusturmaTarihi", DateTime.Now);
						cmd.ExecuteNonQuery();
					}

					DurumKaydet(conn, takipNo, KargoDurum.Olusturuldu,
								"Kargo sisteme kaydedildi.", "Merkez");
				}

				KorelasyonHelper.Log(korId, SERVIS_ADI, "KargoOlustur",
					"Kargo oluşturuldu. TakipNo=" + takipNo + " Ucret=" + ucret);

				AsyncBildirimKuyrugu.Ekle(korId, takipNo, "KARGO_OLUSTURULDU",
					"Kargonuz sisteme alındı. Takip No: " + takipNo);

				return new KargoOlusturSonuc {
					Basarili = true,
					TakipNo = takipNo,
					Mesaj = "Kargo başarıyla oluşturuldu.",
					TahminiTeslimTarihi = tahminiTeslim,
					KargoUcreti = ucret
				};
			} catch (Exception ex) {
				KorelasyonHelper.LogHata(korId, SERVIS_ADI, "KargoOlustur", ex);
				return new KargoOlusturSonuc { Basarili = false, Mesaj = "Servis hatası: " + ex.Message };
			}
		}

		public KargoDurumSonuc KargoDurumSorgula(string takipNo) {
			string korId = KorelasyonHelper.YeniKorelasyonId();
			KorelasyonHelper.Log(korId, SERVIS_ADI, "KargoDurumSorgula",
				"Sorgu. TakipNo=" + takipNo);

			using (SqlConnection conn = new SqlConnection(BaglantiDizesi)) {
				conn.Open();
				string sql = @"SELECT TakipNo, GondericiAdi, AliciAdi, AliciAdres,
                                      GuncelDurum, OlusturmaTarihi, TeslimTarihi,
                                      KonumBilgisi, TeslimEdildi, IptalEdildi
                               FROM Kargolar WHERE TakipNo = @TakipNo";

				using (SqlCommand cmd = new SqlCommand(sql, conn)) {
					cmd.Parameters.AddWithValue("@TakipNo", takipNo);
					using (SqlDataReader dr = cmd.ExecuteReader()) {
						if (dr.Read()) {
							KorelasyonHelper.Log(korId, SERVIS_ADI, "KargoDurumSorgula",
								"Bulundu. Durum=" + dr["GuncelDurum"]);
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
			}
			return null;
		}

		public List<KargoDurumSonuc> KargoListele(string gondericiFirma) {
			string korId = KorelasyonHelper.YeniKorelasyonId();
			KorelasyonHelper.Log(korId, SERVIS_ADI, "KargoListele",
				"Liste isteği. Filtre=" + (gondericiFirma ?? "tümü"));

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
						while (dr.Read()) {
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
			}
			return liste;
		}

		public bool KargoDurumGuncelle(string takipNo, string yeniDurum, string aciklama) {
			string korId = KorelasyonHelper.YeniKorelasyonId();
			KorelasyonHelper.Log(korId, SERVIS_ADI, "KargoDurumGuncelle",
				"TakipNo=" + takipNo + " YeniDurum=" + yeniDurum);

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

				AsyncBildirimKuyrugu.Ekle(korId, takipNo, yeniDurum,
					"Kargo durumu güncellendi: " + yeniDurum);

				KorelasyonHelper.Log(korId, SERVIS_ADI, "KargoDurumGuncelle",
					"Durum güncellendi. TakipNo=" + takipNo);
				return true;
			}
		}

		public bool KargoIptal(string takipNo, string iptalNedeni) {
			string korId = KorelasyonHelper.YeniKorelasyonId();
			KorelasyonHelper.Log(korId, SERVIS_ADI, "KargoIptal",
				"TakipNo=" + takipNo + " Neden=" + iptalNedeni);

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
				DurumKaydet(conn, takipNo, KargoDurum.Iptal,
							"İptal nedeni: " + iptalNedeni, "");
				KorelasyonHelper.Log(korId, SERVIS_ADI, "KargoIptal",
					"Kargo iptal edildi. TakipNo=" + takipNo);
				return true;
			}
		}

		public List<KargoDurumGecmis> DurumGecmisiGetir(string takipNo) {
			string korId = KorelasyonHelper.YeniKorelasyonId();
			KorelasyonHelper.Log(korId, SERVIS_ADI, "DurumGecmisiGetir",
				"TakipNo=" + takipNo);

			var liste = new List<KargoDurumGecmis>();
			using (SqlConnection conn = new SqlConnection(BaglantiDizesi)) {
				conn.Open();
				string sql = @"SELECT Durum, Aciklama, Konum, Tarih
                               FROM KargoDurumGecmisi
                               WHERE TakipNo = @TakipNo ORDER BY Tarih ASC";

				using (SqlCommand cmd = new SqlCommand(sql, conn)) {
					cmd.Parameters.AddWithValue("@TakipNo", takipNo);
					using (SqlDataReader dr = cmd.ExecuteReader()) {
						while (dr.Read()) {
							liste.Add(new KargoDurumGecmis {
								Durum = dr["Durum"].ToString(),
								Aciklama = dr["Aciklama"].ToString(),
								Konum = dr["Konum"].ToString(),
								Tarih = Convert.ToDateTime(dr["Tarih"])
							});
						}
					}
				}
			}
			return liste;
		}

		public KullaniciDogrulamaSonuc KullaniciDogrula(string kullaniciAdi, string sifre) {
			string korId = KorelasyonHelper.YeniKorelasyonId();
			KorelasyonHelper.Log(korId, SERVIS_ADI, "KullaniciDogrula",
				"Giriş denemesi. KullaniciAdi=" + kullaniciAdi);
			try {
				using (SqlConnection conn = new SqlConnection(BaglantiDizesi)) {
					conn.Open();
					string sql = @"SELECT KullaniciAdi, Rol FROM Kullanicilar
                                   WHERE KullaniciAdi = @K AND Sifre = @S AND Aktif = 1";
					using (SqlCommand cmd = new SqlCommand(sql, conn)) {
						cmd.Parameters.AddWithValue("@K", kullaniciAdi);
						cmd.Parameters.AddWithValue("@S", sifre);
						using (SqlDataReader dr = cmd.ExecuteReader()) {
							if (dr.Read()) {
								KorelasyonHelper.Log(korId, SERVIS_ADI, "KullaniciDogrula",
									"Giriş başarılı. Rol=" + dr["Rol"]);
								return new KullaniciDogrulamaSonuc {
									Basarili = true,
									KullaniciAdi = dr["KullaniciAdi"].ToString(),
									Rol = dr["Rol"].ToString(),
									Mesaj = "Giriş başarılı."
								};
							}
						}
					}
				}
			} catch (Exception ex) {
				KorelasyonHelper.LogHata(korId, SERVIS_ADI, "KullaniciDogrula", ex);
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

		private decimal UcretHesapla(decimal agirlik, string kargoTuru) {
			decimal birimUcret = kargoTuru == "HIZLI" ? 15m : kargoTuru == "GECE" ? 20m : 10m;
			return Math.Max(birimUcret, agirlik * birimUcret);
		}

		private DateTime TahminiTeslimHesapla(string kargoTuru) {
			int gun = kargoTuru == "HIZLI" ? 1 : kargoTuru == "GECE" ? 0 : 3;
			return DateTime.Now.AddDays(gun);
		}
	}
}