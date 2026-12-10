// KargoTakip.Tests/OndalikSayiTestleri.cs
// Testte bulunan hata: "2,5" kg girilince form reddediliyordu.
// OndalikModelBinder hem virgülü hem noktayı kabul etmeli, sayı olmayan girişte hata vermeli.

using System.Collections.Specialized;
using System.Globalization;
using System.Web.Mvc;
using KargoWeb.Helpers;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace KargoTakip.Tests {

	[TestClass]
	public class OndalikSayiTestleri {

		private static object Bagla(string girilen, ModelStateDictionary durum) {
			var baglam = new ModelBindingContext {
				ModelName = "AgirlikKg",
				ModelMetadata = ModelMetadataProviders.Current.GetMetadataForType(null, typeof(decimal)),
				ModelState = durum,
				ValueProvider = new NameValueCollectionValueProvider(
					new NameValueCollection { { "AgirlikKg", girilen } }, CultureInfo.InvariantCulture)
			};
			return new OndalikModelBinder().BindModel(new ControllerContext(), baglam);
		}

		[TestMethod]
		public void VirgulluSayi_Okunur() {
			Assert.AreEqual(2.5m, Bagla("2,5", new ModelStateDictionary()));
		}

		[TestMethod]
		public void NoktaliSayi_Okunur() {
			Assert.AreEqual(2.5m, Bagla("2.5", new ModelStateDictionary()));
		}

		[TestMethod]
		public void SayiOlmayanGiris_HataVerir() {
			var durum = new ModelStateDictionary();

			object sonuc = Bagla("abc", durum);

			Assert.IsNull(sonuc);
			Assert.IsFalse(durum.IsValid, "Geçersiz girişte doğrulama hatası eklenmedi.");
		}

		[TestMethod]
		public void BosGiris_DegerYok() {
			Assert.IsNull(Bagla("", new ModelStateDictionary()));
		}
	}
}
