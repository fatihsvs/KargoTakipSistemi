// KargoWeb/Controllers/KargoController.cs  — JWT versiyonu
// Mevcut KargoController.cs'in uzerine yazilacak tam dosya

using System;
using System.Collections.Generic;
using System.Data.SqlClient;
using System.Configuration;
using System.Web;
using System.Web.Mvc;
using KargoWeb.Filters;
using KargoWeb.Helpers;
using KargoWeb.KargoServiceRef;
using KargoWeb.PaketServiceRef;
using KargoWeb.IadeServiceRef;
using KargoWeb.Saga;
using System.Security.Claims;

namespace KargoWeb.Controllers {
	public class KargoController: Controller {
		private static readonly string BaglantiDizesi =
			System.Configuration.ConfigurationManager
				  .ConnectionStrings["KargoDb"].ConnectionString;

		// ─── ANASAYFA ───────────────────────────────────────────
		[JwtAuth]
		public ActionResult Index() {
			ViewBag.Kullanici = User.Identity.Name;
			ViewBag.Rol = (User as System.Security.Claims.ClaimsPrincipal)
								?.FindFirst(System.Security.Claims.ClaimTypes.Role)?.Value;
			return View();
		}

		// ─── LOGIN GET ──────────────────────────────────────────
		[HttpGet]
		public ActionResult Login(string returnUrl) {
			ViewBag.ReturnUrl = returnUrl;
			// Post/Redirect/Get: hatali giris mesaji yonlendirmeden sonra bir kez gosterilir
			if (TempData["Hata"] != null)
				ViewBag.Hata = TempData["Hata"];
			return View();
		}

		// ─── LOGIN POST — WCF üzerinden dogrula, JWT uret ───────
		[HttpPost]
		[ValidateAntiForgeryToken]
		public ActionResult Login(string kullaniciAdi, string sifre, string returnUrl) {
			try {
				KullaniciDogrulamaSonuc sonuc;
				using (var client = new KargoServisClient()) {
					sonuc = client.KullaniciDogrula(kullaniciAdi, sifre);
				}

				if (sonuc != null && sonuc.Basarili) {
					string token = JwtHelper.Generate(kullaniciAdi, sonuc.Rol);

					var cookie = new HttpCookie("jwt_token", token) {
						HttpOnly = true,
						Secure = Request.IsSecureConnection,
						Expires = DateTime.Now.AddHours(8)
					};
					Response.Cookies.Add(cookie);

					Session["KullaniciAdi"] = kullaniciAdi;
					Session["Rol"] = sonuc.Rol;

					if (!string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl))
						return Redirect(returnUrl);

					if (sonuc.Rol == "MUSTERI")
						return RedirectToAction("Takip");
					return RedirectToAction("Index");
				}
			} catch (Exception ex) {
				TempData["Hata"] = "Bağlantı hatası: " + ex.Message;
				return RedirectToAction("Login", new { returnUrl });
			}

			// Sayfa yenilendiginde sifre tekrar gonderilmesin diye yonlendiriyoruz (PRG)
			TempData["Hata"] = "Kullanıcı adı veya şifre yanlış!";
			return RedirectToAction("Login", new { returnUrl });
		}

		// ─── CIKIS ──────────────────────────────────────────────
		public ActionResult Cikis() {
			if (Request.Cookies["jwt_token"] != null) {
				var cookie = new HttpCookie("jwt_token", "") { Expires = DateTime.Now.AddDays(-1) };
				Response.Cookies.Add(cookie);
			}
			Session.Clear();
			return RedirectToAction("Login");
		}

		// ─── KARGO OLUSTUR GET ──────────────────────────────────
		[HttpGet]
		[JwtAuth(Roles = "ADMIN,KURYE")]
		public ActionResult KargoOlustur() {
			return View();
		}

		// ─── KARGO OLUSTUR POST ─────────────────────────────────
		// SigortaTutari > 0 veya OncelikliTeslimat = true ise V2 servisi cagrilir
		// Aksi halde V1 cagrilir (backward compatible)
		[HttpPost]
		[ValidateAntiForgeryToken]
		[JwtAuth(Roles = "ADMIN,KURYE")]
		public ActionResult KargoOlustur(KargoOlusturViewModel model) {
			if (!ModelState.IsValid)
				return View(model);

			try {
				bool v2Kullan = (model.SigortaTutari ?? 0) > 0 || model.OncelikliTeslimat;

				if (v2Kullan) {
					// ── V2 servisi ──────────────────────────────────
					var binding = new System.ServiceModel.BasicHttpBinding();
					var endpoint = new System.ServiceModel.EndpointAddress("http://localhost:45595/KargoServisV2.svc");
					var client = new KargoServisV2Client(binding, endpoint);
					Korelasyon.BaslikEkle(client.Endpoint);

					var istek = new KargoOlusturIstekV2 {
						GondericiAdi = model.GondericiAdi,
						GondericiAdres = model.GondericiAdres,
						GondericiTelefon = model.GondericiTelefon,
						AliciAdi = model.AliciAdi,
						AliciAdres = model.AliciAdres,
						AliciTelefon = model.AliciTelefon,
						AgirlikKg = model.AgirlikKg,
						IcerikAciklama = model.IcerikAciklama,
						BeyanDegeri = model.BeyanDegeri ?? 0,
						KargoTuru = model.KargoTuru,
						SigortaTutari = model.SigortaTutari ?? 0,
						OncelikliTeslimat = model.OncelikliTeslimat,
						OzelTalimat = model.OzelTalimat
					};

					var sonuc = client.KargoOlusturV2(istek);

					if (sonuc.Basarili) {
						TempData["TakipNo"] = sonuc.TakipNo;
						TempData["Ucret"] = sonuc.ToplamUcret.ToString("N2") + " TL";
						TempData["Teslim"] = sonuc.TahminiTeslimTarihi.ToString("dd.MM.yyyy");
						TempData["V2Bilgi"] = string.Format(
							"Sigorta Primi: {0:N2} TL | Öncelik: {1}",
							sonuc.SigortaPrimi, sonuc.OncelikSeviyesi);
						return RedirectToAction("Sonuc");
					}
					ModelState.AddModelError("", sonuc.Mesaj);

				} else {
					// ── V1 servisi (geriye uyumlu) ──────────────────
					using (var client = new KargoServisClient()) {
						var istek = new KargoOlusturIstek {
							GondericiAdi = model.GondericiAdi,
							GondericiAdres = model.GondericiAdres,
							GondericiTelefon = model.GondericiTelefon,
							AliciAdi = model.AliciAdi,
							AliciAdres = model.AliciAdres,
							AliciTelefon = model.AliciTelefon,
							AgirlikKg = model.AgirlikKg,
							IcerikAciklama = model.IcerikAciklama,
							BeyanDegeri = model.BeyanDegeri ?? 0,
							KargoTuru = model.KargoTuru
						};
						var sonuc = client.KargoOlustur(istek);

						if (sonuc.Basarili) {
							TempData["TakipNo"] = sonuc.TakipNo;
							TempData["Ucret"] = sonuc.KargoUcreti.ToString("N2") + " TL";
							TempData["Teslim"] = sonuc.TahminiTeslimTarihi.ToString("dd.MM.yyyy");
							return RedirectToAction("Sonuc");
						}
						ModelState.AddModelError("", sonuc.Mesaj);
					}
				}
			} catch (Exception ex) {
				ModelState.AddModelError("", "Servis hatası: " + ex.Message);
			}
			return View(model);
		}

		// ─── SONUC ──────────────────────────────────────────────
		[JwtAuth]
		public ActionResult Sonuc() {
			return View();
		}

		// ─── TAKIP ──────────────────────────────────────────────
		[HttpGet]
		[JwtAuth]
		public ActionResult Takip(string takipNo) {
			if (string.IsNullOrEmpty(takipNo))
				return View((KargoTakipViewModel)null);

			var vm = new KargoTakipViewModel { TakipNo = takipNo };
			try {
				using (var kargoClient = new KargoServisClient()) {
					vm.KargoBilgisi = kargoClient.KargoDurumSorgula(takipNo);
					vm.DurumGecmisi = new List<KargoDurumGecmis>(kargoClient.DurumGecmisiGetir(takipNo));
				}
				using (var paketClient = new PaketServisClient()) {
					vm.KonumOlaylari = new List<KargoWeb.PaketServiceRef.PaketKonumSonuc>(paketClient.TumKonumlariGetir(takipNo));
				}

				// OzelTalimat: KargoDurumSonuc'ta alan yok, direkt DB'den okuyoruz
				using (var conn = new SqlConnection(BaglantiDizesi)) {
					conn.Open();
					string sql = "SELECT OzelTalimat FROM Kargolar WHERE TakipNo = @TakipNo";
					using (var cmd = new SqlCommand(sql, conn)) {
						cmd.Parameters.AddWithValue("@TakipNo", takipNo);
						var deger = cmd.ExecuteScalar();
						vm.OzelTalimat = (deger != null && deger != DBNull.Value)
							? deger.ToString() : null;
					}
				}

			} catch (Exception ex) {
				ViewBag.Hata = "Sorgulama sırasında hata: " + ex.Message;
			}

			// Bu kargoya ait son iade saga'si (varsa) - Takip ekraninda adim adim gosterilir
			try {
				vm.Saga = SagaKuyrugu.SonKayit(takipNo);
			} catch (Exception ex) {
				ViewBag.SagaHata = "İade süreci durumu okunamadı: " + ex.Message;
			}
			return View(vm);
		}

		// ─── LiSTE ──────────────────────────────────────────────
		[JwtAuth(Roles = "ADMIN,KURYE")]
		public ActionResult Liste() {
			var vm = new List<KargoDurumSonuc>();
			try {
				using (var client = new KargoServisClient())
					vm = new List<KargoDurumSonuc>(client.KargoListele(""));
			} catch (Exception ex) {
				ViewBag.Hata = ex.Message;
			}
			return View(vm);
		}

		// ─── DURUM GUNCELLE ─────────────────────────────────────
		// TESLIM_EDILMEDI secilirse iade Saga'si baslar:
		//   Adim 1 (kargo durumu) burada senkron yapilir,
		//   kalan adimlar SagaKuyrugu uzerinden asenkron yurur (IadeSagaOrkestratoru).
		[HttpPost]
		[ValidateAntiForgeryToken]
		[JwtAuth(Roles = "ADMIN,KURYE")]
		public ActionResult DurumGuncelle(string takipNo, string yeniDurum, string aciklama, string sagaHataSimulasyonu) {
			string donusAdresi = Url.Action("Takip", new { takipNo });
			try {
				using (var client = new KargoServisClient()) {
					var mevcut = client.KargoDurumSorgula(takipNo);
					if (mevcut == null) {
						TempData["Hata"] = "Kargo bulunamadı: " + takipNo;
						return Redirect(donusAdresi);
					}
					string oncekiDurum = mevcut.GuncelDurum;

					// ADIM 1 - KargoService
					bool ok = client.KargoDurumGuncelle(takipNo, yeniDurum, aciklama);
					if (!ok) {
						TempData["Hata"] = "Durum güncellenemedi (kargo iptal edilmiş olabilir).";
						return Redirect(donusAdresi);
					}

					if (yeniDurum != "TESLIM_EDILMEDI") {
						TempData["Basari"] = "Durum güncellendi: " + yeniDurum;
						return Redirect(donusAdresi);
					}

					// Hata simulasyonu sadece ADMIN icin (canli gosterimde telafiyi gostermek amacli)
					string simulasyon = AktifRol() == "ADMIN" ? sagaHataSimulasyonu : null;

					try {
						int sagaId = SagaKuyrugu.Yayinla(IadeSagaOrkestratoru.MesajTipi, takipNo, oncekiDurum,
							aciklama, simulasyon, Korelasyon.Aktif);
						Korelasyon.Log("DurumGuncelle", "İade sagası kuyruğa yazıldı: Saga #" + sagaId + ", TakipNo=" + takipNo);
						TempData["Bilgi"] = "Kargo TESLIM_EDILMEDI olarak işaretlendi. İade süreci kuyruğa alındı (Saga #" +
							sagaId + "). Adımlar birkaç saniye içinde aşağıda görünecek.";
					} catch (Exception kuyrukHatasi) {
						// Kuyruga yazilamadiysa Adim 1'i hemen geri al (tutarsiz durum kalmasin)
						client.KargoDurumGuncelle(takipNo, oncekiDurum,
							"SAGA-TELAFİ: İade süreci başlatılamadı, durum geri alındı.");
						TempData["Hata"] = "İade süreci başlatılamadı ve kargo durumu " + oncekiDurum +
							" olarak geri alındı. Neden: " + kuyrukHatasi.Message;
					}
				}
			} catch (Exception ex) {
				TempData["Hata"] = "Hata: " + ex.Message;
			}
			return Redirect(donusAdresi + "#saga");
		}

		private string AktifRol() {
			var cp = User as ClaimsPrincipal;
			var rol = cp != null ? cp.FindFirst(ClaimTypes.Role) : null;
			return rol != null ? rol.Value : null;
		}

		private static string YeniKorelasyonId() {
			return "GW-" + DateTime.Now.ToString("yyMMddHHmmss") + "-" +
				Guid.NewGuid().ToString("N").Substring(0, 6).ToUpper();
		}

		// ─── KULLANICI YÖNETİMİ ─────────────────────────────────
		[JwtAuth(Roles = "ADMIN")]
		public ActionResult Kullanicilar() {
			var liste = new List<KullaniciViewModel>();
			try {
				using (var conn = new SqlConnection(BaglantiDizesi)) {
					conn.Open();
					string sql = "SELECT Id, KullaniciAdi, Rol, AdSoyad, Email, Aktif FROM Kullanicilar ORDER BY Id";
					using (var cmd = new SqlCommand(sql, conn))
					using (var dr = cmd.ExecuteReader()) {
						while (dr.Read()) {
							liste.Add(new KullaniciViewModel {
								Id = Convert.ToInt32(dr["Id"]),
								KullaniciAdi = dr["KullaniciAdi"].ToString(),
								Rol = dr["Rol"].ToString(),
								AdSoyad = dr["AdSoyad"].ToString(),
								Email = dr["Email"].ToString(),
								Aktif = Convert.ToBoolean(dr["Aktif"])
							});
						}
					}
				}
			} catch (Exception ex) {
				ViewBag.Hata = ex.Message;
			}
			return View(liste);
		}

		[HttpPost]
		[ValidateAntiForgeryToken]
		[JwtAuth(Roles = "ADMIN")]
		public ActionResult KullaniciEkle(string kullaniciAdi, string sifre, string rol, string adSoyad, string email) {
			try {
				using (var conn = new SqlConnection(BaglantiDizesi)) {
					conn.Open();
					string sql = @"INSERT INTO Kullanicilar (KullaniciAdi, Sifre, Rol, AdSoyad, Email)
                                   VALUES (@K, @S, @R, @A, @E)";
					using (var cmd = new SqlCommand(sql, conn)) {
						cmd.Parameters.AddWithValue("@K", kullaniciAdi);
						cmd.Parameters.AddWithValue("@S", sifre);
						cmd.Parameters.AddWithValue("@R", rol);
						cmd.Parameters.AddWithValue("@A", adSoyad ?? "");
						cmd.Parameters.AddWithValue("@E", email ?? "");
						cmd.ExecuteNonQuery();
					}
				}
				TempData["Basari"] = kullaniciAdi + " kullanıcısı eklendi.";
			} catch (Exception ex) {
				TempData["Hata"] = "Hata: " + ex.Message;
			}
			return RedirectToAction("Kullanicilar");
		}

		[HttpPost]
		[ValidateAntiForgeryToken]
		[JwtAuth(Roles = "ADMIN")]
		public ActionResult KullaniciSil(int id) {
			try {
				using (var conn = new SqlConnection(BaglantiDizesi)) {
					conn.Open();
					string sql = "UPDATE Kullanicilar SET Aktif = 0 WHERE Id = @Id";
					using (var cmd = new SqlCommand(sql, conn)) {
						cmd.Parameters.AddWithValue("@Id", id);
						cmd.ExecuteNonQuery();
					}
				}
				TempData["Basari"] = "Kullanıcı pasif yapıldı.";
			} catch (Exception ex) {
				TempData["Hata"] = "Hata: " + ex.Message;
			}
			return RedirectToAction("Kullanicilar");
		}

		[HttpPost]
		[ValidateAntiForgeryToken]
		[JwtAuth(Roles = "ADMIN")]
		public ActionResult KullaniciAktifYap(int id) {
			try {
				using (var conn = new SqlConnection(BaglantiDizesi)) {
					conn.Open();
					string sql = "UPDATE Kullanicilar SET Aktif = 1 WHERE Id = @Id";
					using (var cmd = new SqlCommand(sql, conn)) {
						cmd.Parameters.AddWithValue("@Id", id);
						cmd.ExecuteNonQuery();
					}
				}
				TempData["Basari"] = "Kullanıcı aktif yapıldı.";
			} catch (Exception ex) {
				TempData["Hata"] = "Hata: " + ex.Message;
			}
			return RedirectToAction("Kullanicilar");
		}

		[HttpPost]
		[ValidateAntiForgeryToken]
		[JwtAuth(Roles = "ADMIN")]
		public ActionResult KullaniciDuzenle(int id, string kullaniciAdi, string sifre, string rol, string adSoyad, string email) {
			try {
				using (var conn = new SqlConnection(BaglantiDizesi)) {
					conn.Open();
					string sql;
					if (!string.IsNullOrEmpty(sifre))
						sql = @"UPDATE Kullanicilar SET KullaniciAdi=@K, Sifre=@S, Rol=@R, AdSoyad=@A, Email=@E WHERE Id=@Id";
					else
						sql = @"UPDATE Kullanicilar SET KullaniciAdi=@K, Rol=@R, AdSoyad=@A, Email=@E WHERE Id=@Id";

					using (var cmd = new SqlCommand(sql, conn)) {
						cmd.Parameters.AddWithValue("@K", kullaniciAdi);
						cmd.Parameters.AddWithValue("@R", rol);
						cmd.Parameters.AddWithValue("@A", adSoyad ?? "");
						cmd.Parameters.AddWithValue("@E", email ?? "");
						cmd.Parameters.AddWithValue("@Id", id);
						if (!string.IsNullOrEmpty(sifre))
							cmd.Parameters.AddWithValue("@S", sifre);
						cmd.ExecuteNonQuery();
					}
				}
				TempData["Basari"] = "Kullanıcı güncellendi.";
			} catch (Exception ex) {
				TempData["Hata"] = "Hata: " + ex.Message;
			}
			return RedirectToAction("Kullanicilar");
		}

		// ─── IADELER ────────────────────────────────────────────
		[JwtAuth(Roles = "ADMIN")]
		public ActionResult Iadeler() {
			var vm = new List<IadeDurumSonuc>();
			try {
				using (var client = new IadeServisClient())
					vm = new List<IadeDurumSonuc>(client.TumIadeleriListele());
			} catch (Exception ex) {
				ViewBag.Hata = ex.Message;
			}
			return View(vm);
		}

		[HttpPost]
		[ValidateAntiForgeryToken]
		[JwtAuth(Roles = "ADMIN")]
		public ActionResult IadeDurumGuncelle(string iadeNo, string yeniDurum, string aciklama) {
			try {
				using (var client = new IadeServisClient()) {
					bool ok = client.IadeDurumGuncelle(iadeNo, yeniDurum, aciklama);
					TempData["Basari"] = ok ? "İade durumu güncellendi." : "Güncelleme başarısız.";
				}
			} catch (Exception ex) {
				TempData["Hata"] = "Hata: " + ex.Message;
			}
			return RedirectToAction("Iadeler");
		}
		// ─── LOGLAR (merkezi log arama, sadece ADMIN) ───────────
		// Dört projenin <çözüm>\Logs klasörüne yazdığı satırlarda arar.
		// Korelasyon numarasıyla aranınca bir isteğin tüm servislerdeki izi sırayla görünür.
		[JwtAuth(Roles = "ADMIN")]
		public ActionResult Loglar(string ara, string tarih) {
			DateTime gun = Korelasyon.GunCoz(tarih);
			ViewBag.Ara = ara;
			ViewBag.Tarih = gun.ToString("yyyy-MM-dd");
			ViewBag.Klasor = Korelasyon.LogKlasoru;
			return View(Korelasyon.Ara(gun, ara, 500));
		}
		
	}

	// ─── VIEW MODELLER ──────────────────────────────────────────
	public class KargoOlusturViewModel {
		[System.ComponentModel.DataAnnotations.Required(ErrorMessage = "Gönderici adı zorunludur.")]
		public string GondericiAdi { get; set; }
		[System.ComponentModel.DataAnnotations.Required(ErrorMessage = "Gönderici adresi zorunludur.")]
		public string GondericiAdres { get; set; }
		public string GondericiTelefon { get; set; }
		[System.ComponentModel.DataAnnotations.Required(ErrorMessage = "Alıcı adı zorunludur.")]
		public string AliciAdi { get; set; }
		[System.ComponentModel.DataAnnotations.Required(ErrorMessage = "Alıcı adresi zorunludur.")]
		public string AliciAdres { get; set; }
		public string AliciTelefon { get; set; }
		[System.ComponentModel.DataAnnotations.Required(ErrorMessage = "Ağırlık zorunludur.")]
		[System.ComponentModel.DataAnnotations.Range(0.01, 1000, ErrorMessage = "Ağırlık 0,01 ile 1000 kg arasında olmalıdır.")]
		public decimal AgirlikKg { get; set; }
		public string IcerikAciklama { get; set; }
		// Bos birakilabilir alanlar nullable: bos gelirse 0 kabul edilir
		public decimal? BeyanDegeri { get; set; }
		public string KargoTuru { get; set; }

		// ── V2 alanları ──────────────────────────────────────────
		public decimal? SigortaTutari { get; set; }
		public bool OncelikliTeslimat { get; set; }
		public string OzelTalimat { get; set; }
	}

	public class KargoTakipViewModel {
		public string TakipNo { get; set; }
		public KargoDurumSonuc KargoBilgisi { get; set; }
		public List<KargoDurumGecmis> DurumGecmisi { get; set; }
		public List<KargoWeb.PaketServiceRef.PaketKonumSonuc> KonumOlaylari { get; set; }
		public string OzelTalimat { get; set; }
		public KargoWeb.Saga.SagaKaydi Saga { get; set; }
	}

	public class KullaniciViewModel {
		public int Id { get; set; }
		public string KullaniciAdi { get; set; }
		public string Rol { get; set; }
		public string AdSoyad { get; set; }
		public string Email { get; set; }
		public bool Aktif { get; set; }
	}
}