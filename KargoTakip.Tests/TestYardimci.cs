// KargoTakip.Tests/TestYardimci.cs
// MVC sonuçlarını IIS olmadan çalıştırmak için gerçek bir HttpContext kurar,
// yanıtın durum kodunu ve JSON gövdesini okur. Veritabanına ve WCF servislerine dokunmaz.

using System.IO;
using System.Security.Claims;
using System.Security.Principal;
using System.Web;
using System.Web.Mvc;
using System.Web.Routing;
using Newtonsoft.Json.Linq;

namespace KargoTakip.Tests {

	/// <summary>Çalıştırılan bir ActionResult'ın HTTP durum kodu ve JSON gövdesi.</summary>
	public class YanitBilgisi {
		public int DurumKodu { get; set; }
		public JObject Govde { get; set; }

		/// <summary>Hata gövdesindeki "hata.kod" alanı (ör. YETKISIZ).</summary>
		public string HataKodu {
			get { return Govde == null ? null : (string)Govde.SelectToken("hata.kod"); }
		}
	}

	public static class TestYardimci {
		private const string YaziciAnahtari = "test.yanit.yazici";

		/// <summary>Controller için sahte olmayan, bellekte çalışan bir istek bağlamı kurar.</summary>
		public static ControllerContext Baglam(Controller controller, IPrincipal kullanici = null) {
			var yazici = new StringWriter();
			var istek = new HttpRequest("", "http://localhost/api/v1/test", "");
			var http = new HttpContext(istek, new HttpResponse(yazici));
			http.User = kullanici;
			http.Items[YaziciAnahtari] = yazici;

			var baglam = new ControllerContext(new HttpContextWrapper(http), new RouteData(), controller);
			controller.ControllerContext = baglam;
			return baglam;
		}

		/// <summary>Sonucu çalıştırır; durum kodunu ve yazılan JSON'u döndürür.</summary>
		public static YanitBilgisi Calistir(ActionResult sonuc, ControllerContext baglam) {
			sonuc.ExecuteResult(baglam);
			var yazici = (StringWriter)baglam.HttpContext.Items[YaziciAnahtari];
			string metin = yazici.ToString();
			return new YanitBilgisi {
				DurumKodu = baglam.HttpContext.Response.StatusCode,
				Govde = string.IsNullOrEmpty(metin) ? null : JObject.Parse(metin)
			};
		}

		/// <summary>Giriş yapmış bir kullanıcı (JWT doğrulandıktan sonraki hâli gibi).</summary>
		public static ClaimsPrincipal Kullanici(string ad, string rol) {
			var kimlik = new ClaimsIdentity(new[] {
				new Claim(ClaimTypes.Name, ad),
				new Claim(ClaimTypes.Role, rol)
			}, "Test");
			return new ClaimsPrincipal(kimlik);
		}
	}
}
