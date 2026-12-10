// KargoWeb/Saga/IadeSagaOrkestratoru.cs
//
// "Teslim edilemeyen paketin iade akışı" için orkestrasyon tabanlı Saga.
// Orkestratör API Gateway (KargoWeb) içinde çalışır, servisler birbirini çağırmaz.
//
//   Adım 1  KargoService : Kargo durumu TESLIM_EDILMEDI        (gateway, senkron)
//           → saga kaydı SagaKuyrugu tablosuna yazılır, mesaj RabbitMQ'ya gönderilir (asenkron sınır)
//   Adım 2  IadeService  : İade kaydı aç                       telafi: IadeGeriAl
//   Adım 3  PaketService : Paketi iade rotasına al (IADE olayı)
//   Bitiş   KargoService : Kargo durumu IADE_BASLATILDI
//
// Adım 2 veya 3 başarısız olursa yapılmış adımlar TERS sırada geri alınır:
//   (adım 2 yapıldıysa) IadeGeriAl  →  kargo durumu eski haline döner (adım 1'in telafisi)
//
// Tüketici iki yoldan beslenir (ikisi de Application_Start'ta başlar):
//   1) RabbitMQ "iade-saga" kuyruğu (ana yol)  : mesaj gelir gelmez işlenir
//   2) Veritabanı yedeği (3 sn'de bir)         : RabbitMQ'ya ulaşılamadıysa ya da mesaj
//                                                 15 sn'den uzun beklediyse kaydı tablodan alır
// Kayıt atomik olarak sahiplenildiği için (BEKLIYOR → ISLENIYOR) aynı saga iki kez işlenmez.

using System;
using System.ServiceModel;
using System.Threading;
using KargoWeb.IadeServiceRef;
using KargoWeb.KargoServiceRef;
using KargoWeb.PaketServiceRef;

namespace KargoWeb.Saga {

	public static class IadeSagaOrkestratoru {
		public const string MesajTipi = "TESLIM_EDILEMEDI";

		// Canlı gösterimde adımların ekranda tek tek görünmesi için kısa bekleme (ms)
		private const int AdimArasiBekleme = 1500;

		// RabbitMQ bağlıyken veritabanı yedeği yalnız bu süreden uzun bekleyen kayıtları alır (sn)
		private const int YedekBeklemeSaniye = 15;

		private static DateTime _sonBaglantiDenemesi = DateTime.MinValue;

		private static Timer _zamanlayici;
		private static int _calisiyor;

		// Tüketicinin son hatası (ekranda gösterilir; sessizce kaybolmasın)
		public static string SonHata { get; private set; }
		public static DateTime? SonCalisma { get; private set; }

		public static void Baslat() {
			try { SagaKuyrugu.YarimKalanlariKapat(); } catch { /* tablo yoksa da uygulama açılsın */ }
			// RabbitMQ bağlantısı uygulamanın açılışını bekletmesin diye zamanlayıcının ilk turunda kurulur
			_zamanlayici = new Timer(Tetikle, null, TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(3));
		}

		// ── 1) ANA YOL: RabbitMQ ─────────────────────────────────
		private static void RabbitMqDinle() {
			if (!RabbitMqKuyrugu.Tanimli || RabbitMqKuyrugu.DinlemeBasladi) return;
			_sonBaglantiDenemesi = DateTime.Now;
			try {
				RabbitMqKuyrugu.DinlemeyeBasla(RabbitMqMesajiGeldi);
				KargoWeb.Helpers.Korelasyon.Log("Saga",
					"RabbitMQ'ya bağlanıldı; '" + RabbitMqKuyrugu.KuyrukAdi + "' kuyruğu dinleniyor.");
			} catch (Exception ex) {
				KargoWeb.Helpers.Korelasyon.Log("Saga",
					"RabbitMQ'ya bağlanılamadı, veritabanı yedeği kullanılacak: " + RabbitMqKuyrugu.AsilNeden(ex), "WARN");
			}
		}

		private static void RabbitMqMesajiGeldi(KuyrukMesaji mesaj) {
			SagaKaydi kayit = SagaKuyrugu.Sahiplen(mesaj.SagaId);
			if (kayit == null) return;   // yedek yoldan alınmış ya da işlenmiş: tekrar işlenmez

			// Üreticinin "RabbitMQ'ya gönderildi" günlük satırı bundan önce yazılsın
			Thread.Sleep(500);
			Calistir(kayit, "RabbitMQ kuyruğundan (" + RabbitMqKuyrugu.KuyrukAdi + ")");
		}

		// ── 2) YEDEK YOL: veritabanı (3 sn'de bir) ───────────────
		private static void Tetikle(object durum) {
			// Bir önceki tur bitmeden yenisi başlamasın
			if (Interlocked.CompareExchange(ref _calisiyor, 1, 0) != 0) return;
			try {
				SonCalisma = DateTime.Now;

				// RabbitMQ'yu dinlemeye başla (ilk turda; bağlanılamadıysa 30 sn'de bir yeniden dene)
				if (RabbitMqKuyrugu.Tanimli && !RabbitMqKuyrugu.DinlemeBasladi
					&& (DateTime.Now - _sonBaglantiDenemesi).TotalSeconds >= 30)
					RabbitMqDinle();

				// RabbitMQ bağlıysa yalnız ondan gelmemiş (15 sn'den uzun bekleyen) kayıtlar alınır
				int bekleme = RabbitMqKuyrugu.Bagli ? YedekBeklemeSaniye : 0;
				string kaynak = RabbitMqKuyrugu.Tanimli ? "veritabanı yedek kuyruğundan" : "veritabanı kuyruğundan";

				SagaKaydi mesaj;
				while ((mesaj = SagaKuyrugu.SiradakiniAl(bekleme)) != null)
					Calistir(mesaj, kaynak);

				SonHata = null;
			} catch (Exception ex) {
				// Kuyruk okunamadıysa bir sonraki turda tekrar denenir; hata ekranda gösterilir
				SonHata = DateTime.Now.ToString("HH:mm:ss") + " - " + ex.Message;
			} finally {
				Interlocked.Exchange(ref _calisiyor, 0);
			}
		}

		// Sagadaki servis çağrıları ve loglar, sagayı başlatan isteğin korelasyon numarasını taşır
		private static void Calistir(SagaKaydi mesaj, string kaynak) {
			KargoWeb.Helpers.Korelasyon.ArkaPlanBaslat(mesaj.KorelasyonId);
			try {
				Isle(mesaj, kaynak);
			} finally {
				KargoWeb.Helpers.Korelasyon.ArkaPlanBitir();
			}
		}

		private static void Isle(SagaKaydi m, string kaynak) {
			bool iadeAcildi = false;
			string iadeNo = null;
			int aktifAdim = 2;

			Kaydet(m.Id, "BILGI", "Saga tüketicisi mesajı " + kaynak + " aldı, işleme başladı");
			try {
				// ── ADIM 2: İade kaydı aç ─────────────────────────
				Bekle();
				if (m.HataSimulasyonu == "IADE")
					throw new InvalidOperationException("Simüle edilmiş hata: IadeService yanıt vermedi.");

				var iadeClient = new IadeServisClient();
				try {
					var sonuc = iadeClient.IadeBaslat(new IadeBaslatIstek {
						TakipNo = m.TakipNo,
						IadeNedeni = "TESLIM_EDILEMEDI",
						KuriyeNotu = m.KuriyeNotu
					});
					if (sonuc == null || !sonuc.Basarili)
						throw new InvalidOperationException(sonuc != null ? sonuc.Mesaj : "IadeService boş yanıt döndü.");
					iadeAcildi = true;
					iadeNo = sonuc.IadeNo;
				} finally {
					Kapat(iadeClient);
				}
				Kaydet(m.Id, "OK", "Adım 2 - IadeService: İade kaydı açıldı (" + iadeNo + ")");

				// ── ADIM 3: Paketi iade rotasına al ───────────────
				aktifAdim = 3;
				Bekle();
				if (m.HataSimulasyonu == "PAKET")
					throw new InvalidOperationException("Simüle edilmiş hata: PaketService iade rotası oluşturamadı.");

				var paketClient = new PaketServisClient();
				try {
					bool eklendi = paketClient.KonumOlayiEkle(new KonumOlayi {
						TakipNo = m.TakipNo,
						OlayTipi = "IADE",
						Konum = "İade Deposu",
						DepoKodu = "IADE-01",
						OperatorAdi = "SagaOrkestratoru",
						Aciklama = "Paket iade rotasına alındı. IadeNo=" + iadeNo,
						OlayZamani = DateTime.Now
					});
					if (!eklendi)
						throw new InvalidOperationException("PaketService konum olayını kaydedemedi.");
				} finally {
					Kapat(paketClient);
				}
				Kaydet(m.Id, "OK", "Adım 3 - PaketService: Paket iade rotasına alındı");

				// ── BİTİŞ: Kargo durumu IADE_BASLATILDI ───────────
				aktifAdim = 4;
				Bekle();
				KargoDurumuYaz(m.TakipNo, "IADE_BASLATILDI", "İade süreci tamamlandı. IadeNo=" + iadeNo);
				Kaydet(m.Id, "OK", "Bitiş - KargoService: Kargo durumu IADE_BASLATILDI yapıldı");

				SagaKuyrugu.Bitir(m.Id, SagaKuyrugu.Tamamlandi, iadeNo);
			} catch (Exception ex) {
				Kaydet(m.Id, "HATA", "Adım " + aktifAdim + " başarısız: " + ex.Message);
				bool telafiTamam = Telafi(m, iadeAcildi, ex.Message);
				SagaKuyrugu.Bitir(m.Id, telafiTamam ? SagaKuyrugu.TelafiEdildi : SagaKuyrugu.Hata, iadeNo);
			}
		}

		// Telafi: yapılmış adımları ters sırada geri al
		private static bool Telafi(SagaKaydi m, bool iadeAcildi, string neden) {
			bool basarili = true;

			if (iadeAcildi) {
				Bekle();
				var iadeClient = new IadeServisClient();
				try {
					if (iadeClient.IadeGeriAl(m.TakipNo, neden))
						Kaydet(m.Id, "TELAFI", "Telafi - IadeService: Açılan iade geri alındı (SAGA_IPTAL)");
					else {
						basarili = false;
						Kaydet(m.Id, "UYARI", "Telafi - IadeService: Geri alınacak açık iade bulunamadı");
					}
				} catch (Exception ex) {
					basarili = false;
					Kaydet(m.Id, "UYARI", "Telafi - IadeService başarısız: " + ex.Message);
				} finally {
					Kapat(iadeClient);
				}
			}

			Bekle();
			string onceki = string.IsNullOrEmpty(m.OncekiKargoDurumu) ? "DAGITIMCIDA" : m.OncekiKargoDurumu;
			try {
				KargoDurumuYaz(m.TakipNo, onceki,
					"SAGA-TELAFİ: İade süreci başarısız oldu, durum geri alındı. Neden: " + neden);
				Kaydet(m.Id, "TELAFI", "Telafi - KargoService: Kargo durumu " + onceki + " olarak geri alındı");
			} catch (Exception ex) {
				basarili = false;
				Kaydet(m.Id, "UYARI", "Telafi - KargoService başarısız: " + ex.Message);
			}
			return basarili;
		}

		private static void KargoDurumuYaz(string takipNo, string durum, string aciklama) {
			var client = new KargoServisClient();
			try {
				if (!client.KargoDurumGuncelle(takipNo, durum, aciklama))
					throw new InvalidOperationException("KargoService durumu güncelleyemedi.");
			} finally {
				Kapat(client);
			}
		}

		private static void Kaydet(int id, string tip, string metin) {
			try { SagaKuyrugu.AdimEkle(id, tip, metin); } catch { }
			// Her adım merkezi loga da yazılır (aynı korelasyon numarasıyla)
			string seviye = (tip == "HATA" || tip == "UYARI") ? "ERROR" : tip == "TELAFI" ? "WARN" : "INFO";
			KargoWeb.Helpers.Korelasyon.Log("Saga#" + id, metin, seviye);
		}

		private static void Bekle() {
			Thread.Sleep(AdimArasiBekleme);
		}

		// WCF istemcisini güvenli kapat (hata durumundaysa Abort)
		private static void Kapat(ICommunicationObject client) {
			try {
				if (client.State == CommunicationState.Faulted) client.Abort();
				else client.Close();
			} catch {
				client.Abort();
			}
		}
	}
}
