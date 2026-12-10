// KargoTakip.Tests/JwtTestleri.cs
// JWT üretme/doğrulama ve "Authorization: Bearer" başlığından token okuma.

using System.Collections.Specialized;
using System.Web;
using KargoWeb.Helpers;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace KargoTakip.Tests {

	[TestClass]
	public class JwtTestleri {

		[TestMethod]
		public void UretilenToken_Dogrulanir_KullaniciVeRolDogruGelir() {
			string token = JwtHelper.Generate("fatih", "ADMIN");

			var kullanici = JwtHelper.Validate(token);

			Assert.IsNotNull(kullanici, "Geçerli token reddedildi.");
			Assert.AreEqual("fatih", kullanici.Identity.Name);
			Assert.IsTrue(kullanici.IsInRole("ADMIN"));
			Assert.IsFalse(kullanici.IsInRole("KURYE"));
		}

		[TestMethod]
		public void RoluYukseltilmisSahteToken_Reddedilir() {
			// Kurye token'ının imzasıyla, ADMIN rolü taşıyan başka bir token'ın içeriği birleştirilir
			string[] kurye = JwtHelper.Generate("kurye1", "KURYE").Split('.');
			string[] admin = JwtHelper.Generate("kurye1", "ADMIN").Split('.');
			string sahte = kurye[0] + "." + admin[1] + "." + kurye[2];

			Assert.IsNull(JwtHelper.Validate(sahte), "İmzası tutmayan token kabul edildi.");
		}

		[TestMethod]
		public void BozukVeyaBosToken_Reddedilir() {
			Assert.IsNull(JwtHelper.Validate("bu.bir-token.degil"));
			Assert.IsNull(JwtHelper.Validate(""));
			Assert.IsNull(JwtHelper.Validate(null));
		}

		[TestMethod]
		public void BearerBasligi_TokenOkunur() {
			Assert.AreEqual("abc.def.ghi", JwtHelper.ExtractFromHeader(new SahteIstek("Bearer abc.def.ghi")));
		}

		[TestMethod]
		public void BearerOlmayanBaslik_Yoksayilir() {
			Assert.IsNull(JwtHelper.ExtractFromHeader(new SahteIstek("Basic a3VyeWUxOjEyMzQ=")));
		}

		[TestMethod]
		public void BaslikYoksa_TokenYok() {
			Assert.IsNull(JwtHelper.ExtractFromHeader(new SahteIstek(null)));
		}

		/// <summary>Yalnız başlıkları olan sahte HTTP isteği.</summary>
		private class SahteIstek : HttpRequestBase {
			private readonly NameValueCollection _basliklar = new NameValueCollection();

			public SahteIstek(string authorization) {
				if (authorization != null) _basliklar["Authorization"] = authorization;
			}

			public override NameValueCollection Headers {
				get { return _basliklar; }
			}
		}
	}
}
