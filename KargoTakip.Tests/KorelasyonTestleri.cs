// KargoTakip.Tests/KorelasyonTestleri.cs
// Korelasyon numarası: istemcinin gönderdiği geçerli numara aynen kullanılır,
// log dosyasını bozabilecek numaralar reddedilip yerine gateway numarası üretilir.

using System.Text.RegularExpressions;
using KargoWeb.Helpers;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace KargoTakip.Tests {

	[TestClass]
	public class KorelasyonTestleri {

		[TestCleanup]
		public void Temizle() {
			Korelasyon.ArkaPlanBitir();
		}

		[TestMethod]
		public void GecerliNumara_AynenKullanilir() {
			Korelasyon.ArkaPlanBaslat("PM-1764835660000");

			Assert.AreEqual("PM-1764835660000", Korelasyon.Aktif);
		}

		[TestMethod]
		public void SatirSonuIcerenNumara_Reddedilir() {
			// Log satırı enjeksiyonu denemesi: sahte bir log satırı eklemeye çalışır
			Korelasyon.ArkaPlanBaslat("abc\r\n[ERROR] sahte satir");

			StringAssert.StartsWith(Korelasyon.Aktif, "GW-");
		}

		[TestMethod]
		public void CokUzunNumara_Reddedilir() {
			Korelasyon.ArkaPlanBaslat(new string('A', 65));

			StringAssert.StartsWith(Korelasyon.Aktif, "GW-");
		}

		[TestMethod]
		public void UretilenNumara_BeklenenBicimde() {
			StringAssert.Matches(Korelasyon.YeniId(), new Regex(@"^GW-\d{12}-[0-9A-F]{6}$"));
		}
	}
}
