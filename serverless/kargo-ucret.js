// Kargo Ücret Hesaplama — serverless fonksiyon (Cloudflare Workers)
//
// Sunucu yönetimi yoktur: Cloudflare, istek geldiğinde bu fonksiyonu çalıştırır.
// Veri tutmaz, veritabanına bağlanmaz; yalnız hesaplar (durumsuz).
// KargoWeb API Gateway çağırır:  GET /api/v1/ucret-hesapla  ->  bu fonksiyon
//
// İstek : GET ?agirlikKg=2.5&kargoTuru=HIZLI&oncelikli=true&sigortaTutari=1000
// Formül: KargoService ile aynıdır.
//   birim ücret  STANDART 10 TL, HIZLI 15 TL, GECE 20 TL
//   kargo ücreti = max(birim, ağırlık x birim); öncelikli teslimatta x1,5
//   sigorta primi = sigorta tutarı x %0,5
// İzleme: X-Correlation-ID başlığı gelirse aynen geri döner (gateway loglarıyla eşleşir).

const BIRIM_UCRET = { STANDART: 10, HIZLI: 15, GECE: 20 };
const TESLIM_SURESI = { STANDART: "3 gün", HIZLI: "1 gün", GECE: "aynı gün" };

function yuvarla(sayi) {
  return Math.round(sayi * 100) / 100;
}

function sayiOku(deger) {
  return Number(String(deger == null ? "" : deger).trim().replace(",", "."));
}

function yanit(govde, durumKodu, korelasyonId) {
  return new Response(JSON.stringify(govde, null, 2), {
    status: durumKodu,
    headers: {
      "Content-Type": "application/json; charset=utf-8",
      "X-Correlation-ID": korelasyonId
    }
  });
}

function hata(durumKodu, kod, mesaj, detaylar, korelasyonId) {
  return yanit({
    hata: { kod: kod, mesaj: mesaj, detaylar: detaylar },
    korelasyonId: korelasyonId,
    zaman: new Date().toISOString()
  }, durumKodu, korelasyonId);
}

export default {
  async fetch(request) {
    const gelen = request.headers.get("X-Correlation-ID") || "";
    const korelasyonId = /^[A-Za-z0-9._-]{1,64}$/.test(gelen)
      ? gelen
      : "CF-" + crypto.randomUUID().slice(0, 8).toUpperCase();

    if (request.method !== "GET")
      return hata(405, "YONTEM_YOK", "Yalnız GET desteklenir.", null, korelasyonId);

    const adres = new URL(request.url);
    const agirlikKg = sayiOku(adres.searchParams.get("agirlikKg"));
    const kargoTuru = (adres.searchParams.get("kargoTuru") || "STANDART").trim().toUpperCase();
    const oncelikli = (adres.searchParams.get("oncelikli") || "false").trim().toLowerCase() === "true";
    const sigortaTutari = sayiOku(adres.searchParams.get("sigortaTutari") || "0");

    const detaylar = [];
    if (!(agirlikKg >= 0.01 && agirlikKg <= 1000))
      detaylar.push({ alan: "agirlikKg", mesaj: "Ağırlık 0,01 ile 1000 kg arasında olmalıdır." });
    if (!Object.prototype.hasOwnProperty.call(BIRIM_UCRET, kargoTuru))
      detaylar.push({ alan: "kargoTuru", mesaj: "Kargo türü STANDART, HIZLI ya da GECE olmalıdır." });
    if (!(sigortaTutari >= 0))
      detaylar.push({ alan: "sigortaTutari", mesaj: "Sigorta tutarı 0 ya da pozitif olmalıdır." });
    if (detaylar.length > 0)
      return hata(400, "DOGRULAMA_HATASI", "İstekte hatalı alanlar var.", detaylar, korelasyonId);

    const birim = BIRIM_UCRET[kargoTuru];
    const kargoUcreti = yuvarla(Math.max(birim, agirlikKg * birim) * (oncelikli ? 1.5 : 1));
    const sigortaPrimi = sigortaTutari > 0 ? yuvarla(sigortaTutari * 0.005) : 0;

    return yanit({
      kargoTuru: kargoTuru,
      agirlikKg: agirlikKg,
      oncelikli: oncelikli,
      kargoUcreti: kargoUcreti,
      sigortaPrimi: sigortaPrimi,
      toplamUcret: yuvarla(kargoUcreti + sigortaPrimi),
      tahminiTeslim: oncelikli ? "4 saat" : TESLIM_SURESI[kargoTuru],
      hesaplayan: "Cloudflare Workers (serverless)",
      korelasyonId: korelasyonId,
      zaman: new Date().toISOString()
    }, 200, korelasyonId);
  }
};
