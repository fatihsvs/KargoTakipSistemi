using System;
using System.Collections.Generic;
using System.Runtime.Serialization;
using System.ServiceModel;

namespace PaketService
{
    // =============================================================
    // PAKET TAKİP SERVİSİ - SOAP WCF Servis Sözleşmesi
    // Paket konum olaylarını ve durum geçişlerini yönetir
    // .NET 4.5 / Visual Studio 2015 uyumlu
    // =============================================================

    [ServiceContract(Namespace = "http://paketservis.com/v1")]
    public interface IPaketServis
    {
        [OperationContract]
        bool KonumOlayiEkle(KonumOlayi olay);

        [OperationContract]
        PaketKonumSonuc SonKonumuGetir(string takipNo);

        [OperationContract]
        List<PaketKonumSonuc> TumKonumlariGetir(string takipNo);

        [OperationContract]
        bool BarkodTarat(string barkod, string depoKodu, string operatorAdi);

        [OperationContract]
        List<PaketIstatistik> GunlukIstatistik(DateTime tarih);
    }

    // -----------------------------------------------------------
    // DATA CONTRACT'LAR
    // -----------------------------------------------------------

    [DataContract(Namespace = "http://paketservis.com/v1")]
    public class KonumOlayi
    {
        [DataMember] public string   TakipNo       { get; set; }
        [DataMember] public string   OlayTipi      { get; set; }   // TARA, TRANSFER, DAGITIM, TESLIM
        [DataMember] public string   Konum         { get; set; }
        [DataMember] public string   DepoKodu      { get; set; }
        [DataMember] public string   OperatorAdi   { get; set; }
        [DataMember] public string   Aciklama      { get; set; }
        [DataMember] public DateTime OlayZamani    { get; set; }
        [DataMember] public double   Enlem         { get; set; }
        [DataMember] public double   Boylam        { get; set; }
    }

    [DataContract(Namespace = "http://paketservis.com/v1")]
    public class PaketKonumSonuc
    {
        [DataMember] public string   TakipNo     { get; set; }
        [DataMember] public string   OlayTipi    { get; set; }
        [DataMember] public string   Konum       { get; set; }
        [DataMember] public string   DepoKodu    { get; set; }
        [DataMember] public string   Aciklama    { get; set; }
        [DataMember] public DateTime OlayZamani  { get; set; }
        [DataMember] public double   Enlem       { get; set; }
        [DataMember] public double   Boylam      { get; set; }
    }

    [DataContract(Namespace = "http://paketservis.com/v1")]
    public class PaketIstatistik
    {
        [DataMember] public string Durum      { get; set; }
        [DataMember] public int    Adet       { get; set; }
        [DataMember] public string DepoKodu   { get; set; }
    }

    // -----------------------------------------------------------
    // OLAY TİPİ SABİTLERİ
    // -----------------------------------------------------------
    public static class OlayTipi
    {
        public const string Tara         = "TARA";
        public const string Transfer     = "TRANSFER";
        public const string Dagitim      = "DAGITIM";
        public const string TeslimDeneme = "TESLIM_DENEME";
        public const string Teslim       = "TESLIM";
        public const string Iade         = "IADE";
    }
}
