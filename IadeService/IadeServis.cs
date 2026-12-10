// IadeService/IadeServis.cs — Loglama + Saga tamamlanmış hali
using System;
using System.Collections.Generic;
using System.Data.SqlClient;
using System.ServiceModel;

namespace IadeService {
	[ServiceBehavior(
		InstanceContextMode = InstanceContextMode.PerCall,
		ConcurrencyMode = ConcurrencyMode.Single,
		Namespace = "http://iadeservice.com/v1")]
	public class IadeServis: IIadeServis {
		private static readonly string BaglantiDizesi =
			System.Configuration.ConfigurationManager
				  .ConnectionStrings["IadeDb"].ConnectionString;

		private const string SERVIS_ADI = "IadeServis";

		// -----------------------------------------------------------
		// 1. İADE BAŞLAT — Saga Adım 1
		// -----------------------------------------------------------
		public IadeBaslatSonuc IadeBaslat(IadeBaslatIstek istek) {
			string korId = KorelasyonHelper.YeniKorelasyonId();
			KorelasyonHelper.Log(korId, SERVIS_ADI, "IadeBaslat",
				"SAGA-ADIM-2 başladı. TakipNo=" + istek?.TakipNo);

			if (istek == null || string.IsNullOrEmpty(istek.TakipNo))
				return new IadeBaslatSonuc { Basarili = false, Mesaj = "Geçersiz istek." };

			if (AcikIadeVarMi(istek.TakipNo)) {
				KorelasyonHelper.Log(korId, SERVIS_ADI, "IadeBaslat",
					"Zaten açık iade var.", "WARN");
				return new IadeBaslatSonuc {
					Basarili = false,
					Mesaj = "Bu kargo için zaten açık bir iade talebi bulunmaktadır."
				};
			}

			string iadeNo = "IAD-" + DateTime.Now.ToString("yyMMdd") +
							"-" + new Random().Next(10000, 99999);

			using (SqlConnection conn = new SqlConnection(BaglantiDizesi)) {
				conn.Open();
				using (SqlTransaction trn = conn.BeginTransaction()) {
					try {
						string sql = @"INSERT INTO Iadeler
                            (IadeNo, TakipNo, IadeNedeni, GuncelDurum,
                             OlusturmaTarihi, Tamamlandi)
                            VALUES
                            (@IadeNo, @TakipNo, @IadeNedeni, @GuncelDurum,
                             @OlusturmaTarihi, 0)";

						using (SqlCommand cmd = new SqlCommand(sql, conn, trn)) {
							cmd.Parameters.AddWithValue("@IadeNo", iadeNo);
							cmd.Parameters.AddWithValue("@TakipNo", istek.TakipNo);
							cmd.Parameters.AddWithValue("@IadeNedeni", istek.IadeNedeni ?? "TESLIM_EDILEMEDI");
							cmd.Parameters.AddWithValue("@GuncelDurum", IadeDurum.IadeBaslatildi);
							cmd.Parameters.AddWithValue("@OlusturmaTarihi", DateTime.Now);
							cmd.ExecuteNonQuery();
						}

						IadeLogKaydet(conn, trn, iadeNo, IadeDurum.IadeBaslatildi,
							"SAGA-ADIM-2: İade başlatıldı. KorID=" + korId,
							istek.KuriyeNotu ?? "");

						trn.Commit();
						KorelasyonHelper.Log(korId, SERVIS_ADI, "IadeBaslat",
							"SAGA-ADIM-2 tamamlandı. IadeNo=" + iadeNo);
					} catch (Exception ex) {
						trn.Rollback();
						KorelasyonHelper.LogHata(korId, SERVIS_ADI, "IadeBaslat", ex);
						return new IadeBaslatSonuc {
							Basarili = false,
							Mesaj = "İade başlatılamadı: " + ex.Message
						};
					}
				}
			}

			return new IadeBaslatSonuc {
				Basarili = true,
				IadeNo = iadeNo,
				Mesaj = "İade süreci başlatıldı.",
				TahminiGondericiIade = DateTime.Now.AddDays(5)
			};
		}

		// -----------------------------------------------------------
		// SAGA TELAFİ — İade Geri Al
		// -----------------------------------------------------------
		public bool IadeGeriAl(string takipNo, string neden) {
			string korId = KorelasyonHelper.YeniKorelasyonId();
			KorelasyonHelper.Log(korId, SERVIS_ADI, "IadeGeriAl",
				"SAGA-TELAFİ başladı. TakipNo=" + takipNo + " Neden=" + neden);

			using (SqlConnection conn = new SqlConnection(BaglantiDizesi)) {
				conn.Open();
				using (SqlTransaction trn = conn.BeginTransaction()) {
					try {
						string sql = @"UPDATE Iadeler
                                       SET GuncelDurum = 'SAGA_IPTAL',
                                           Tamamlandi  = 1
                                       WHERE TakipNo = @TakipNo
                                         AND Tamamlandi = 0";

						using (SqlCommand cmd = new SqlCommand(sql, conn, trn)) {
							cmd.Parameters.AddWithValue("@TakipNo", takipNo);
							if (cmd.ExecuteNonQuery() == 0) {
								trn.Rollback();
								KorelasyonHelper.Log(korId, SERVIS_ADI, "IadeGeriAl",
									"Geri alınacak iade bulunamadı.", "WARN");
								return false;
							}
						}

						string iadeNo = IadeNoGetir(conn, trn, takipNo);
						if (iadeNo != null)
							IadeLogKaydet(conn, trn, iadeNo, "SAGA_IPTAL",
								"SAGA-TELAFİ: İade geri alındı. Neden=" + neden, "");

						trn.Commit();
						KorelasyonHelper.Log(korId, SERVIS_ADI, "IadeGeriAl",
							"SAGA-TELAFİ tamamlandı. TakipNo=" + takipNo);
						return true;
					} catch (Exception ex) {
						trn.Rollback();
						KorelasyonHelper.LogHata(korId, SERVIS_ADI, "IadeGeriAl", ex);
						return false;
					}
				}
			}
		}

		// -----------------------------------------------------------
		// 2. İADE DURUM SORGULA
		// -----------------------------------------------------------
		public IadeDurumSonuc IadeDurumSorgula(string iadeNo) {
			string korId = KorelasyonHelper.YeniKorelasyonId();
			KorelasyonHelper.Log(korId, SERVIS_ADI, "IadeDurumSorgula", "IadeNo=" + iadeNo);

			using (SqlConnection conn = new SqlConnection(BaglantiDizesi)) {
				conn.Open();
				string sql = @"SELECT IadeNo, TakipNo, IadeNedeni, GuncelDurum,
                                      OlusturmaTarihi, IadeTarihi, Tamamlandi
                               FROM Iadeler WHERE IadeNo = @IadeNo";

				using (SqlCommand cmd = new SqlCommand(sql, conn)) {
					cmd.Parameters.AddWithValue("@IadeNo", iadeNo);
					using (SqlDataReader dr = cmd.ExecuteReader())
						if (dr.Read())
							return new IadeDurumSonuc {
								IadeNo = dr["IadeNo"].ToString(),
								TakipNo = dr["TakipNo"].ToString(),
								IadeNedeni = dr["IadeNedeni"].ToString(),
								GuncelDurum = dr["GuncelDurum"].ToString(),
								OlusturmaTarihi = Convert.ToDateTime(dr["OlusturmaTarihi"]),
								IadeTarihi = dr["IadeTarihi"] == DBNull.Value
													? (DateTime?)null
													: Convert.ToDateTime(dr["IadeTarihi"]),
								Tamamlandi = Convert.ToBoolean(dr["Tamamlandi"])
							};
				}
			}
			return null;
		}

		// -----------------------------------------------------------
		// 3. İADE DURUM GÜNCELLE
		// -----------------------------------------------------------
		public bool IadeDurumGuncelle(string iadeNo, string yeniDurum, string aciklama) {
			string korId = KorelasyonHelper.YeniKorelasyonId();
			KorelasyonHelper.Log(korId, SERVIS_ADI, "IadeDurumGuncelle",
				"IadeNo=" + iadeNo + " YeniDurum=" + yeniDurum);

			using (SqlConnection conn = new SqlConnection(BaglantiDizesi)) {
				conn.Open();
				bool tamamlandi = (yeniDurum == IadeDurum.IadeTamamlandi);
				string sql = @"UPDATE Iadeler
                               SET GuncelDurum = @YeniDurum,
                                   Tamamlandi  = @Tamamlandi,
                                   IadeTarihi  = @IadeTarihi
                               WHERE IadeNo = @IadeNo";

				using (SqlCommand cmd = new SqlCommand(sql, conn)) {
					cmd.Parameters.AddWithValue("@YeniDurum", yeniDurum);
					cmd.Parameters.AddWithValue("@Tamamlandi", tamamlandi);
					cmd.Parameters.AddWithValue("@IadeTarihi",
						tamamlandi ? (object)DateTime.Now : DBNull.Value);
					cmd.Parameters.AddWithValue("@IadeNo", iadeNo);
					if (cmd.ExecuteNonQuery() == 0)
						return false;
				}
				IadeLogKaydet(conn, null, iadeNo, yeniDurum, aciklama ?? yeniDurum, "");
				return true;
			}
		}

		// -----------------------------------------------------------
		// 4. TÜM İADELERİ LİSTELE
		// -----------------------------------------------------------
		public List<IadeDurumSonuc> TumIadeleriListele() {
			string korId = KorelasyonHelper.YeniKorelasyonId();
			KorelasyonHelper.Log(korId, SERVIS_ADI, "TumIadeleriListele", "İstek alındı.");
			var liste = new List<IadeDurumSonuc>();
			using (SqlConnection conn = new SqlConnection(BaglantiDizesi)) {
				conn.Open();
				string sql = @"SELECT IadeNo, TakipNo, IadeNedeni, GuncelDurum,
                                      OlusturmaTarihi, IadeTarihi, Tamamlandi
                               FROM Iadeler ORDER BY OlusturmaTarihi DESC";
				using (SqlCommand cmd = new SqlCommand(sql, conn))
				using (SqlDataReader dr = cmd.ExecuteReader())
					while (dr.Read())
						liste.Add(new IadeDurumSonuc {
							IadeNo = dr["IadeNo"].ToString(),
							TakipNo = dr["TakipNo"].ToString(),
							IadeNedeni = dr["IadeNedeni"].ToString(),
							GuncelDurum = dr["GuncelDurum"].ToString(),
							OlusturmaTarihi = Convert.ToDateTime(dr["OlusturmaTarihi"]),
							IadeTarihi = dr["IadeTarihi"] == DBNull.Value
												? (DateTime?)null
												: Convert.ToDateTime(dr["IadeTarihi"]),
							Tamamlandi = Convert.ToBoolean(dr["Tamamlandi"])
						});
			}
			KorelasyonHelper.Log(korId, SERVIS_ADI, "TumIadeleriListele", liste.Count + " iade döndü.");
			return liste;
		}

		// -----------------------------------------------------------
		// 5. TESLİM DENEMESİ KAYDET
		// -----------------------------------------------------------
		public bool TeslimDenemesiKaydet(TeslimDenemesiIstek istek) {
			using (SqlConnection conn = new SqlConnection(BaglantiDizesi)) {
				conn.Open();
				int mevcutSayi = 0;
				using (SqlCommand sayCmd = new SqlCommand(
					"SELECT COUNT(*) FROM TeslimDenemeleri WHERE TakipNo=@T", conn)) {
					sayCmd.Parameters.AddWithValue("@T", istek.TakipNo);
					mevcutSayi = (int)sayCmd.ExecuteScalar();
				}
				string sql = @"INSERT INTO TeslimDenemeleri
                    (TakipNo,KuriyeAdi,Sonuc,Neden,Konum,Tarih,DenemeSay)
                    VALUES (@TakipNo,@KuriyeAdi,@Sonuc,@Neden,@Konum,@Tarih,@DenemeSay)";
				using (SqlCommand cmd = new SqlCommand(sql, conn)) {
					cmd.Parameters.AddWithValue("@TakipNo", istek.TakipNo);
					cmd.Parameters.AddWithValue("@KuriyeAdi", istek.KuriyeAdi ?? "");
					cmd.Parameters.AddWithValue("@Sonuc", istek.Sonuc ?? "BASARISIZ");
					cmd.Parameters.AddWithValue("@Neden", istek.Neden ?? "");
					cmd.Parameters.AddWithValue("@Konum", istek.Konum ?? "");
					cmd.Parameters.AddWithValue("@Tarih", DateTime.Now);
					cmd.Parameters.AddWithValue("@DenemeSay", mevcutSayi + 1);
					cmd.ExecuteNonQuery();
				}
				return true;
			}
		}

		// -----------------------------------------------------------
		// 6. TESLİM DENEMELERİ LİSTELE
		// -----------------------------------------------------------
		public List<TeslimDenemesi> TeslimDenemeleriniGetir(string takipNo) {
			var liste = new List<TeslimDenemesi>();
			using (SqlConnection conn = new SqlConnection(BaglantiDizesi)) {
				conn.Open();
				string sql = @"SELECT TakipNo,KuriyeAdi,Sonuc,Neden,Tarih,DenemeSay
                               FROM TeslimDenemeleri WHERE TakipNo=@T ORDER BY DenemeSay";
				using (SqlCommand cmd = new SqlCommand(sql, conn)) {
					cmd.Parameters.AddWithValue("@T", takipNo);
					using (SqlDataReader dr = cmd.ExecuteReader())
						while (dr.Read())
							liste.Add(new TeslimDenemesi {
								TakipNo = dr["TakipNo"].ToString(),
								KuriyeAdi = dr["KuriyeAdi"].ToString(),
								Sonuc = dr["Sonuc"].ToString(),
								Neden = dr["Neden"].ToString(),
								Tarih = Convert.ToDateTime(dr["Tarih"]),
								DenemeSay = Convert.ToInt32(dr["DenemeSay"])
							});
				}
			}
			return liste;
		}

		// -----------------------------------------------------------
		// YARDIMCI METOTLAR
		// -----------------------------------------------------------
		private bool AcikIadeVarMi(string takipNo) {
			using (SqlConnection conn = new SqlConnection(BaglantiDizesi)) {
				conn.Open();
				using (SqlCommand cmd = new SqlCommand(
					"SELECT COUNT(*) FROM Iadeler WHERE TakipNo=@T AND Tamamlandi=0", conn)) {
					cmd.Parameters.AddWithValue("@T", takipNo);
					return (int)cmd.ExecuteScalar() > 0;
				}
			}
		}

		private string IadeNoGetir(SqlConnection conn, SqlTransaction trn, string takipNo) {
			string sql = "SELECT TOP 1 IadeNo FROM Iadeler WHERE TakipNo=@T ORDER BY OlusturmaTarihi DESC";
			using (SqlCommand cmd = new SqlCommand(sql, conn, trn)) {
				cmd.Parameters.AddWithValue("@T", takipNo);
				var sonuc = cmd.ExecuteScalar();
				return sonuc?.ToString();
			}
		}

		private void IadeLogKaydet(SqlConnection conn, SqlTransaction trn,
									string iadeNo, string durum,
									string aciklama, string not) {
			string sql = @"INSERT INTO IadeLog (IadeNo,Durum,Aciklama,[Not],Tarih)
                           VALUES (@IadeNo,@Durum,@Aciklama,@Not,@Tarih)";
			SqlCommand cmd = trn != null
				? new SqlCommand(sql, conn, trn)
				: new SqlCommand(sql, conn);
			using (cmd) {
				cmd.Parameters.AddWithValue("@IadeNo", iadeNo);
				cmd.Parameters.AddWithValue("@Durum", durum);
				cmd.Parameters.AddWithValue("@Aciklama", aciklama);
				cmd.Parameters.AddWithValue("@Not", not);
				cmd.Parameters.AddWithValue("@Tarih", DateTime.Now);
				cmd.ExecuteNonQuery();
			}
		}
	}
}