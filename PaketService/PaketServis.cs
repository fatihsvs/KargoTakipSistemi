using System;
using System.Collections.Generic;
using System.Data.SqlClient;
using System.ServiceModel;

namespace PaketService {
	// =============================================================
	// PAKET TAKİP SERVİSİ UYGULAMA SINIFI
	// Her metot korelasyon numarasıyla merkezi log klasörüne yazar
	// (KorelasyonHelper.cs).
	// =============================================================

	[ServiceBehavior(
		InstanceContextMode = InstanceContextMode.PerCall,
		ConcurrencyMode = ConcurrencyMode.Single,
		Namespace = "http://paketservis.com/v1")]
	public class PaketServis: IPaketServis {
		private const string SERVIS_ADI = "PaketServis";

		private static readonly string BaglantiDizesi =
			System.Configuration.ConfigurationManager
				  .ConnectionStrings["PaketDb"].ConnectionString;

		// -----------------------------------------------------------
		// 1. KONUM OLAYI EKLE
		// -----------------------------------------------------------
		public bool KonumOlayiEkle(KonumOlayi olay) {
			string korId = KorelasyonHelper.YeniKorelasyonId();
			KorelasyonHelper.Log(korId, SERVIS_ADI, "KonumOlayiEkle",
				"İstek alındı. TakipNo=" + (olay != null ? olay.TakipNo : "-") +
				", Olay=" + (olay != null ? olay.OlayTipi : "-"));

			if (olay == null || string.IsNullOrEmpty(olay.TakipNo)) {
				KorelasyonHelper.Log(korId, SERVIS_ADI, "KonumOlayiEkle",
					"Geçersiz istek: takip numarası boş.", "WARN");
				return false;
			}

			try {
				using (SqlConnection conn = new SqlConnection(BaglantiDizesi)) {
					conn.Open();
					string sql = @"INSERT INTO PaketKonumOlaylari
                        (TakipNo, OlayTipi, Konum, DepoKodu, OperatorAdi,
                         Aciklama, OlayZamani, Enlem, Boylam)
                        VALUES
                        (@TakipNo, @OlayTipi, @Konum, @DepoKodu, @OperatorAdi,
                         @Aciklama, @OlayZamani, @Enlem, @Boylam)";

					using (SqlCommand cmd = new SqlCommand(sql, conn)) {
						cmd.Parameters.AddWithValue("@TakipNo", olay.TakipNo);
						cmd.Parameters.AddWithValue("@OlayTipi", olay.OlayTipi ?? OlayTipi.Tara);
						cmd.Parameters.AddWithValue("@Konum", olay.Konum ?? "");
						cmd.Parameters.AddWithValue("@DepoKodu", olay.DepoKodu ?? "");
						cmd.Parameters.AddWithValue("@OperatorAdi", olay.OperatorAdi ?? "SİSTEM");
						cmd.Parameters.AddWithValue("@Aciklama", olay.Aciklama ?? "");
						cmd.Parameters.AddWithValue("@OlayZamani",
							olay.OlayZamani == default(DateTime) ? DateTime.Now : olay.OlayZamani);
						cmd.Parameters.AddWithValue("@Enlem", olay.Enlem);
						cmd.Parameters.AddWithValue("@Boylam", olay.Boylam);
						cmd.ExecuteNonQuery();
					}
				}
				KorelasyonHelper.Log(korId, SERVIS_ADI, "KonumOlayiEkle",
					"Konum olayı kaydedildi: " + olay.OlayTipi + " / " + olay.Konum);
				return true;
			} catch (Exception ex) {
				KorelasyonHelper.LogHata(korId, SERVIS_ADI, "KonumOlayiEkle", ex);
				throw;
			}
		}

		// -----------------------------------------------------------
		// 2. SON KONUM
		// -----------------------------------------------------------
		public PaketKonumSonuc SonKonumuGetir(string takipNo) {
			string korId = KorelasyonHelper.YeniKorelasyonId();
			KorelasyonHelper.Log(korId, SERVIS_ADI, "SonKonumuGetir", "İstek alındı. TakipNo=" + takipNo);

			try {
				using (SqlConnection conn = new SqlConnection(BaglantiDizesi)) {
					conn.Open();
					string sql = @"SELECT TOP 1 TakipNo, OlayTipi, Konum, DepoKodu,
                                                Aciklama, OlayZamani, Enlem, Boylam
                                   FROM PaketKonumOlaylari
                                   WHERE TakipNo = @TakipNo
                                   ORDER BY OlayZamani DESC";

					using (SqlCommand cmd = new SqlCommand(sql, conn)) {
						cmd.Parameters.AddWithValue("@TakipNo", takipNo);
						using (SqlDataReader dr = cmd.ExecuteReader()) {
							if (dr.Read()) {
								return new PaketKonumSonuc {
									TakipNo = dr["TakipNo"].ToString(),
									OlayTipi = dr["OlayTipi"].ToString(),
									Konum = dr["Konum"].ToString(),
									DepoKodu = dr["DepoKodu"].ToString(),
									Aciklama = dr["Aciklama"].ToString(),
									OlayZamani = Convert.ToDateTime(dr["OlayZamani"]),
									Enlem = Convert.ToDouble(dr["Enlem"]),
									Boylam = Convert.ToDouble(dr["Boylam"])
								};
							}
						}
					}
				}
				KorelasyonHelper.Log(korId, SERVIS_ADI, "SonKonumuGetir", "Konum kaydı yok. TakipNo=" + takipNo);
				return null;
			} catch (Exception ex) {
				KorelasyonHelper.LogHata(korId, SERVIS_ADI, "SonKonumuGetir", ex);
				throw;
			}
		}

		// -----------------------------------------------------------
		// 3. TÜM KONUMLAR (timeline)
		// -----------------------------------------------------------
		public List<PaketKonumSonuc> TumKonumlariGetir(string takipNo) {
			string korId = KorelasyonHelper.YeniKorelasyonId();
			KorelasyonHelper.Log(korId, SERVIS_ADI, "TumKonumlariGetir", "İstek alındı. TakipNo=" + takipNo);

			var liste = new List<PaketKonumSonuc>();
			try {
				using (SqlConnection conn = new SqlConnection(BaglantiDizesi)) {
					conn.Open();
					string sql = @"SELECT TakipNo, OlayTipi, Konum, DepoKodu,
                                          Aciklama, OlayZamani, Enlem, Boylam
                                   FROM PaketKonumOlaylari
                                   WHERE TakipNo = @TakipNo
                                   ORDER BY OlayZamani ASC";

					using (SqlCommand cmd = new SqlCommand(sql, conn)) {
						cmd.Parameters.AddWithValue("@TakipNo", takipNo);
						using (SqlDataReader dr = cmd.ExecuteReader()) {
							while (dr.Read()) {
								liste.Add(new PaketKonumSonuc {
									TakipNo = dr["TakipNo"].ToString(),
									OlayTipi = dr["OlayTipi"].ToString(),
									Konum = dr["Konum"].ToString(),
									DepoKodu = dr["DepoKodu"].ToString(),
									Aciklama = dr["Aciklama"].ToString(),
									OlayZamani = Convert.ToDateTime(dr["OlayZamani"]),
									Enlem = Convert.ToDouble(dr["Enlem"]),
									Boylam = Convert.ToDouble(dr["Boylam"])
								});
							}
						}
					}
				}
				KorelasyonHelper.Log(korId, SERVIS_ADI, "TumKonumlariGetir", liste.Count + " konum olayı döndü.");
				return liste;
			} catch (Exception ex) {
				KorelasyonHelper.LogHata(korId, SERVIS_ADI, "TumKonumlariGetir", ex);
				throw;
			}
		}

		// -----------------------------------------------------------
		// 4. BARKOD TARA (Depo operasyon noktası)
		// -----------------------------------------------------------
		public bool BarkodTarat(string barkod, string depoKodu, string operatorAdi) {
			string korId = KorelasyonHelper.YeniKorelasyonId();
			KorelasyonHelper.Log(korId, SERVIS_ADI, "BarkodTarat",
				"İstek alındı. Barkod=" + barkod + ", Depo=" + depoKodu);

			var olay = new KonumOlayi {
				TakipNo = barkod,
				OlayTipi = OlayTipi.Tara,
				DepoKodu = depoKodu,
				OperatorAdi = operatorAdi,
				Konum = depoKodu + " Deposu",
				Aciklama = "Barkod okuyucu ile tarandı.",
				OlayZamani = DateTime.Now
			};
			return KonumOlayiEkle(olay);
		}

		// -----------------------------------------------------------
		// 5. GÜNLÜK İSTATİSTİK
		// -----------------------------------------------------------
		public List<PaketIstatistik> GunlukIstatistik(DateTime tarih) {
			string korId = KorelasyonHelper.YeniKorelasyonId();
			KorelasyonHelper.Log(korId, SERVIS_ADI, "GunlukIstatistik",
				"İstek alındı. Tarih=" + tarih.ToString("yyyy-MM-dd"));

			var liste = new List<PaketIstatistik>();
			try {
				using (SqlConnection conn = new SqlConnection(BaglantiDizesi)) {
					conn.Open();
					string sql = @"SELECT OlayTipi AS Durum, DepoKodu, COUNT(*) AS Adet
                                   FROM PaketKonumOlaylari
                                   WHERE CAST(OlayZamani AS DATE) = @Tarih
                                   GROUP BY OlayTipi, DepoKodu
                                   ORDER BY Adet DESC";

					using (SqlCommand cmd = new SqlCommand(sql, conn)) {
						cmd.Parameters.AddWithValue("@Tarih", tarih.Date);
						using (SqlDataReader dr = cmd.ExecuteReader()) {
							while (dr.Read()) {
								liste.Add(new PaketIstatistik {
									Durum = dr["Durum"].ToString(),
									Adet = Convert.ToInt32(dr["Adet"]),
									DepoKodu = dr["DepoKodu"].ToString()
								});
							}
						}
					}
				}
				KorelasyonHelper.Log(korId, SERVIS_ADI, "GunlukIstatistik", liste.Count + " satır döndü.");
				return liste;
			} catch (Exception ex) {
				KorelasyonHelper.LogHata(korId, SERVIS_ADI, "GunlukIstatistik", ex);
				throw;
			}
		}
	}
}