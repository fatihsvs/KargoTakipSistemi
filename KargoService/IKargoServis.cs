using System;
using System.Collections.Generic;
using System.Runtime.Serialization;
using System.ServiceModel;

namespace KargoService
{
    // =============================================================
    // KARGO SERVİSİ - SOAP WCF Servis Sözleşmesi
    // .NET 4.5 / Visual Studio 2015 uyumlu
    // =============================================================

    [ServiceContract(Namespace = "http://kargoservice.com/v1")]
    public interface IKargoServis
    {
        [OperationContract]
        KargoOlusturSonuc KargoOlustur(KargoOlusturIstek istek);

        [OperationContract]
        KargoDurumSonuc KargoDurumSorgula(string takipNo);

        [OperationContract]
        List<KargoDurumSonuc> KargoListele(string gondericiFirma);

        [OperationContract]
        bool KargoDurumGuncelle(string takipNo, string yeniDurum, string aciklama);

        [OperationContract]
        bool KargoIptal(string takipNo, string iptalNedeni);

		[OperationContract]
		KullaniciDogrulamaSonuc KullaniciDogrula(string kullaniciAdi, string sifre);

		[OperationContract]
        List<KargoDurumGecmis> DurumGecmisiGetir(string takipNo);
    }

    // =============================================================
    // DATA CONTRACT'LAR
    // =============================================================

    [DataContract(Namespace = "http://kargoservice.com/v1")]
    public class KargoOlusturIstek
    {
        [DataMember] public string GondericiAdi { get; set; }
        [DataMember] public string GondericiAdres { get; set; }
        [DataMember] public string GondericiTelefon { get; set; }
        [DataMember] public string AliciAdi { get; set; }
        [DataMember] public string AliciAdres { get; set; }
        [DataMember] public string AliciTelefon { get; set; }
        [DataMember] public decimal AgirlikKg { get; set; }
        [DataMember] public string IcerikAciklama { get; set; }
        [DataMember] public decimal BeyanDegeri { get; set; }
        [DataMember] public string KargoTuru { get; set; } // STANDART, HIZLI, GECE
    }

    [DataContract(Namespace = "http://kargoservice.com/v1")]
    public class KargoOlusturSonuc
    {
        [DataMember] public bool Basarili { get; set; }
        [DataMember] public string TakipNo { get; set; }
        [DataMember] public string Mesaj { get; set; }
        [DataMember] public DateTime TahminiTeslimTarihi { get; set; }
        [DataMember] public decimal KargoUcreti { get; set; }
    }

    [DataContract(Namespace = "http://kargoservice.com/v1")]
    public class KargoDurumSonuc
    {
        [DataMember] public string TakipNo { get; set; }
        [DataMember] public string GondericiAdi { get; set; }
        [DataMember] public string AliciAdi { get; set; }
        [DataMember] public string AliciAdres { get; set; }
        [DataMember] public string GuncelDurum { get; set; }
        [DataMember] public DateTime OlusturmaTarihi { get; set; }
        [DataMember] public DateTime? TeslimTarihi { get; set; }
        [DataMember] public string KonumBilgisi { get; set; }
        [DataMember] public bool TeslimEdildi { get; set; }
        [DataMember] public bool IptalEdildi { get; set; }
    }

    [DataContract(Namespace = "http://kargoservice.com/v1")]
    public class KargoDurumGecmis
    {
        [DataMember] public string Durum { get; set; }
        [DataMember] public string Aciklama { get; set; }
        [DataMember] public string Konum { get; set; }
        [DataMember] public DateTime Tarih { get; set; }
    }
	[DataContract(Namespace = "http://kargoservice.com/v1")]
	public class KullaniciDogrulamaSonuc {
		[DataMember]
		public bool Basarili { get; set; }
		[DataMember]
		public string KullaniciAdi { get; set; }
		[DataMember]
		public string Rol { get; set; }
		[DataMember]
		public string Mesaj { get; set; }
	}
	// =============================================================
	// DURUM SABİTLERİ
	// =============================================================
	public static class KargoDurum
    {
        public const string Olusturuldu       = "OLUSTURULDU";
        public const string KargoAlindi       = "KARGO_ALINDI";
        public const string DepolamaAlindi    = "DEPOLAMA_ALINDI";
        public const string SevkiyattaAktarim = "SEVKIYATTA_AKTARIM";
        public const string DagitimMerkezinde = "DAGITIM_MERKEZINDE";
        public const string DagitimcidaVar    = "DAGITIMCIDA";
        public const string TeslimEdildi      = "TESLIM_EDILDI";
        public const string TeslimEdilmedi    = "TESLIM_EDILMEDI";
        public const string IadeBaslatildi    = "IADE_BASLATILDI";
        public const string IadeEdildi        = "IADE_EDILDI";
        public const string Iptal             = "IPTAL";
    }
}
