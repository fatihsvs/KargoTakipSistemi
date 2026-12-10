// KargoWeb/Filters/JwtAuthAttribute.cs
// ASP.NET MVC action filter — controller/action'lara [JwtAuth] veya [JwtAuth(Roles="ADMIN")] ile eklenir

using System;
using System.Security.Claims;
using System.Web;
using System.Web.Mvc;
using KargoWeb.Helpers;

namespace KargoWeb.Filters {
	[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = false)]
	public class JwtAuthAttribute: ActionFilterAttribute {
		/// <summary>Virgülle ayrılmış rol listesi. Bos birakilirsa sadece gecerli token yeterli.</summary>
		public string Roles { get; set; }

		public override void OnActionExecuting(ActionExecutingContext filterContext) {
			var request = filterContext.HttpContext.Request;

			// 1. Token'i al: Authorization header VEYA cookie (browser akisi icin)
			string token = JwtHelper.ExtractFromHeader(request);
			if (string.IsNullOrEmpty(token))
				token = request.Cookies["jwt_token"]?.Value;

			// 2. Token yoksa → Login'e yonlendir
			if (string.IsNullOrEmpty(token)) {
				Redirect401(filterContext, request);
				return;
			}

			// 3. Token'i dogrula
			var principal = JwtHelper.Validate(token);
			if (principal == null) {
				Redirect401(filterContext, request);
				return;
			}

			// 4. Rol kontrolu
			if (!string.IsNullOrEmpty(Roles)) {
				bool hasRole = false;
				foreach (var role in Roles.Split(',')) {
					if (principal.IsInRole(role.Trim())) {
						hasRole = true;
						break;
					}
				}
				if (!hasRole) {
					filterContext.HttpContext.User = principal;
					Yetkisiz403(filterContext, request, Roles);
					return;
				}
			}

			// 5. Principal'i HttpContext'e yaz (controller'dan User olarak erisebilir)
			HttpContext.Current.User = principal;
			filterContext.HttpContext.User = principal;

			base.OnActionExecuting(filterContext);
		}

		// Rol yetmiyorsa: API istegine 403 kodu, tarayiciya 403 kodlu "yetkiniz yok" sayfasi
		private static void Yetkisiz403(ActionExecutingContext ctx, HttpRequestBase req, string gerekenRol) {
			if (req.IsAjaxRequest() ||
				(req.Headers["Accept"] ?? "").Contains("application/json")) {
				ctx.Result = new HttpStatusCodeResult(403, "Bu islem icin yetkiniz yok.");
				return;
			}

			ctx.HttpContext.Response.StatusCode = 403;
			ctx.HttpContext.Response.TrySkipIisCustomErrors = true;   // IIS kendi hata sayfasini basmasin
			var sonuc = new ViewResult { ViewName = "~/Views/Shared/Yetkisiz.cshtml" };
			sonuc.ViewData["GerekenRol"] = gerekenRol;
			sonuc.ViewData["IstenenAdres"] = req.RawUrl;
			ctx.Result = sonuc;
		}

		private static void Redirect401(ActionExecutingContext ctx, HttpRequestBase req) {
			// AJAX / API istegi ise 401, normal browser ise Login'e
			if (req.IsAjaxRequest() ||
				(req.Headers["Accept"] ?? "").Contains("application/json")) {
				ctx.Result = new HttpStatusCodeResult(401, "Yetkilendirme gerekli");
			} else {
				ctx.Result = new RedirectResult("/Kargo/Login?returnUrl=" +
					Uri.EscapeDataString(req.RawUrl));
			}
		}
	}
}