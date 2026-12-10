// KargoTakip.Tests/ApiYetkiTestleri.cs
// API yetki filtresi (ApiYetki): giriş yoksa 401, rol yetmiyorsa 403,
// veri değiştiren uçlarda yalnız "Authorization: Bearer" başlığı kabul edilir (çerezle gelen istek 401).

using System.Collections.Generic;
using System.Security.Principal;
using System.Web.Mvc;
using KargoWeb.Controllers;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace KargoTakip.Tests {

	[TestClass]
	public class ApiYetkiTestleri {

		/// <summary>Filtreyi verilen kullanıcıyla çalıştırır; filtre isteği durdurduysa yanıtı, geçirdiyse null döner.</summary>
		private static YanitBilgisi FiltreyiCalistir(ApiYetkiAttribute filtre, IPrincipal kullanici) {
			var api = new KargoApiController();
			var baglam = TestYardimci.Baglam(api, kullanici);
			var aksiyon = new ReflectedActionDescriptor(
				typeof(KargoApiController).GetMethod("Iadeler"), "Iadeler",
				new ReflectedControllerDescriptor(typeof(KargoApiController)));
			var filtreBaglami = new ActionExecutingContext(baglam, aksiyon, new Dictionary<string, object>());

			filtre.OnActionExecuting(filtreBaglami);

			return filtreBaglami.Result == null ? null : TestYardimci.Calistir(filtreBaglami.Result, baglam);
		}

		[TestMethod]
		public void GirisYok_401() {
			var yanit = FiltreyiCalistir(new ApiYetkiAttribute { Roller = "ADMIN" }, null);

			Assert.IsNotNull(yanit, "Girişsiz istek geçirildi.");
			Assert.AreEqual(401, yanit.DurumKodu);
			Assert.AreEqual("YETKISIZ", yanit.HataKodu);
		}

		[TestMethod]
		public void KuryeAdminUcuna_403_RoluGosterilir() {
			var yanit = FiltreyiCalistir(new ApiYetkiAttribute { Roller = "ADMIN" },
				TestYardimci.Kullanici("kurye1", "KURYE"));

			Assert.IsNotNull(yanit, "Yetkisiz rol geçirildi.");
			Assert.AreEqual(403, yanit.DurumKodu);
			Assert.AreEqual("YASAK", yanit.HataKodu);
			Assert.AreEqual("KURYE", (string)yanit.Govde.SelectToken("hata.detaylar.rolunuz"));
		}

		[TestMethod]
		public void AdminAdminUcuna_Gecer() {
			var yanit = FiltreyiCalistir(new ApiYetkiAttribute { Roller = "ADMIN" },
				TestYardimci.Kullanici("fatih", "ADMIN"));

			Assert.IsNull(yanit, "Yetkili kullanıcı durduruldu.");
		}

		[TestMethod]
		public void IkiRolluUc_KuryeGecer() {
			var yanit = FiltreyiCalistir(new ApiYetkiAttribute { Roller = "ADMIN,KURYE" },
				TestYardimci.Kullanici("kurye1", "KURYE"));

			Assert.IsNull(yanit);
		}

		[TestMethod]
		public void VeriDegistirenUc_CerezleGelirse_401() {
			// Kullanıcı tarayıcıda giriş yapmış (çerez) ama istekte Bearer başlığı yok: CSRF koruması
			var yanit = FiltreyiCalistir(new ApiYetkiAttribute { Roller = "ADMIN,KURYE", SadeceBaslik = true },
				TestYardimci.Kullanici("fatih", "ADMIN"));

			Assert.IsNotNull(yanit, "Bearer başlığı olmadan veri değiştiren isteğe izin verildi.");
			Assert.AreEqual(401, yanit.DurumKodu);
			Assert.AreEqual("YETKISIZ", yanit.HataKodu);
		}
	}
}
