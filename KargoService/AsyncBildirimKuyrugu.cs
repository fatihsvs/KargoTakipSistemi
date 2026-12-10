// KargoService/AsyncBildirimKuyrugu.cs
// Asenkron bildirim kuyruğu simülasyonu

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;

namespace KargoService {
	public static class AsyncBildirimKuyrugu {
		private static readonly Queue<BildirimMesaji> _kuyruk =
			new Queue<BildirimMesaji>();
		private static readonly object _kilit = new object();

		private static readonly string LogKlasoru =
			Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Logs");

		// PRODUCER: Kuyruğa mesaj ekle
		public static void Ekle(string korelasyonId, string takipNo,
								 string olay, string mesaj) {
			var bildirim = new BildirimMesaji {
				KorelasyonId = korelasyonId,
				TakipNo = takipNo,
				Olay = olay,
				Mesaj = mesaj,
				Zaman = DateTime.Now
			};

			lock (_kilit) {
				_kuyruk.Enqueue(bildirim);
			}

			// Arka planda işle (async pattern)
			ThreadPool.QueueUserWorkItem(_ => IslemAsync(bildirim));

			KorelasyonHelper.Log(korelasyonId, "AsyncKuyruk", "Ekle",
				string.Format("Kuyruğa eklendi. Olay={0} TakipNo={1}", olay, takipNo));
		}

		// CONSUMER: Mesajı asenkron işle
		private static void IslemAsync(BildirimMesaji mesaj) {
			try {
				Thread.Sleep(500); // Ağ gecikmesi simülasyonu

				if (!Directory.Exists(LogKlasoru))
					Directory.CreateDirectory(LogKlasoru);

				string dosya = Path.Combine(LogKlasoru, "bildirimler.log");
				string satir = string.Format(
					"[{0}] [KorelasyonID:{1}] [Olay:{2}] TakipNo:{3} | {4}",
					mesaj.Zaman.ToString("yyyy-MM-dd HH:mm:ss"),
					mesaj.KorelasyonId,
					mesaj.Olay,
					mesaj.TakipNo,
					mesaj.Mesaj);

				lock (_kilit) {
					File.AppendAllText(dosya, satir + Environment.NewLine);
				}

				KorelasyonHelper.Log(mesaj.KorelasyonId, "AsyncKuyruk", "IslemAsync",
					"Bildirim işlendi. Olay=" + mesaj.Olay);
			} catch (Exception ex) {
				KorelasyonHelper.Log(mesaj.KorelasyonId, "AsyncKuyruk", "IslemAsync",
					"Hata: " + ex.Message, "ERROR");
			}
		}

		public static int KuyrukBoyutu() {
			lock (_kilit) { return _kuyruk.Count; }
		}
	}

	public class BildirimMesaji {
		public string KorelasyonId { get; set; }
		public string TakipNo { get; set; }
		public string Olay { get; set; }
		public string Mesaj { get; set; }
		public DateTime Zaman { get; set; }
	}
}