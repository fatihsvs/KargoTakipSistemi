using System;
using System.Collections.Generic;
using System.Runtime.Serialization;
using System.ServiceModel;

namespace IadeService {
	[ServiceContract(Namespace = "http://iadeservice.com/v1")]
	public interface IIadeServis {
		[OperationContract]
		IadeBaslatSonuc IadeBaslat(IadeBaslatIstek istek);

		[OperationContract]
		IadeDurumSonuc IadeDurumSorgula(string iadeNo);

		[OperationContract]
		bool IadeDurumGuncelle(string iadeNo, string yeniDurum, string aciklama);

		[OperationContract]
		List<IadeDurumSonuc> TumIadeleriListele();

		[OperationContract]
		bool TeslimDenemesiKaydet(TeslimDenemesiIstek istek);

		[OperationContract]
		List<TeslimDenemesi> TeslimDenemeleriniGetir(string takipNo);

		// Saga telafi metodu — iade başlatıldıysa geri al
		[OperationContract]
		bool IadeGeriAl(string takipNo, string neden);
	}

	[DataContract(Namespace = "http://iadeservice.com/v1")]
	public class IadeBaslatIstek {
		[DataMember]
		public string TakipNo { get; set; }
		[DataMember]
		public string IadeNedeni { get; set; }
		[DataMember]
		public string DenemeSayisi { get; set; }
		[DataMember]
		public string KuriyeNotu { get; set; }
	}

	[DataContract(Namespace = "http://iadeservice.com/v1")]
	public class IadeBaslatSonuc {
		[DataMember]
		public bool Basarili { get; set; }
		[DataMember]
		public string IadeNo { get; set; }
		[DataMember]
		public string Mesaj { get; set; }
		[DataMember]
		public DateTime TahminiGondericiIade { get; set; }
	}

	[DataContract(Namespace = "http://iadeservice.com/v1")]
	public class IadeDurumSonuc {
		[DataMember]
		public string IadeNo { get; set; }
		[DataMember]
		public string TakipNo { get; set; }
		[DataMember]
		public string IadeNedeni { get; set; }
		[DataMember]
		public string GuncelDurum { get; set; }
		[DataMember]
		public DateTime OlusturmaTarihi { get; set; }
		[DataMember]
		public DateTime? IadeTarihi { get; set; }
		[DataMember]
		public bool Tamamlandi { get; set; }
	}

	[DataContract(Namespace = "http://iadeservice.com/v1")]
	public class TeslimDenemesiIstek {
		[DataMember]
		public string TakipNo { get; set; }
		[DataMember]
		public string KuriyeAdi { get; set; }
		[DataMember]
		public string Sonuc { get; set; }
		[DataMember]
		public string Neden { get; set; }
		[DataMember]
		public string Konum { get; set; }
	}

	[DataContract(Namespace = "http://iadeservice.com/v1")]
	public class TeslimDenemesi {
		[DataMember]
		public string TakipNo { get; set; }
		[DataMember]
		public string KuriyeAdi { get; set; }
		[DataMember]
		public string Sonuc { get; set; }
		[DataMember]
		public string Neden { get; set; }
		[DataMember]
		public DateTime Tarih { get; set; }
		[DataMember]
		public int DenemeSay { get; set; }
	}

	public static class IadeDurum {
		public const string IadeBaslatildi = "IADE_BASLATILDI";
		public const string GondericiyeDonus = "GONDERICIYE_DONUS";
		public const string DepolamaAlindi = "IADE_DEPOLAMA";
		public const string GondericiyeUlasti = "GONDERICIYE_ULASTI";
		public const string IadeTamamlandi = "IADE_TAMAMLANDI";
	}
}