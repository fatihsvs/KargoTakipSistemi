using System;
using System.Web;
using System.Web.Helpers;
using System.Web.Mvc;
using System.Web.Optimization;
using System.Web.Routing;
using KargoWeb.Helpers;

namespace KargoWeb {
	public class MvcApplication: System.Web.HttpApplication {
		protected void Application_Start() {
			AreaRegistration.RegisterAllAreas();
			FilterConfig.RegisterGlobalFilters(GlobalFilters.Filters);
			RouteConfig.RegisterRoutes(RouteTable.Routes);
			BundleConfig.RegisterBundles(BundleTable.Bundles);
			AntiForgeryConfig.UniqueClaimTypeIdentifier = System.Security.Claims.ClaimTypes.Name;

			// Formdan ve API'den gelen metinlerin başındaki/sonundaki boşluklar kırpılsın (şifreler hariç)
			ModelBinders.Binders.DefaultBinder = new KirpanModelBinder();

			// Ondalık sayılar hem 2,5 hem 2.5 olarak yazılabilsin
			ModelBinders.Binders.Add(typeof(decimal), new OndalikModelBinder());
			ModelBinders.Binders.Add(typeof(decimal?), new OndalikModelBinder());

			// Saga tüketicisi: RabbitMQ kuyruğunu dinler (veritabanı yedeği de arka planda çalışır)
			Saga.IadeSagaOrkestratoru.Baslat();
		}

		// Her isteğe korelasyon numarası ver (istemci X-Correlation-ID gönderdiyse onu kullan),
		// numarayı yanıt başlığına ekle ve isteği merkezi loga yaz.
		protected void Application_BeginRequest(object sender, EventArgs e) {
			Korelasyon.IstekBaslat(Context);
		}

		protected void Application_EndRequest(object sender, EventArgs e) {
			Korelasyon.IstekBitir(Context);
		}

		// Yakalanmamış hatalar da aynı numarayla loga düşsün
		protected void Application_Error(object sender, EventArgs e) {
			var hata = Server.GetLastError();
			if (hata != null)
				Korelasyon.Log("Hata", hata.GetBaseException().Message, "ERROR");
		}

		// JWT'yi istek hattının en başında doğrula ve kullanıcıyı tanıt.
		// [ValidateAntiForgeryToken] action filtrelerinden ÖNCE çalıştığı için,
		// kullanıcı burada tanınmazsa form doğrulaması "farklı kullanıcı" hatası verir.
		// [JwtAuth] filtresi rol kontrolü için olduğu gibi çalışmaya devam eder.
		protected void Application_PostAuthenticateRequest(object sender, EventArgs e) {
			string token = JwtHelper.ExtractFromHeader(new HttpRequestWrapper(Request));
			if (string.IsNullOrEmpty(token)) {
				var cookie = Request.Cookies["jwt_token"];
				token = cookie != null ? cookie.Value : null;
			}
			if (string.IsNullOrEmpty(token)) return;

			var principal = JwtHelper.Validate(token);
			if (principal != null) {
				HttpContext.Current.User = principal;
				System.Threading.Thread.CurrentPrincipal = principal;
			}
		}

		// Oturum (Session) 20 dakikada düşer ama JWT 8 saat geçerlidir.
		// Session boşalmışsa menüler kaybolmasın diye JWT'deki bilgilerle yeniden doldur.
		protected void Application_PostAcquireRequestState(object sender, EventArgs e) {
			var ctx = HttpContext.Current;
			if (ctx == null || ctx.Session == null) return;

			var kimlik = ctx.User as System.Security.Claims.ClaimsPrincipal;
			if (kimlik == null || !kimlik.Identity.IsAuthenticated) return;

			if (ctx.Session["KullaniciAdi"] == null) {
				var rol = kimlik.FindFirst(System.Security.Claims.ClaimTypes.Role);
				ctx.Session["KullaniciAdi"] = kimlik.Identity.Name;
				ctx.Session["Rol"] = rol != null ? rol.Value : null;
			}
		}
	}
}
