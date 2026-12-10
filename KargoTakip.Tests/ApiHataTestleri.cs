// KargoTakip.Tests/ApiHataTestleri.cs
// REST API'nin geçersiz isteklere doğru HTTP durum kodu ve tutarlı hata gövdesiyle cevap vermesi.
// Bu durumların hepsi WCF servislerine gidilmeden, gateway'de yakalanır.

using System.Linq;
using KargoWeb.Controllers;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Newtonsoft.Json.Linq;

namespace KargoTakip.Tests {

	[TestClass]
	public class ApiHataTestleri {

		private KargoApiController _api;
		private System.Web.Mvc.ControllerContext _baglam;

		[TestInitialize]
		public void Hazirla() {
			_api = new KargoApiController();
			_baglam = TestYardimci.Baglam(_api, TestYardimci.Kullanici("fatih", "ADMIN"));
		}

		[TestMethod]
		public void GecersizDurum_400_IzinliDegerlerListelenir() {
			var sonuc = _api.DurumGuncelle("KRG-261204-26228", new DurumIstegi { YeniDurum = "UCUYOR" });

			var yanit = TestYardimci.Calistir(sonuc, _baglam);

			Assert.AreEqual(400, yanit.DurumKodu);
			Assert.AreEqual("GECERSIZ_DURUM", yanit.HataKodu);
			var izinli = yanit.Govde.SelectToken("hata.detaylar.izinliDegerler").Values<string>().ToList();
			CollectionAssert.Contains(izinli, "TESLIM_EDILMEDI");
		}

		[TestMethod]
		public void TokenIstegiEksik_400() {
			var yanit = TestYardimci.Calistir(
				_api.Token(new TokenIstegi { KullaniciAdi = "fatih", Sifre = "" }), _baglam);

			Assert.AreEqual(400, yanit.DurumKodu);
			Assert.AreEqual("GECERSIZ_ISTEK", yanit.HataKodu);
		}

		[TestMethod]
		public void KargoIstegiBos_400() {
			var yanit = TestYardimci.Calistir(_api.KargoOlusturV1(null), _baglam);

			Assert.AreEqual(400, yanit.DurumKodu);
			Assert.AreEqual("GECERSIZ_ISTEK", yanit.HataKodu);
		}

		[TestMethod]
		public void GecersizKargoTuru_400_HataliAlanBelirtilir() {
			var istek = new KargoIstegiV1 {
				GondericiAdi = "Test", GondericiAdres = "Sakarya",
				AliciAdi = "Test", AliciAdres = "Ankara",
				AgirlikKg = 2.5m, KargoTuru = "UCAK"
			};

			var yanit = TestYardimci.Calistir(_api.KargoOlusturV1(istek), _baglam);

			Assert.AreEqual(400, yanit.DurumKodu);
			Assert.AreEqual("DOGRULAMA_HATASI", yanit.HataKodu);
			Assert.AreEqual("kargoTuru", (string)yanit.Govde.SelectToken("hata.detaylar[0].alan"));
		}

		[TestMethod]
		public void TanimsizAdres_404() {
			var yanit = TestYardimci.Calistir(_api.Bulunamadi("v1/olmayan"), _baglam);

			Assert.AreEqual(404, yanit.DurumKodu);
			Assert.AreEqual("UC_NOKTA_YOK", yanit.HataKodu);
			StringAssert.Contains((string)yanit.Govde.SelectToken("hata.mesaj"), "GET /api/v1/olmayan");
		}

		[TestMethod]
		public void UcretFonksiyonuAdresiYoksa_503() {
			// Test ortamında Web.config yok: fonksiyon adresi tanımsız, gateway 503 ile açıkça bildirmeli
			var yanit = TestYardimci.Calistir(_api.UcretHesapla("2,5", "HIZLI"), _baglam);

			Assert.AreEqual(503, yanit.DurumKodu);
			Assert.AreEqual("SERVIS_ERISILEMIYOR", yanit.HataKodu);
		}

		[TestMethod]
		public void HataGovdesi_HerZamanAyniBicimde() {
			var yanit = TestYardimci.Calistir(_api.Bulunamadi("v9/deneme"), _baglam);

			// { "hata": { "kod", "mesaj", "detaylar" }, "korelasyonId", "zaman" }
			var hata = yanit.Govde["hata"] as JObject;
			Assert.IsNotNull(hata, "'hata' nesnesi yok.");
			Assert.IsNotNull(hata.Property("kod"));
			Assert.IsNotNull(hata.Property("mesaj"));
			Assert.IsNotNull(hata.Property("detaylar"));
			Assert.IsNotNull(yanit.Govde.Property("korelasyonId"));
			Assert.IsNotNull(yanit.Govde.Property("zaman"));
		}
	}
}
