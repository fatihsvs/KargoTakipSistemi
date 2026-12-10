// KargoWeb/Helpers/Korelasyon.cs
//
// Korelasyon numarası (X-Correlation-ID) ve merkezi log — API Gateway tarafı
//  - Her istek Global.asax'ta bir numara alır (istemci X-Correlation-ID gönderdiyse aynısı kullanılır).
//  - Servislere giden her WCF çağrısına bu numara HTTP başlığı olarak eklenir (KorelasyonBasligi*, Web.config).
//  - Saga tüketicisi arka planda çalışırken sagayı başlatan isteğin numarasını kullanır (ArkaPlanBaslat).
//  - Dört proje aynı klasöre yazar: <çözüm klasörü>\Logs ; Loglar sayfası bu klasörde arama yapar.

using System;
using System.Collections.Generic;
using System.Configuration;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.ServiceModel;
using System.ServiceModel.Channels;
using System.ServiceModel.Configuration;
using System.ServiceModel.Description;
using System.ServiceModel.Dispatcher;
using System.Text;
using System.Text.RegularExpressions;
using System.Web;

namespace KargoWeb.Helpers {

	public static class Korelasyon {
		public const string BaslikAdi = "X-Correlation-ID";
		private const string Anahtar = "KorelasyonId";
		private const string SureAnahtari = "KorelasyonSure";
		private const string SessizAnahtari = "KorelasyonSessiz";
		private const string ServisAdi = "KargoWeb";
		private const string ZamanBicimi = "yyyy-MM-dd HH:mm:ss.fff";

		public static readonly string LogKlasoru = KlasoruBul();
		private static readonly object _kilit = new object();

		// Arka plan işleri (saga tüketicisi) için: HttpContext yokken geçerli numara
		[ThreadStatic]
		private static string _arkaPlanId;

		// O anki isteğin ya da arka plan işinin korelasyon numarası
		public static string Aktif {
			get {
				var ctx = HttpContext.Current;
				if (ctx != null)
					return ctx.Items[Anahtar] as string;
				return _arkaPlanId;
			}
		}

		public static string YeniId() {
			return "GW-" + DateTime.Now.ToString("yyMMddHHmmss") + "-" +
				   Guid.NewGuid().ToString("N").Substring(0, 6).ToUpper();
		}

		// ── İstek başı / sonu (Global.asax) ─────────────────────────
		public static void IstekBaslat(HttpContext ctx) {
			var istek = ctx.Request;
			if (!string.IsNullOrEmpty(istek.CurrentExecutionFilePathExtension))
				return;   // css, js, resim...
			if (istek.Path.StartsWith("/__browserLink", StringComparison.OrdinalIgnoreCase))
				return;   // VS Browser Link

			string gelen = istek.Headers[BaslikAdi];
			string id = Gecerli(gelen) ? gelen : YeniId();
			ctx.Items[Anahtar] = id;
			ctx.Items[SureAnahtari] = Stopwatch.StartNew();
			ctx.Response.AppendHeader(BaslikAdi, id);

			// Log ekranının kendi istekleri loglara karışmasın
			bool sessiz = istek.Path.StartsWith("/Kargo/Loglar", StringComparison.OrdinalIgnoreCase);
			ctx.Items[SessizAnahtari] = sessiz;
			if (!sessiz)
				Log("Istek", istek.HttpMethod + " " + istek.RawUrl);
		}

		public static void IstekBitir(HttpContext ctx) {
			if (ctx.Items[Anahtar] == null || true.Equals(ctx.Items[SessizAnahtari]))
				return;
			var sure = ctx.Items[SureAnahtari] as Stopwatch;
			string kullanici = ctx.User != null && ctx.User.Identity.IsAuthenticated ? ctx.User.Identity.Name : "-";
			Log("Yanit", ctx.Response.StatusCode + " (" + (sure != null ? sure.ElapsedMilliseconds : 0) +
				" ms) kullanıcı=" + kullanici);
		}

		// ── Arka plan (saga tüketicisi) ─────────────────────────────
		public static void ArkaPlanBaslat(string id) {
			_arkaPlanId = Gecerli(id) ? id : YeniId();
		}

		public static void ArkaPlanBitir() {
			_arkaPlanId = null;
		}

		// Kodla oluşturulan WCF istemcilerine (ör. V2) başlık davranışını ekler
		public static void BaslikEkle(ServiceEndpoint endpoint) {
			if (endpoint.Behaviors.Find<KorelasyonBasligiBehavior>() == null)
				endpoint.Behaviors.Add(new KorelasyonBasligiBehavior());
		}

		// ── Log yazma ───────────────────────────────────────────────
		public static void Log(string metot, string mesaj, string seviye = "INFO") {
			try {
				Directory.CreateDirectory(LogKlasoru);
				string dosya = Path.Combine(LogKlasoru, "gateway_" + DateTime.Now.ToString("yyyyMMdd") + ".log");
				string satir = string.Format("[{0}] [{1}] [KorelasyonID:{2}] [{3}.{4}] {5}",
					DateTime.Now.ToString(ZamanBicimi, CultureInfo.InvariantCulture),
					seviye.PadRight(5),
					Aktif ?? "-",
					ServisAdi,
					metot,
					(mesaj ?? "").Replace("\r", " ").Replace("\n", " "));
				lock (_kilit) {
					File.AppendAllText(dosya, satir + Environment.NewLine);
				}
			} catch { }
		}

		// ── Log arama (Loglar sayfası) ──────────────────────────────
		private static readonly Regex SatirDeseni = new Regex(
			@"^\[(?<zaman>[^\]]+)\] \[(?<seviye>[^\]]+)\] \[KorelasyonID:(?<id>[^\]]*)\] \[(?<servis>[^\].]+)\.(?<metot>[^\]]*)\] (?<mesaj>.*)$");

		public static DateTime GunCoz(string tarih) {
			DateTime gun;
			return DateTime.TryParseExact(tarih ?? "", "yyyy-MM-dd", CultureInfo.InvariantCulture,
				DateTimeStyles.None, out gun) ? gun : DateTime.Today;
		}

		// Seçilen günün tüm log dosyalarında arar, zamana göre sıralı döndürür.
		// Arama boşsa en son satırları, doluysa ilk eşleşenleri verir.
		public static List<LogSatiri> Ara(DateTime gun, string aranan, int enFazla) {
			var sonuc = new List<LogSatiri>();
			if (!Directory.Exists(LogKlasoru))
				return sonuc;
			aranan = (aranan ?? "").Trim();

			foreach (string dosya in Directory.GetFiles(LogKlasoru, "*_" + gun.ToString("yyyyMMdd") + ".log")) {
				string kaynak = Path.GetFileName(dosya);
				foreach (string ham in SatirlariOku(dosya)) {
					if (aranan.Length > 0 && ham.IndexOf(aranan, StringComparison.OrdinalIgnoreCase) < 0)
						continue;
					var m = SatirDeseni.Match(ham.TrimStart('﻿'));
					if (!m.Success)
						continue;
					DateTime zaman;
					DateTime.TryParseExact(m.Groups["zaman"].Value, ZamanBicimi, CultureInfo.InvariantCulture,
						DateTimeStyles.None, out zaman);
					sonuc.Add(new LogSatiri {
						Zaman = zaman,
						Seviye = m.Groups["seviye"].Value.Trim(),
						KorelasyonId = m.Groups["id"].Value,
						Servis = m.Groups["servis"].Value,
						Metot = m.Groups["metot"].Value,
						Mesaj = m.Groups["mesaj"].Value,
						Dosya = kaynak
					});
				}
			}

			var sirali = sonuc.OrderBy(s => s.Zaman).ToList();
			if (sirali.Count > enFazla)
				sirali = aranan.Length == 0
					? sirali.Skip(sirali.Count - enFazla).ToList()
					: sirali.Take(enFazla).ToList();
			return sirali;
		}

		// Servisler yazarken de okunabilsin diye paylaşımlı açılır
		private static List<string> SatirlariOku(string dosya) {
			var satirlar = new List<string>();
			try {
				using (var fs = new FileStream(dosya, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
				using (var sr = new StreamReader(fs, Encoding.UTF8)) {
					string s;
					while ((s = sr.ReadLine()) != null)
						satirlar.Add(s);
				}
			} catch { }
			return satirlar;
		}

		// Yalnız harf, rakam, - _ . ve en fazla 64 karakter (log dosyasına zararlı değer yazılmasın)
		private static bool Gecerli(string deger) {
			if (string.IsNullOrEmpty(deger) || deger.Length > 64)
				return false;
			foreach (char c in deger)
				if (!(char.IsLetterOrDigit(c) || c == '-' || c == '_' || c == '.'))
					return false;
			return true;
		}

		// Varsayılan: proje klasörünün bir üstü (çözüm klasörü) + \Logs
		private static string KlasoruBul() {
			string ayar = ConfigurationManager.AppSettings["MerkeziLogKlasoru"];
			if (!string.IsNullOrEmpty(ayar))
				return ayar;
			return Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "Logs"));
		}
	}

	public class LogSatiri {
		public DateTime Zaman { get; set; }
		public string Seviye { get; set; }
		public string KorelasyonId { get; set; }
		public string Servis { get; set; }
		public string Metot { get; set; }
		public string Mesaj { get; set; }
		public string Dosya { get; set; }
	}

	// ── WCF: servislere giden her çağrıya X-Correlation-ID başlığını ekler ──
	public class KorelasyonBasligiInspector: IClientMessageInspector {
		public object BeforeSendRequest(ref Message request, IClientChannel channel) {
			string id = Korelasyon.Aktif;
			if (string.IsNullOrEmpty(id))
				return null;

			object ozellik;
			HttpRequestMessageProperty http;
			if (request.Properties.TryGetValue(HttpRequestMessageProperty.Name, out ozellik)) {
				http = (HttpRequestMessageProperty)ozellik;
			} else {
				http = new HttpRequestMessageProperty();
				request.Properties.Add(HttpRequestMessageProperty.Name, http);
			}
			http.Headers[Korelasyon.BaslikAdi] = id;
			return null;
		}

		public void AfterReceiveReply(ref Message reply, object correlationState) { }
	}

	public class KorelasyonBasligiBehavior: IEndpointBehavior {
		public void AddBindingParameters(ServiceEndpoint endpoint, BindingParameterCollection bindingParameters) { }

		public void ApplyClientBehavior(ServiceEndpoint endpoint, ClientRuntime clientRuntime) {
			clientRuntime.MessageInspectors.Add(new KorelasyonBasligiInspector());
		}

		public void ApplyDispatchBehavior(ServiceEndpoint endpoint, EndpointDispatcher endpointDispatcher) { }

		public void Validate(ServiceEndpoint endpoint) { }
	}

	// Web.config'te <korelasyonBasligi /> olarak kullanılabilmesi için
	public class KorelasyonBasligiElement: BehaviorExtensionElement {
		public override Type BehaviorType {
			get { return typeof(KorelasyonBasligiBehavior); }
		}

		protected override object CreateBehavior() {
			return new KorelasyonBasligiBehavior();
		}
	}
}