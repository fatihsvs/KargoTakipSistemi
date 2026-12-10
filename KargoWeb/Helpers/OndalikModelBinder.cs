// KargoWeb/Helpers/OndalikModelBinder.cs
//
// Ondalık sayıları hem virgülle (2,5) hem noktayla (2.5) kabul eder.
// Bilgisayarın bölge ayarı ne olursa olsun aynı sonucu verir.
// Global.asax'ta decimal ve decimal? için kaydedilir.

using System.Globalization;
using System.Web.Mvc;

namespace KargoWeb.Helpers {
	public class OndalikModelBinder: IModelBinder {
		private const NumberStyles Bicim =
			NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite |
			NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint;

		public object BindModel(ControllerContext controllerContext, ModelBindingContext bindingContext) {
			var gelen = bindingContext.ValueProvider.GetValue(bindingContext.ModelName);
			if (gelen == null)
				return null;

			// Hatalı girişte kutuda yazılan değer kaybolmasın
			bindingContext.ModelState.SetModelValue(bindingContext.ModelName, gelen);

			string ham = (gelen.AttemptedValue ?? "").Trim();
			if (ham.Length == 0)
				return null;   // boş: decimal? → null, decimal → [Required] mesajı

			decimal deger;
			if (decimal.TryParse(ham.Replace(',', '.'), Bicim, CultureInfo.InvariantCulture, out deger))
				return deger;

			bindingContext.ModelState.AddModelError(bindingContext.ModelName,
				"Geçerli bir sayı girin (örnek: 2,5).");
			return null;
		}
	}
}