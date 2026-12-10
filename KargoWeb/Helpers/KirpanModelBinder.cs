// KargoWeb/Helpers/KirpanModelBinder.cs
//
// Testte bulunan hata: formdan gelen isimler sonda boşlukla kaydediliyordu ("kamil ").
// Bu bağlayıcı, ekranlardan ve REST API'den gelen bütün metinlerin başındaki ve sonundaki
// boşlukları kırpar. Şifre alanlarına dokunmaz (boşluk şifrenin parçası olabilir).
// Global.asax'ta varsayılan bağlayıcı olarak kaydedilir.

using System;
using System.ComponentModel;
using System.Web.Mvc;

namespace KargoWeb.Helpers {

	public class KirpanModelBinder : DefaultModelBinder {

		// Doğrudan metin parametreleri (ör. DurumGuncelle(string aciklama))
		public override object BindModel(ControllerContext controllerContext, ModelBindingContext bindingContext) {
			object sonuc = base.BindModel(controllerContext, bindingContext);
			var metin = sonuc as string;
			return metin != null && !SifreAlaniMi(bindingContext.ModelName) ? metin.Trim() : sonuc;
		}

		// Modellerin metin özellikleri (ör. KargoOlusturViewModel.GondericiAdi)
		protected override void SetProperty(ControllerContext controllerContext, ModelBindingContext bindingContext,
		                                    PropertyDescriptor propertyDescriptor, object value) {
			var metin = value as string;
			if (metin != null && !SifreAlaniMi(propertyDescriptor.Name))
				value = metin.Trim();
			base.SetProperty(controllerContext, bindingContext, propertyDescriptor, value);
		}

		private static bool SifreAlaniMi(string ad) {
			return ad != null
				&& (ad.IndexOf("sifre", StringComparison.OrdinalIgnoreCase) >= 0
				    || ad.IndexOf("password", StringComparison.OrdinalIgnoreCase) >= 0);
		}
	}
}
