// KargoTakip.Tests/RabbitMqTestleri.cs
// RabbitMQ mesaj biçimi ve adres tanımlı değilken sistemin RabbitMQ'ya bağlanmaya çalışmaması.
// (Gerçek RabbitMQ bağlantısı gerekmez; uçtan uca akış Postman ve Takip ekranıyla denenir.)

using System;
using KargoWeb.Saga;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace KargoTakip.Tests {

	[TestClass]
	public class RabbitMqTestleri {

		[TestMethod]
		public void KuyrukMesaji_GidipGelince_AyniKalir() {
			var gonderilen = new KuyrukMesaji {
				SagaId = 42,
				TakipNo = "KRG-261205-12345",
				MesajTipi = "TESLIM_EDILEMEDI",
				KorelasyonId = "PM-1764835660000",
				Zaman = new DateTime(2026, 12, 5, 10, 30, 0)
			};

			KuyrukMesaji alinan = RabbitMqKuyrugu.MesajCoz(RabbitMqKuyrugu.MesajOlustur(gonderilen));

			Assert.AreEqual(42, alinan.SagaId);
			Assert.AreEqual("KRG-261205-12345", alinan.TakipNo);
			Assert.AreEqual("TESLIM_EDILEMEDI", alinan.MesajTipi);
			Assert.AreEqual("PM-1764835660000", alinan.KorelasyonId, "Korelasyon numarası kuyrukta kayboldu.");
			Assert.AreEqual(gonderilen.Zaman, alinan.Zaman);
		}

		[TestMethod]
		public void AdresTanimliDegilse_RabbitMqKullanilmaz() {
			// Test ortamında Web.config yok: saga veritabanı kuyruğuyla çalışmalı
			Assert.IsFalse(RabbitMqKuyrugu.Tanimli);
			Assert.IsFalse(RabbitMqKuyrugu.Bagli);
			Assert.IsFalse(RabbitMqKuyrugu.DinlemeBasladi);
		}

		[TestMethod]
		public void AdresTanimliDegilse_GonderimAcikHataVerir() {
			try {
				RabbitMqKuyrugu.Gonder(1, "KRG-261205-12345", "TESLIM_EDILEMEDI", "PM-1");
				Assert.Fail("Adres tanımlı değilken gönderim hata vermedi.");
			} catch (InvalidOperationException ex) {
				StringAssert.Contains(ex.Message, "RabbitMqAdresi");
			}
		}
	}
}
