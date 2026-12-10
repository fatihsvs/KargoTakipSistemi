// KargoTakip.Tests/KirpmaTestleri.cs
// Testte bulunan hata: isimler sonda boşlukla kaydediliyordu ("kamil ").
// KirpanModelBinder metinleri kırpmalı, şifrelere dokunmamalı.

using System.Collections.Specialized;
using System.Globalization;
using System.Web.Mvc;
using KargoWeb.Controllers;
using KargoWeb.Helpers;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace KargoTakip.Tests {

	[TestClass]
	public class KirpmaTestleri {

		private static object Bagla<T>(NameValueCollection degerler) {
			var baglam = new ModelBindingContext {
				ModelMetadata = ModelMetadataProviders.Current.GetMetadataForType(null, typeof(T)),
				ModelName = "",
				FallbackToEmptyPrefix = true,
				ModelState = new ModelStateDictionary(),
				ValueProvider = new NameValueCollectionValueProvider(degerler, CultureInfo.InvariantCulture)
			};
			return new KirpanModelBinder().BindModel(new ControllerContext(), baglam);
		}

		[TestMethod]
		public void Isimler_BasVeSonBosluklarindanKirpilir() {
			var istek = (KargoIstegiV1)Bagla<KargoIstegiV1>(new NameValueCollection {
				{ "GondericiAdi", "  kamil  " },
				{ "AliciAdi", "hikmet " },
				{ "AliciAdres", " istanbul" }
			});

			Assert.AreEqual("kamil", istek.GondericiAdi);
			Assert.AreEqual("hikmet", istek.AliciAdi);
			Assert.AreEqual("istanbul", istek.AliciAdres);
		}

		[TestMethod]
		public void SifreKirpilmaz_KullaniciAdiKirpilir() {
			var istek = (TokenIstegi)Bagla<TokenIstegi>(new NameValueCollection {
				{ "KullaniciAdi", " fatih " },
				{ "Sifre", " gizli " }
			});

			Assert.AreEqual("fatih", istek.KullaniciAdi);
			Assert.AreEqual(" gizli ", istek.Sifre, "Şifredeki boşluklar silinmemeli.");
		}
	}
}
