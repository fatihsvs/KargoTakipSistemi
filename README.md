# Kargo ve Paket Takip Sistemi

BSM514 Servise Dayalı Yazılım Tasarımı ve Uygulamaları — dönem projesi.

Kargonun oluşturulmasından teslimine kadar bütün süreci izleyen, servis odaklı bir sistem.
Üç WCF SOAP servisi, bunların önünde bir API Gateway (ASP.NET MVC 5 + REST API), mesaj kuyruğu
(RabbitMQ) üzerinden çalışan bir iade sagası ve bulutta çalışan bir serverless fonksiyondan oluşur.

## Mimari

```
                 Tarayıcı (MVC ekranları)        Postman / istemci (REST + JWT)
                              \                      /
                               v                    v
                    ┌──────────────────────────────────────────┐
                    │  KargoWeb — API Gateway  (:45390)          │
                    │  JWT · rol yetkisi · korelasyon ID · log   │
                    │  REST API /api/v1, /api/v2 · iade sagası    │
                    └──┬──────────┬──────────┬───────────┬──────┘
             SOAP      │          │          │           │  HTTPS
          ┌────────────┘          │          │           └───────────────┐
          v                       v          v                           v
  KargoService (:45595)   PaketService   IadeService             Cloudflare Workers
  KargoServis.svc (V1)      (:45039)       (:45264)              kargo-ucret (serverless)
  KargoServisV2.svc (V2)                                         ücret hesaplama
          │                       │          │
          └───────────┬───────────┴──────────┘          RabbitMQ (CloudAMQP)
                      v                                 kuyruk: iade-saga
              SQL Server — YL_KARGO_TAKIP               (saga mesajları)
     (her servis kendi tablolarını kullanır)
```

| Parça | Görevi | Tabloları |
|---|---|---|
| **KargoService** (WCF) | Kargo kaydı, durum geçmişi, ücret, kullanıcı doğrulama. V1 ve V2 sözleşmeleri | Kargolar, KargoDurumGecmisi, TeslimDenemeleri, Kullanicilar |
| **PaketService** (WCF) | Depo ve konum olayları | PaketKonumOlaylari |
| **IadeService** (WCF) | İade kaydı, iade geri alma (saga telafisi) | Iadeler, IadeLog |
| **KargoWeb** (MVC 5) | API Gateway: ekranlar, REST API, JWT, saga orkestratörü, merkezi log | SagaKuyrugu |
| **kargo-ucret** (Cloudflare Workers) | Serverless ücret hesaplama (veri tutmaz) | — |
| **RabbitMQ** (CloudAMQP) | İade sagası mesaj kuyruğu (`iade-saga`) | — |

Kullanıcı arayüzü servislere doğrudan değil, yalnız API Gateway üzerinden erişir.

## Teknolojiler

C# · .NET Framework 4.5.2 · Visual Studio 2015 · WCF (basicHttpBinding / SOAP) · ASP.NET MVC 5 ·
SQL Server · JWT (System.IdentityModel.Tokens.Jwt) · Newtonsoft.Json · RabbitMQ.Client 5.2 ·
Cloudflare Workers (JavaScript) · MSTest · Postman · OpenAPI 3 · GitHub Actions · Docker Compose (Windows konteynerleri)

## Kurulum

### Gereksinimler
- Visual Studio 2015 (Web geliştirme bileşenleriyle), .NET Framework 4.5.2
- SQL Server ve SQL Server Management Studio
- Ücretsiz bir CloudAMQP hesabı (RabbitMQ) ve ücretsiz bir Cloudflare hesabı (serverless fonksiyon).
  İkisi de tanımlanmazsa sistem yine çalışır: saga veritabanı kuyruğunu kullanır, ücret hesaplama 503 döner.

### 1. Veritabanı
SSMS'te `database/` klasöründeki SQL betiklerini sırayla çalıştırın (veritabanı: `YL_KARGO_TAKIP`).
İlk admin kullanıcısını `Kullanicilar` tablosuna ekleyin; diğer kullanıcılar uygulamadaki **Kullanıcılar** ekranından eklenir.

### 2. Ayarlar (Web.config)
Depodaki Web.config dosyalarında gizli bilgiler yer tutucuyla değiştirilmiştir. Çalıştırmadan önce doldurun:

| Dosya | Ayar | Açıklama |
|---|---|---|
| KargoService, PaketService, IadeService, KargoWeb → Web.config | `connectionStrings/KargoDb` | SQL Server bağlantı dizesi |
| KargoWeb → Web.config | `appSettings/JwtSecret` | JWT imza anahtarı (en az 32 karakter) |
| KargoWeb → Web.config | `appSettings/UcretFonksiyonuAdresi` | Serverless fonksiyonun adresi (`https://kargo-ucret.<alt-alan>.workers.dev/`) |
| KargoWeb → Web.config | `appSettings/RabbitMqAdresi` | CloudAMQP AMQP URL'si (`amqps://kullanici:sifre@sunucu/vhost`) |

### 3. Serverless fonksiyon
Cloudflare panelinde **Workers & Pages → Create → Hello World** ile `kargo-ucret` adında bir Worker oluşturun,
**Edit code**'da içeriği `serverless/kargo-ucret.js` ile değiştirip **Deploy** edin.
Deneme: `https://kargo-ucret.<alt-alan>.workers.dev/?agirlikKg=2,5&kargoTuru=HIZLI&oncelikli=true&sigortaTutari=1000`
→ `toplamUcret: 61.25`

### 4. Çalıştırma
1. `KargoTakipSistemi.sln`'yi Visual Studio 2015 ile açın. NuGet paketleri ilk derlemede kendiliğinden iner.
2. Çözüme sağ tıklayın → **Properties → Startup Project → Multiple startup projects**:
   KargoService, PaketService, IadeService ve KargoWeb → **Start**.
3. **F5**. Giriş ekranı: `http://localhost:45390/Kargo/Login`

| Proje | Adres |
|---|---|
| KargoWeb (API Gateway) | http://localhost:45390 |
| KargoService | http://localhost:45595/KargoServis.svc · /KargoServisV2.svc |
| PaketService | http://localhost:45039/PaketServis.svc |
| IadeService | http://localhost:45264/IadeServis.svc |

Portlar Windows'un geçici port aralığının (49152–65535) dışında seçilmiştir; o aralıktaki portlar
başka uygulamalarla çakışabildiği için servisler zaman zaman açılmıyordu.

## Roller

| Rol | Yetkiler |
|---|---|
| ADMIN | Her şey + iadeler, kullanıcı yönetimi, merkezi loglar, saga hata simülasyonu |
| KURYE | Kargo oluşturma, listeleme, durum güncelleme |
| MUSTERI | Yalnız kargo takibi |

## REST API

Tam tarif: **`openapi.yaml`** (OpenAPI 3.0.3; https://editor.swagger.io ile açılabilir).

| Yöntem | Adres | Rol | Açıklama |
|---|---|---|---|
| GET | `/api/v1/saglik?detay=true` | — | Gateway ve tüm servislerin sağlık durumu (200 UP / 503 KISMEN) |
| POST | `/api/v1/token` | — | Kullanıcı adı + şifre → JWT (8 saat) |
| GET | `/api/v1/kargolar` | ADMIN, KURYE | Kargo listesi |
| POST | `/api/v1/kargolar` | ADMIN, KURYE | Kargo oluştur (V1) → 201 + Location |
| POST | `/api/v2/kargolar` | ADMIN, KURYE | Kargo oluştur (V2: sigorta, öncelikli teslimat, özel talimat) |
| GET | `/api/v1/kargolar/{takipNo}` | giriş yapmış | Kargo, durum geçmişi, konum olayları, son saga |
| PUT | `/api/v1/kargolar/{takipNo}/durum` | ADMIN, KURYE | Durum güncelle; `TESLIM_EDILMEDI` iade sagasını başlatır → **202 Accepted** |
| GET | `/api/v1/kargolar/{takipNo}/saga` | giriş yapmış | Saga durumu ve adımları |
| GET | `/api/v1/ucret-hesapla` | giriş yapmış | Ücret hesaplama (serverless fonksiyon) |
| GET | `/api/v1/iadeler` | ADMIN | İade listesi |

- **Kimlik doğrulama:** `Authorization: Bearer <token>`. GET uçları web oturumunun çerezini de kabul eder;
  veri değiştiren POST/PUT uçları CSRF'e karşı yalnız Bearer başlığını kabul eder.
- **Hatalar** her zaman aynı gövdeyle döner: `{ "hata": { "kod", "mesaj", "detaylar" }, "korelasyonId", "zaman" }`
  (400, 401, 403, 404, 409, 422, 502, 503).
- **Sürümleme** adreste: `/api/v1`, `/api/v2`. WCF tarafında `KargoServis.svc` (V1) ve `KargoServisV2.svc` (V2) birlikte çalışır.

## İade sagası (asenkron iş akışı)

Teslim edilemeyen paketin iadesi, **orkestrasyon tabanlı saga** ile yürütülür:

1. **KargoService:** kargo durumu `TESLIM_EDILMEDI` yapılır. Saga kaydı `SagaKuyrugu` tablosuna yazılır,
   mesaj **RabbitMQ** `iade-saga` kuyruğuna gönderilir (kalıcı mesaj, publisher confirm). Kullanıcıya hemen 202 döner.
2. **IadeService:** iade kaydı açılır.
3. **PaketService:** paket iade rotasına alınır.
4. **KargoService:** kargo durumu `IADE_BASLATILDI` yapılır → saga **TAMAMLANDI**.

Bir adım başarısız olursa yapılmış adımlar **ters sırada geri alınır** (telafi: iade geri alınır, kargo durumu eski
haline döner) → saga **TELAFI_EDILDI**. Admin, durum güncelleme ekranında IadeService ya da PaketService adımını
bilerek hata verdirerek telafiyi canlı gösterebilir.

**Kuyruk erişilemezse:** RabbitMQ'ya ulaşılamazsa mesaj `SagaKuyrugu` tablosunda bekler ve saga tüketicisi onu
veritabanı yedeğinden alır. Kayıt atomik olarak sahiplenildiği için (`BEKLIYOR → ISLENIYOR`) aynı saga iki yoldan
gelse bile bir kez işlenir. Adımlar Takip ekranında canlı izlenir.

## Serverless fonksiyon

`serverless/kargo-ucret.js` — Cloudflare Workers üzerinde çalışan, durumsuz ücret hesaplama fonksiyonu
(KargoService ile aynı formül). Gateway `GET /api/v1/ucret-hesapla` isteğini fonksiyona iletir ve korelasyon
numarasını `X-Correlation-ID` başlığıyla taşır. Kargo oluşturma ekranındaki **Ücret Hesapla** düğmesi bu yolu kullanır.

## Merkezi log ve korelasyon

- Her isteğe bir korelasyon numarası verilir (istemci `X-Correlation-ID` gönderirse o kullanılır) ve yanıt başlığına eklenir.
  Numara WCF çağrılarına HTTP başlığıyla, saga mesajlarına ve serverless fonksiyona da taşınır.
- Bütün projeler çözüm klasöründeki `Logs/` klasörüne yazar: `gateway_*.log`, `kargo_*.log`, `paket_*.log`, `iade_*.log`.
  Biçim: `[zaman] [SEVİYE] [KorelasyonID:...] [Servis.Metot] mesaj`
- Admin **Loglar** ekranında bir korelasyon numarasıyla arandığında, isteğin bütün projelerdeki izi tek listede görünür.

## Testler

| Test | Nerede | Kapsam |
|---|---|---|
| **Birim testleri** (`KargoTakip.Tests`, MSTest, 31 test) | Visual Studio Test Explorer ve **GitHub Actions** | JWT, Bearer başlığı, ondalık sayı okuma, metin kırpma, korelasyon numarası, API hata kodları, yetki filtresi, RabbitMQ mesaj biçimi |
| **Uçtan uca API testleri** (`KargoTakip_API.postman_collection.json`, 22 istek, 79 kontrol) | Postman → Run collection | Token, V1/V2 kargo, durum güncelleme, saga (202 → TAMAMLANDI), serverless ücret, 400/401/403/404/409 |
| **OpenAPI doğrulama** | GitHub Actions | `openapi.yaml` şemaya uygun mu |

GitHub Actions (`.github/workflows/ci.yml`) her push'ta çözümü derler ve birim testlerini çalıştırır.
Veritabanı kurum ağında olduğu için veritabanı gerektiren uçtan uca testler yerelde Postman ile çalıştırılır.

Postman: koleksiyonu içe aktarın, **Variables** sekmesinde `adminSifre` ve `kuryeSifre` değerlerini girin, **Run**.

## Docker

`docker/docker-compose.yml` ve her projedeki `Dockerfile` ile dört proje Windows konteyneri olarak tek komutla çalışır
(.NET Framework ve WCF yalnız Windows konteynerinde çalışır):

```
docker compose -f docker/docker-compose.yml up --build
```

Gereken: Windows 10/11 veya Windows Server 2022 üzerinde Docker, "Windows containers" modunda. Veritabanı, RabbitMQ ve
serverless fonksiyon konteyner dışındadır (Web.config ayarları). Dört konteyner ortak bir `loglar` alanına yazar.

## Klasör yapısı

```
KargoTakipSistemi/
├── KargoService/        WCF: kargo (V1 + V2)
├── PaketService/        WCF: konum olayları
├── IadeService/         WCF: iade
├── KargoWeb/            API Gateway (MVC 5)
│   ├── Controllers/     KargoController (ekranlar), KargoApiController (REST API)
│   ├── Saga/            IadeSagaOrkestratoru, SagaKuyrugu, RabbitMqKuyrugu
│   ├── Helpers/         JWT, korelasyon/log, model bağlayıcılar
│   └── Views/
├── KargoTakip.Tests/    birim testleri
├── serverless/          kargo-ucret.js (Cloudflare Workers)
├── database/            SQL betikleri
├── docker/              docker-compose.yml
├── .github/workflows/   ci.yml
├── openapi.yaml
└── KargoTakip_API.postman_collection.json
```

## Notlar

- Bütün servisler aynı SQL Server veritabanında, her biri kendi tablolarıyla çalışır.
- Docker dosyaları geliştirme bilgisayarında (kurum bilgisayarı, yönetici yetkisi yok) çalıştırılamamış, yalnız
  doğrulayıcılarla denetlenmiştir.
- Geliştirme sürecinde kod, doküman ve test hazırlığında yapay zekâ asistanı (Claude, Anthropic) kullanılmıştır.
