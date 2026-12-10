// KargoWeb/Helpers/JwtHelper.cs
// Gerekli NuGet: System.IdentityModel.Tokens.Jwt (5.7.0)
//                Microsoft.IdentityModel.Tokens  (5.7.0)

using System;
using System.Collections.Generic;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Microsoft.IdentityModel.Tokens;

namespace KargoWeb.Helpers {
	public static class JwtHelper {
		// Web.config'de AppSettings["JwtSecret"] olarak sakla (en az 32 karakter)
		private static readonly string Secret =
			System.Configuration.ConfigurationManager.AppSettings["JwtSecret"]
			?? "BURAYA_EN_AZ_32_KARAKTERLIK_GIZLI_BIR_ANAHTAR_YAZIN";

		private static readonly string Issuer = "KargoTakipAPI";
		private static readonly string Audience = "KargoTakipClient";
		private static readonly int ExpireMin = 480; // 8 saat

		/// <summary>Kullanici icin JWT uretir.</summary>
		public static string Generate(string kullaniciAdi, string rol) {
			var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(Secret));
			var creds = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);

			var claims = new List<Claim>
			{
				new Claim(JwtRegisteredClaimNames.Sub, kullaniciAdi),
				new Claim(ClaimTypes.Name,             kullaniciAdi),
				new Claim(ClaimTypes.Role,             rol),
				new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString()),
				new Claim(JwtRegisteredClaimNames.Iat,
					((long)(DateTime.UtcNow - new DateTime(1970,1,1,0,0,0,DateTimeKind.Utc)).TotalSeconds).ToString(),
					ClaimValueTypes.Integer64)
			};

			var token = new JwtSecurityToken(
				issuer: Issuer,
				audience: Audience,
				claims: claims,
				notBefore: DateTime.UtcNow,
				expires: DateTime.UtcNow.AddMinutes(ExpireMin),
				signingCredentials: creds
			);

			return new JwtSecurityTokenHandler().WriteToken(token);
		}

		/// <summary>Token'i dogrular; gecerliyse ClaimsPrincipal doner, degilse null.</summary>
		public static ClaimsPrincipal Validate(string token) {
			try {
				var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(Secret));
				var validationParams = new TokenValidationParameters {
					ValidateIssuer = true,
					ValidIssuer = Issuer,
					ValidateAudience = true,
					ValidAudience = Audience,
					ValidateIssuerSigningKey = true,
					IssuerSigningKey = key,
					ValidateLifetime = true,
					ClockSkew = TimeSpan.Zero
				};

				var handler = new JwtSecurityTokenHandler();
				SecurityToken validatedToken;
				var principal = handler.ValidateToken(token, validationParams, out validatedToken);
				return principal;
			} catch {
				return null;
			}
		}

		/// <summary>Authorization header'dan Bearer token'i ceker.</summary>
		public static string ExtractFromHeader(System.Web.HttpRequestBase request) {
			var auth = request.Headers["Authorization"];
			if (!string.IsNullOrEmpty(auth) && auth.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
				return auth.Substring(7).Trim();
			return null;
		}
	}
}