// PaketService/KorelasyonHelper.cs
//
// Korelasyon numarası + merkezi log
//  - API Gateway (KargoWeb) her çağrıya "X-Correlation-ID" HTTP başlığıyla bir numara ekler.
//    Bu başlık varsa servis AYNI numarayı kullanır; yoksa (servis doğrudan çağrıldıysa) kendisi üretir.
//  - Dört proje de aynı klasöre yazar: <çözüm klasörü>\Logs
//    (istenirse Web.config appSettings'e "MerkeziLogKlasoru" eklenerek değiştirilebilir)
//  - Satır biçimi her projede aynıdır, KargoWeb'deki Loglar sayfası bu klasörü okur.

using System;
using System.Configuration;
using System.IO;
using System.ServiceModel;
using System.ServiceModel.Channels;

namespace PaketService {
	public static class KorelasyonHelper {
		public const string BaslikAdi = "X-Correlation-ID";
		private const string DosyaOneki = "paket_";
		private const string IdOneki = "PS-";

		public static readonly string LogKlasoru = KlasoruBul();
		private static readonly object _kilit = new object();

		// Gelen istekte korelasyon numarası varsa onu, yoksa yeni bir numara döndürür
		public static string YeniKorelasyonId() {
			string gelen = GelenKorelasyonId();
			if (gelen != null)
				return gelen;
			return IdOneki + DateTime.Now.ToString("yyMMddHHmmss") + "-" +
				   Guid.NewGuid().ToString("N").Substring(0, 6).ToUpper();
		}

		// WCF isteğinin HTTP başlıklarından X-Correlation-ID'yi okur
		private static string GelenKorelasyonId() {
			try {
				var ctx = OperationContext.Current;
				if (ctx == null)
					return null;
				object ozellik;
				if (!ctx.IncomingMessageProperties.TryGetValue(HttpRequestMessageProperty.Name, out ozellik))
					return null;
				var http = ozellik as HttpRequestMessageProperty;
				string deger = http != null ? http.Headers[BaslikAdi] : null;
				return Gecerli(deger) ? deger : null;
			} catch {
				return null;
			}
		}

		// Log dosyasına zararlı/uzun değer yazılmasın: yalnız harf, rakam, - _ .
		private static bool Gecerli(string deger) {
			if (string.IsNullOrEmpty(deger) || deger.Length > 64)
				return false;
			foreach (char c in deger)
				if (!(char.IsLetterOrDigit(c) || c == '-' || c == '_' || c == '.'))
					return false;
			return true;
		}

		public static void Log(string korelasyonId, string servis,
							   string metot, string mesaj,
							   string seviye = "INFO") {
			try {
				Directory.CreateDirectory(LogKlasoru);
				string dosyaAdi = Path.Combine(LogKlasoru,
					DosyaOneki + DateTime.Now.ToString("yyyyMMdd") + ".log");

				string satir = string.Format(
					"[{0}] [{1}] [KorelasyonID:{2}] [{3}.{4}] {5}",
					DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff"),
					seviye.PadRight(5),
					korelasyonId,
					servis,
					metot,
					(mesaj ?? "").Replace("\r", " ").Replace("\n", " "));

				lock (_kilit) {
					File.AppendAllText(dosyaAdi, satir + Environment.NewLine);
				}
			} catch { }
		}

		public static void LogHata(string korelasyonId, string servis,
								   string metot, Exception ex) {
			Log(korelasyonId, servis, metot, "HATA: " + ex.Message, "ERROR");
		}

		// Varsayılan: proje klasörünün bir üstü (çözüm klasörü) + \Logs
		private static string KlasoruBul() {
			string ayar = ConfigurationManager.AppSettings["MerkeziLogKlasoru"];
			if (!string.IsNullOrEmpty(ayar))
				return ayar;
			return Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "Logs"));
		}
	}
}