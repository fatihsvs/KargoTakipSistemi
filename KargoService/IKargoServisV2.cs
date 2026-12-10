// KargoService/IKargoServisV2.cs
// v2 servis sözleşmesi — v1'e ek olarak SigortaTutari ve OncelikliTeslimat destekler
// .NET 4.5 / Visual Studio 2015 uyumlu

using System;
using System.Collections.Generic;
using System.Runtime.Serialization;
using System.ServiceModel;

namespace KargoService
{
    // =============================================================
    // KARGO SERVİSİ v2 - SOAP WCF Servis Sözleşmesi
    // v1 ile geriye dönük uyumlu; yeni alanlar eklendi
    // =============================================================

    [ServiceContract(Namespace = "http://kargoservice.com/v2")]
    public interface IKargoServisV2
    {
        // v1 ile aynı metodlar — geriye dönük uyumluluk
        [OperationContract]
        KargoDurumSonuc KargoDurumSorgula(string takipNo);

        [OperationContract]
        List<KargoDurumSonuc> KargoListele(string gondericiFirma);

        [OperationContract]
        bool KargoDurumGuncelle(string takipNo, string yeniDurum, string aciklama);

        [OperationContract]
        bool KargoIptal(string takipNo, string iptalNedeni);

        [OperationContract]
        List<KargoDurumGecmis> DurumGecmisiGetir(string takipNo);

        [OperationContract]
        KullaniciDogrulamaSonuc KullaniciDogrula(string kullaniciAdi, string sifre);

        // v2'ye özel — genişletilmiş KargoOlustur
        [OperationContract]
        KargoOlusturSonucV2 KargoOlusturV2(KargoOlusturIstekV2 istek);
    }

    // =============================================================
    // v2 DATA CONTRACT'LAR
    // =============================================================

    [DataContract(Namespace = "http://kargoservice.com/v2")]
    public class KargoOlusturIstekV2
    {
        // v1 alanları (aynı)
        [DataMember] public string  GondericiAdi      { get; set; }
        [DataMember] public string  GondericiAdres    { get; set; }
        [DataMember] public string  GondericiTelefon  { get; set; }
        [DataMember] public string  AliciAdi          { get; set; }
        [DataMember] public string  AliciAdres        { get; set; }
        [DataMember] public string  AliciTelefon      { get; set; }
        [DataMember] public decimal AgirlikKg         { get; set; }
        [DataMember] public string  IcerikAciklama    { get; set; }
        [DataMember] public decimal BeyanDegeri       { get; set; }
        [DataMember] public string  KargoTuru         { get; set; } // STANDART, HIZLI, GECE

        // v2'ye eklenen yeni alanlar
        [DataMember] public decimal SigortaTutari     { get; set; } // 0 = sigorta yok
        [DataMember] public bool    OncelikliTeslimat { get; set; } // true = öncelikli kuryeye atanır
        [DataMember] public string  OzelTalimat       { get; set; } // kapıya bırak, komşuya ver vb.
    }

    [DataContract(Namespace = "http://kargoservice.com/v2")]
    public class KargoOlusturSonucV2
    {
        // v1 alanları (aynı)
        [DataMember] public bool     Basarili            { get; set; }
        [DataMember] public string   TakipNo             { get; set; }
        [DataMember] public string   Mesaj               { get; set; }
        [DataMember] public DateTime TahminiTeslimTarihi { get; set; }
        [DataMember] public decimal  KargoUcreti         { get; set; }

        // v2'ye eklenen yeni alanlar
        [DataMember] public decimal  SigortaPrimi        { get; set; } // hesaplanan sigorta primi
        [DataMember] public decimal  ToplamUcret         { get; set; } // KargoUcreti + SigortaPrimi
        [DataMember] public string   OncelikSeviyesi     { get; set; } // NORMAL, ONCELIKLI
    }
}
