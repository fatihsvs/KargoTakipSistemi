// KargoWeb/Controllers/KargoApiController.cs
//
// REST API (JSON) — API Gateway'in dışarıya açılan yüzü.
// Tarayıcı ekranlarıyla (KargoController) aynı WCF servislerini kullanır, yalnız JSON konuşur.
//
//   Sürümleme : adreste (/api/v1, /api/v2). v2 yalnız kargo oluşturmada farklıdır; v1 olduğu gibi çalışmaya devam eder.
//   Kimlik    : POST /api/v1/token ile alınan JWT, "Authorization: Bearer <token>" başlığıyla gönderilir.
//               Okuma (GET) uçları tarayıcıda giriş yapmış kullanıcının çerezini de kabul eder;
//               değiştiren (POST/PUT) uçlar yalnız başlıktaki token'ı kabul eder (CSRF'e karşı).
//   Hatalar   : her zaman aynı biçim → { "hata": { "kod", "mesaj", "detaylar" }, "korelasyonId", "zaman" }
//   İzleme    : her yanıtta X-Correlation-ID başlığı var (Global.asax); istemci kendi numarasını gönderebilir.
//
// Uç noktaların tam tarifi: openapi.yaml

using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Configuration;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Security.Claims;
using System.ServiceModel;
using System.ServiceModel.Configuration;
using System.Web;
using System.Web.Mvc;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json.Serialization;
using KargoWeb.Helpers;
using KargoWeb.IadeServiceRef;
using KargoWeb.KargoServiceRef;
using KargoWeb.PaketServiceRef;
using KargoWeb.Saga;

namespace KargoWeb.Controllers {

	public class KargoApiController : Controller {

		private static readonly string[] GecerliDurumlar = {
			"KARGO_ALINDI", "DEPOLAMA_ALINDI", "SEVKIYATTA_AKTARIM", "DAGITIM_MERKEZINDE",
			"DAGITIMCIDA", "TESLIM_EDILDI", "TESLIM_EDILMEDI"
		};

		private static readonly string[] GecerliKargoTurleri = { "STANDART", "HIZLI", "GECE" };

		// ─── SAĞLIK KONTROLÜ (kimlik gerekmez) ──────────────────────
		// ?detay=true ile arkadaki üç servise de tek tek bakılır.
		[HttpGet, Route("api/v1/saglik")]
		public ActionResult Saglik(bool detay = false) {
			if (!detay)
				return ApiYanit.Tamam(new { durum = "UP", servis = "KargoWeb (API Gateway)", zaman = DateTime.Now });

			var sonuclar = new List<object>();
			bool hepsiAyakta = true;
			var istemciler = ConfigurationManager.GetSection("system.serviceModel/client") as ClientSection;
			if (istemciler != null) {
				foreach (ChannelEndpointElement uc in istemciler.Endpoints) {
					var sure = Stopwatch.StartNew();
					string durum;
					try {
						var istek = (HttpWebRequest)WebRequest.Create(uc.Address);
						istek.Method = "GET";
						istek.Proxy = null;   // servisler bu makinede: şirket proxy'sine gitmesin
						istek.Timeout = 3000;
						using (var yanit = (HttpWebResponse)istek.GetResponse())
							durum = yanit.StatusCode == HttpStatusCode.OK ? "UP" : "DOWN";
					} catch {
						durum = "DOWN";
					}
					if (durum != "UP") hepsiAyakta = false;
					sonuclar.Add(new { ad = uc.Name, adres = uc.Address.ToString(), durum, sureMs = sure.ElapsedMilliseconds });
				}
			}
			return ApiYanit.Json(new {
				durum = hepsiAyakta ? "UP" : "KISMEN",
				servis = "KargoWeb (API Gateway)",
				zaman = DateTime.Now,
				servisler = sonuclar
			}, hepsiAyakta ? 200 : 503);
		}

		// ─── TOKEN ──────────────────────────────────────────────────
		[HttpPost, Route("api/v1/token")]
		public ActionResult Token(TokenIstegi istek) {
			if (istek == null || string.IsNullOrWhiteSpace(istek.KullaniciAdi) || string.IsNullOrWhiteSpace(istek.Sifre))
				return ApiYanit.Hata(400, "GECERSIZ_ISTEK", "kullaniciAdi ve sifre zorunludur.");

			KullaniciDogrulamaSonuc sonuc;
			using (var client = new KargoServisClient())
				sonuc = client.KullaniciDogrula(istek.KullaniciAdi, istek.Sifre);

			if (sonuc == null || !sonuc.Basarili) {
				Korelasyon.Log("Api.Token", "Başarısız giriş denemesi. KullaniciAdi=" + istek.KullaniciAdi, "WARN");
				return ApiYanit.Hata(401, "GECERSIZ_KIMLIK", "Kullanıcı adı veya şifre yanlış.");
			}

			return ApiYanit.Tamam(new {
				token = JwtHelper.Generate(istek.KullaniciAdi, sonuc.Rol),
				tokenTipi = "Bearer",
				rol = sonuc.Rol,
				gecerlilikSaniye = 8 * 60 * 60
			});
		}

		// ─── KARGO LİSTESİ (?gonderici= ile gönderici adına göre süzülür) ──
		[HttpGet, Route("api/v1/kargolar"), ApiYetki(Roller = "ADMIN,KURYE")]
		public ActionResult KargoListesi(string gonderici) {
			KargoDurumSonuc[] liste;
			using (var client = new KargoServisClient())
				liste = client.KargoListele(gonderici ?? "");
			return ApiYanit.Tamam((liste ?? new KargoDurumSonuc[0]).Select(KargoOzeti).ToList());
		}

		// ─── KARGO DETAYI (durum geçmişi, konum olayları, son saga) ──
		[HttpGet, Route("api/v1/kargolar/{takipNo}"), ApiYetki]
		public ActionResult KargoDetay(string takipNo) {
			KargoDurumSonuc kargo;
			KargoDurumGecmis[] gecmis;
			using (var client = new KargoServisClient()) {
				kargo = client.KargoDurumSorgula(takipNo);
				if (kargo == null)
					return ApiYanit.Hata(404, "BULUNAMADI", "Kargo bulunamadı: " + takipNo);
				gecmis = client.DurumGecmisiGetir(takipNo);
			}

			PaketKonumSonuc[] konumlar;
			using (var paket = new PaketServisClient())
				konumlar = paket.TumKonumlariGetir(takipNo);

			var saga = SagaKuyrugu.SonKayit(takipNo);

			return ApiYanit.Tamam(new {
				kargo = KargoOzeti(kargo),
				durumGecmisi = (gecmis ?? new KargoDurumGecmis[0]).Select(g => new {
					durum = g.Durum, konum = g.Konum, aciklama = g.Aciklama, tarih = g.Tarih
				}),
				konumOlaylari = (konumlar ?? new PaketKonumSonuc[0]).Select(k => new {
					olayTipi = k.OlayTipi, konum = k.Konum, depoKodu = k.DepoKodu, aciklama = k.Aciklama, olayZamani = k.OlayZamani
				}),
				sonSaga = saga == null ? null : SagaOzeti(saga)
			});
		}

		// ─── KARGO OLUŞTUR v1 ───────────────────────────────────────
		[HttpPost, Route("api/v1/kargolar"), ApiYetki(Roller = "ADMIN,KURYE", SadeceBaslik = true)]
		public ActionResult KargoOlusturV1(KargoIstegiV1 istek) {
			var dogrulama = Dogrula(istek);
			if (dogrulama != null) return dogrulama;

			KargoOlusturSonuc sonuc;
			using (var client = new KargoServisClient()) {
				sonuc = client.KargoOlustur(new KargoOlusturIstek {
					GondericiAdi = istek.GondericiAdi,
					GondericiAdres = istek.GondericiAdres,
					GondericiTelefon = istek.GondericiTelefon ?? "",
					AliciAdi = istek.AliciAdi,
					AliciAdres = istek.AliciAdres,
					AliciTelefon = istek.AliciTelefon ?? "",
					AgirlikKg = istek.AgirlikKg,
					IcerikAciklama = istek.IcerikAciklama ?? "",
					BeyanDegeri = istek.BeyanDegeri ?? 0,
					KargoTuru = istek.KargoTuru
				});
			}
			if (sonuc == null || !sonuc.Basarili)
				return ApiYanit.Hata(422, "ISLENEMEDI", sonuc != null ? sonuc.Mesaj : "KargoService boş yanıt döndü.");

			Response.AddHeader("Location", "/api/v1/kargolar/" + sonuc.TakipNo);
			return ApiYanit.Json(new {
				takipNo = sonuc.TakipNo,
				servisSurumu = "V1",
				kargoUcreti = sonuc.KargoUcreti,
				tahminiTeslimTarihi = sonuc.TahminiTeslimTarihi
			}, 201);
		}

		// ─── KARGO OLUŞTUR v2 (sigorta, öncelik, özel talimat) ──────
		[HttpPost, Route("api/v2/kargolar"), ApiYetki(Roller = "ADMIN,KURYE", SadeceBaslik = true)]
		public ActionResult KargoOlusturV2(KargoIstegiV2 istek) {
			var dogrulama = Dogrula(istek);
			if (dogrulama != null) return dogrulama;

			KargoOlusturSonucV2 sonuc;
			var client = new KargoServisV2Client("BasicHttpBinding_IKargoServisV2");
			Korelasyon.BaslikEkle(client.Endpoint);
			try {
				sonuc = client.KargoOlusturV2(new KargoOlusturIstekV2 {
					GondericiAdi = istek.GondericiAdi,
					GondericiAdres = istek.GondericiAdres,
					GondericiTelefon = istek.GondericiTelefon ?? "",
					AliciAdi = istek.AliciAdi,
					AliciAdres = istek.AliciAdres,
					AliciTelefon = istek.AliciTelefon ?? "",
					AgirlikKg = istek.AgirlikKg,
					IcerikAciklama = istek.IcerikAciklama ?? "",
					BeyanDegeri = istek.BeyanDegeri ?? 0,
					KargoTuru = istek.KargoTuru,
					SigortaTutari = istek.SigortaTutari ?? 0,
					OncelikliTeslimat = istek.OncelikliTeslimat,
					OzelTalimat = istek.OzelTalimat
				});
				client.Close();
			} catch {
				client.Abort();
				throw;
			}
			if (sonuc == null || !sonuc.Basarili)
				return ApiYanit.Hata(422, "ISLENEMEDI", sonuc != null ? sonuc.Mesaj : "KargoService V2 boş yanıt döndü.");

			Response.AddHeader("Location", "/api/v1/kargolar/" + sonuc.TakipNo);
			return ApiYanit.Json(new {
				takipNo = sonuc.TakipNo,
				servisSurumu = "V2",
				kargoUcreti = sonuc.KargoUcreti,
				sigortaPrimi = sonuc.SigortaPrimi,
				toplamUcret = sonuc.ToplamUcret,
				oncelik = sonuc.OncelikSeviyesi,
				tahminiTeslimTarihi = sonuc.TahminiTeslimTarihi
			}, 201);
		}

		// ─── DURUM GÜNCELLE (TESLIM_EDILMEDI → iade sagası başlar) ──
		[HttpPut, Route("api/v1/kargolar/{takipNo}/durum"), ApiYetki(Roller = "ADMIN,KURYE", SadeceBaslik = true)]
		public ActionResult DurumGuncelle(string takipNo, DurumIstegi istek) {
			string yeniDurum = istek != null && istek.YeniDurum != null ? istek.YeniDurum.Trim().ToUpperInvariant() : "";
			if (!GecerliDurumlar.Contains(yeniDurum))
				return ApiYanit.Hata(400, "GECERSIZ_DURUM", "yeniDurum geçersiz.", new { izinliDegerler = GecerliDurumlar });

			using (var client = new KargoServisClient()) {
				var mevcut = client.KargoDurumSorgula(takipNo);
				if (mevcut == null)
					return ApiYanit.Hata(404, "BULUNAMADI", "Kargo bulunamadı: " + takipNo);
				if (mevcut.TeslimEdildi || mevcut.IptalEdildi)
					return ApiYanit.Hata(409, "CAKISMA", "Teslim edilmiş ya da iptal edilmiş kargonun durumu değiştirilemez.");

				string oncekiDurum = mevcut.GuncelDurum;
				if (!client.KargoDurumGuncelle(takipNo, yeniDurum, istek.Aciklama ?? ""))
					return ApiYanit.Hata(409, "GUNCELLENEMEDI", "KargoService durumu güncellemedi.");

				if (yeniDurum != "TESLIM_EDILMEDI")
					return ApiYanit.Tamam(new { takipNo, oncekiDurum, yeniDurum });

				// Hata simülasyonu yalnız ADMIN içindir (web ekranındakiyle aynı kural)
				string simulasyon = null;
				if (AktifRol() == "ADMIN" && (istek.HataSimulasyonu == "IADE" || istek.HataSimulasyonu == "PAKET"))
					simulasyon = istek.HataSimulasyonu;

				try {
					int sagaId = SagaKuyrugu.Yayinla(IadeSagaOrkestratoru.MesajTipi, takipNo, oncekiDurum,
						istek.Aciklama, simulasyon, Korelasyon.Aktif);
					Korelasyon.Log("Api.DurumGuncelle", "İade sagası kuyruğa yazıldı: Saga #" + sagaId + ", TakipNo=" + takipNo);

					string sagaAdresi = "/api/v1/kargolar/" + takipNo + "/saga";
					Response.AddHeader("Location", sagaAdresi);
					return ApiYanit.Json(new {
						takipNo, oncekiDurum, yeniDurum,
						saga = new { id = sagaId, durum = SagaKuyrugu.Bekliyor, adres = sagaAdresi, korelasyonId = Korelasyon.Aktif }
					}, 202);
				} catch (Exception ex) {
					// Kuyruğa yazılamadıysa 1. adımı hemen geri al (web ekranıyla aynı)
					client.KargoDurumGuncelle(takipNo, oncekiDurum, "SAGA-TELAFİ: İade süreci başlatılamadı, durum geri alındı.");
					return ApiYanit.Hata(500, "SAGA_BASLATILAMADI",
						"İade süreci başlatılamadı, kargo durumu " + oncekiDurum + " olarak geri alındı. Neden: " + ex.Message);
				}
			}
		}

		// ─── SAGA DURUMU ────────────────────────────────────────────
		[HttpGet, Route("api/v1/kargolar/{takipNo}/saga"), ApiYetki]
		public ActionResult SagaDurumu(string takipNo) {
			var saga = SagaKuyrugu.SonKayit(takipNo);
			if (saga == null)
				return ApiYanit.Hata(404, "BULUNAMADI", "Bu kargo için iade süreci (saga) yok: " + takipNo);
			return ApiYanit.Tamam(SagaOzeti(saga));
		}

		// ─── ÜCRET HESAPLAMA (serverless fonksiyon: Cloudflare Workers) ──
		// Gateway isteği fonksiyona iletir, korelasyon numarasını başlıkla taşır, cevabı aynen döndürür.
		// Fonksiyon veri tutmaz ve veritabanına bağlanmaz; yalnız ücreti hesaplar (KargoService ile aynı formül).
		[HttpGet, Route("api/v1/ucret-hesapla"), ApiYetki]
		public ActionResult UcretHesapla(string agirlikKg, string kargoTuru, bool oncelikli = false, string sigortaTutari = null) {
			string fonksiyonAdresi = ConfigurationManager.AppSettings["UcretFonksiyonuAdresi"];
			if (string.IsNullOrWhiteSpace(fonksiyonAdresi))
				return ApiYanit.Hata(503, "SERVIS_ERISILEMIYOR",
					"Ücret fonksiyonunun adresi tanımlı değil (Web.config appSettings: UcretFonksiyonuAdresi).");

			string adres = fonksiyonAdresi.TrimEnd('/') + "/"
				+ "?agirlikKg=" + Uri.EscapeDataString(agirlikKg ?? "")
				+ "&kargoTuru=" + Uri.EscapeDataString(kargoTuru ?? "STANDART")
				+ "&oncelikli=" + (oncelikli ? "true" : "false")
				+ "&sigortaTutari=" + Uri.EscapeDataString(sigortaTutari ?? "0");

			// .NET 4.5.2 varsayılan olarak TLS 1.0 kullanır; Cloudflare TLS 1.2 ister
			ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;

			var istek = (HttpWebRequest)WebRequest.Create(adres);
			istek.Method = "GET";
			istek.Timeout = 5000;
			istek.Headers.Add(Korelasyon.BaslikAdi, Korelasyon.Aktif ?? Korelasyon.YeniId());
			if (istek.Proxy != null)
				istek.Proxy.Credentials = CredentialCache.DefaultNetworkCredentials;   // kurum proxy'si kimlik isteyebilir

			var sure = Stopwatch.StartNew();
			try {
				using (var yanit = (HttpWebResponse)istek.GetResponse())
					return FonksiyonYaniti(yanit, sure);
			} catch (WebException ex) {
				var hataYaniti = ex.Response as HttpWebResponse;
				if (hataYaniti != null) {
					using (hataYaniti)
						return FonksiyonYaniti(hataYaniti, sure);   // fonksiyonun kendi 400 cevabı aynen döner
				}
				Korelasyon.Log("Api.UcretHesapla", "Ücret fonksiyonuna ulaşılamadı: " + ex.Message, "ERROR");
				return ApiYanit.Hata(503, "SERVIS_ERISILEMIYOR", "Ücret fonksiyonuna (serverless) ulaşılamadı: " + ex.Message);
			}
		}

		private ActionResult FonksiyonYaniti(HttpWebResponse yanit, Stopwatch sure) {
			string metin;
			using (var okuyucu = new StreamReader(yanit.GetResponseStream(), Encoding.UTF8))
				metin = okuyucu.ReadToEnd();

			int durumKodu = (int)yanit.StatusCode;
			Korelasyon.Log("Api.UcretHesapla", "Serverless fonksiyon yanıtı: " + durumKodu + " (" + sure.ElapsedMilliseconds + " ms)",
				durumKodu < 400 ? "INFO" : "WARN");

			// Tarihler metin olarak kalsın (yeniden biçimlenmesin)
			JObject govde;
			try {
				govde = JsonConvert.DeserializeObject<JObject>(metin,
					new JsonSerializerSettings { DateParseHandling = DateParseHandling.None });
			} catch (JsonException) {
				govde = null;
			}
			if (govde == null)   // ör. kurum proxy'sinin HTML hata sayfası
				return ApiYanit.Hata(502, "SERVIS_HATASI", "Ücret fonksiyonundan beklenmeyen yanıt geldi (HTTP " + durumKodu + ").");

			return ApiYanit.Json(govde, durumKodu);
		}

		// ─── İADELER ────────────────────────────────────────────────
		[HttpGet, Route("api/v1/iadeler"), ApiYetki(Roller = "ADMIN")]
		public ActionResult Iadeler() {
			IadeDurumSonuc[] liste;
			using (var client = new IadeServisClient())
				liste = client.TumIadeleriListele();
			return ApiYanit.Tamam((liste ?? new IadeDurumSonuc[0]).Select(i => new {
				iadeNo = i.IadeNo, takipNo = i.TakipNo, iadeNedeni = i.IadeNedeni, guncelDurum = i.GuncelDurum,
				olusturmaTarihi = i.OlusturmaTarihi, iadeTarihi = i.IadeTarihi, tamamlandi = i.Tamamlandi
			}).ToList());
		}

		// ─── TANIMSIZ ADRES ─────────────────────────────────────────
		[Route("api/{*yol}")]
		public ActionResult Bulunamadi(string yol) {
			return ApiYanit.Hata(404, "UC_NOKTA_YOK",
				"Bu adres ve yöntem için uç nokta yok: " + Request.HttpMethod + " /api/" + yol);
		}

		// ─── HATA YÖNETİMİ: arka servis hataları da JSON döner ──────
		protected override void OnException(ExceptionContext filterContext) {
			var ex = filterContext.Exception.GetBaseException();
			int kod; string hataKodu;
			if (ex is EndpointNotFoundException || ex is TimeoutException || ex is CommunicationObjectFaultedException) {
				kod = 503; hataKodu = "SERVIS_ERISILEMIYOR";
			} else if (ex is FaultException) {
				kod = 502; hataKodu = "SERVIS_HATASI";
			} else if (ex is CommunicationException) {
				kod = 503; hataKodu = "SERVIS_ERISILEMIYOR";
			} else {
				kod = 500; hataKodu = "SUNUCU_HATASI";
			}
			Korelasyon.Log("Api.Hata", hataKodu + ": " + ex.Message, "ERROR");
			filterContext.Result = ApiYanit.Hata(kod, hataKodu, ex.Message);
			filterContext.ExceptionHandled = true;
		}

		// ─── YARDIMCILAR ────────────────────────────────────────────
		private ActionResult Dogrula(KargoIstegiV1 istek) {
			if (istek == null)
				return ApiYanit.Hata(400, "GECERSIZ_ISTEK", "İstek gövdesi boş. Content-Type: application/json ile JSON gönderin.");

			istek.KargoTuru = string.IsNullOrWhiteSpace(istek.KargoTuru) ? "STANDART" : istek.KargoTuru.Trim().ToUpperInvariant();
			if (!GecerliKargoTurleri.Contains(istek.KargoTuru))
				ModelState.AddModelError("KargoTuru", "Kargo türü STANDART, HIZLI ya da GECE olmalıdır.");

			if (ModelState.IsValid) return null;
			var detaylar = ModelState
				.Where(m => m.Value.Errors.Count > 0)
				.SelectMany(m => m.Value.Errors.Select(e => new {
					alan = KucukBaslat(m.Key.Substring(m.Key.LastIndexOf('.') + 1)),
					mesaj = string.IsNullOrEmpty(e.ErrorMessage) ? "Geçersiz değer." : e.ErrorMessage
				}))
				.ToList();
			return ApiYanit.Hata(400, "DOGRULAMA_HATASI", "İstekte hatalı alanlar var.", detaylar);
		}

		private static object KargoOzeti(KargoDurumSonuc k) {
			return new {
				takipNo = k.TakipNo,
				guncelDurum = k.GuncelDurum,
				gondericiAdi = k.GondericiAdi,
				aliciAdi = k.AliciAdi,
				aliciAdres = k.AliciAdres,
				olusturmaTarihi = k.OlusturmaTarihi,
				teslimEdildi = k.TeslimEdildi,
				teslimTarihi = k.TeslimTarihi,
				iptalEdildi = k.IptalEdildi
			};
		}

		private static object SagaOzeti(SagaKaydi s) {
			return new {
				id = s.Id,
				durum = s.Durum,
				devamEdiyor = s.DevamEdiyor,
				iadeNo = s.IadeNo,
				korelasyonId = s.KorelasyonId,
				oncekiKargoDurumu = s.OncekiKargoDurumu,
				hataSimulasyonu = s.HataSimulasyonu,
				olusturmaTarihi = s.OlusturmaTarihi,
				tamamlanmaTarihi = s.TamamlanmaTarihi,
				adimlar = s.Adimlar.Select(a => new { tip = a.Tip, zaman = a.Zaman, metin = a.Metin })
			};
		}

		private string AktifRol() {
			var cp = User as ClaimsPrincipal;
			var rol = cp != null ? cp.FindFirst(ClaimTypes.Role) : null;
			return rol != null ? rol.Value : null;
		}

		private static string KucukBaslat(string s) {
			return string.IsNullOrEmpty(s) ? s : char.ToLowerInvariant(s[0]) + s.Substring(1);
		}
	}

	// ─── İSTEK GÖVDELERİ ────────────────────────────────────────────
	public class TokenIstegi {
		public string KullaniciAdi { get; set; }
		public string Sifre { get; set; }
	}

	public class DurumIstegi {
		public string YeniDurum { get; set; }
		public string Aciklama { get; set; }
		public string HataSimulasyonu { get; set; }   // yalnız ADMIN: IADE | PAKET
	}

	public class KargoIstegiV1 {
		[Required(ErrorMessage = "Gönderici adı zorunludur.")]
		public string GondericiAdi { get; set; }
		[Required(ErrorMessage = "Gönderici adresi zorunludur.")]
		public string GondericiAdres { get; set; }
		public string GondericiTelefon { get; set; }
		[Required(ErrorMessage = "Alıcı adı zorunludur.")]
		public string AliciAdi { get; set; }
		[Required(ErrorMessage = "Alıcı adresi zorunludur.")]
		public string AliciAdres { get; set; }
		public string AliciTelefon { get; set; }
		[Range(0.01, 1000, ErrorMessage = "Ağırlık 0,01 ile 1000 kg arasında olmalıdır.")]
		public decimal AgirlikKg { get; set; }
		public string IcerikAciklama { get; set; }
		public decimal? BeyanDegeri { get; set; }
		public string KargoTuru { get; set; }   // STANDART (varsayılan) | HIZLI | GECE
	}

	public class KargoIstegiV2 : KargoIstegiV1 {
		public decimal? SigortaTutari { get; set; }
		public bool OncelikliTeslimat { get; set; }
		public string OzelTalimat { get; set; }
	}

	// ─── JSON YANIT ─────────────────────────────────────────────────
	public static class ApiYanit {
		private static readonly JsonSerializerSettings Ayarlar = new JsonSerializerSettings {
			ContractResolver = new CamelCasePropertyNamesContractResolver(),
			DateFormatString = "yyyy-MM-ddTHH:mm:ss",
			Formatting = Formatting.Indented
		};

		public static ActionResult Tamam(object veri) {
			return Json(veri, 200);
		}

		public static ActionResult Json(object veri, int durumKodu) {
			return new JsonIcerik(JsonConvert.SerializeObject(veri, Ayarlar), durumKodu);
		}

		public static ActionResult Hata(int durumKodu, string kod, string mesaj, object detaylar = null) {
			return Json(new {
				hata = new { kod, mesaj, detaylar },
				korelasyonId = Korelasyon.Aktif,
				zaman = DateTime.Now
			}, durumKodu);
		}

		private class JsonIcerik : ActionResult {
			private readonly string _json;
			private readonly int _durum;

			public JsonIcerik(string json, int durum) {
				_json = json;
				_durum = durum;
			}

			public override void ExecuteResult(ControllerContext context) {
				var yanit = context.HttpContext.Response;
				yanit.StatusCode = _durum;
				yanit.TrySkipIisCustomErrors = true;   // IIS 4xx/5xx'te kendi HTML sayfasını basmasın
				yanit.ContentType = "application/json";
				yanit.ContentEncoding = System.Text.Encoding.UTF8;
				yanit.Write(_json);
			}
		}
	}

	// ─── API KİMLİK/ROL KONTROLÜ (JSON 401/403) ─────────────────────
	public class ApiYetkiAttribute : ActionFilterAttribute {
		public string Roller { get; set; }

		// true: token yalnız "Authorization: Bearer" başlığından kabul edilir (çerez değil)
		public bool SadeceBaslik { get; set; }

		public override void OnActionExecuting(ActionExecutingContext ctx) {
			var istek = ctx.HttpContext.Request;
			var kullanici = ctx.HttpContext.User as ClaimsPrincipal;
			bool girisVar = kullanici != null && kullanici.Identity.IsAuthenticated;
			bool basliktaVar = !string.IsNullOrEmpty(JwtHelper.ExtractFromHeader(istek));

			if (!girisVar || (SadeceBaslik && !basliktaVar)) {
				ctx.HttpContext.Response.AddHeader("WWW-Authenticate", "Bearer");
				ctx.Result = ApiYanit.Hata(401, "YETKISIZ", SadeceBaslik
					? "Bu işlem için 'Authorization: Bearer <token>' başlığı gerekli. Token: POST /api/v1/token"
					: "Geçerli bir token gerekli. Token: POST /api/v1/token");
				return;
			}

			if (!string.IsNullOrEmpty(Roller) && !Roller.Split(',').Any(r => kullanici.IsInRole(r.Trim()))) {
				ctx.Result = ApiYanit.Hata(403, "YASAK", "Bu işlem için gereken rol: " + Roller,
					new { rolunuz = kullanici.FindFirst(ClaimTypes.Role) != null ? kullanici.FindFirst(ClaimTypes.Role).Value : null });
			}
		}
	}
}
