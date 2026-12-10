// KargoWeb/Saga/RabbitMqKuyrugu.cs
//
// İade sagası mesajlarının taşındığı RabbitMQ kuyruğu (bulutta: CloudAMQP, bağlantı AMQPS/TLS 1.2).
//   Üretici  : Gonder()            → mesajı kalıcı (persistent) olarak "iade-saga" kuyruğuna yazar,
//                                    broker onayını (publisher confirm) bekler
//   Tüketici : DinlemeyeBasla()    → kuyruğu dinler; mesaj gelince işleyiciyi çağırır, sonra onaylar (ack)
//
// Adres Web.config appSettings "RabbitMqAdresi" içindedir (amqps://kullanici:sifre@sunucu/vhost).
// Adres tanımlı değilse ya da RabbitMQ'ya ulaşılamazsa sistem durmaz: mesaj SagaKuyrugu tablosunda
// bekler ve saga tüketicisi onu veritabanı yedeğinden alır (bkz. IadeSagaOrkestratoru).

using System;
using System.Configuration;
using System.Security.Authentication;
using System.Text;
using Newtonsoft.Json;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace KargoWeb.Saga {

	/// <summary>Kuyruktaki mesajın içeriği. Saganın ayrıntıları SagaKuyrugu tablosunda, mesaj yalnız kaydı işaret eder.</summary>
	public class KuyrukMesaji {
		public int SagaId { get; set; }
		public string TakipNo { get; set; }
		public string MesajTipi { get; set; }
		public string KorelasyonId { get; set; }
		public DateTime Zaman { get; set; }
	}

	public static class RabbitMqKuyrugu {
		public const string KuyrukAdi = "iade-saga";

		private static readonly object _kilit = new object();
		private static IConnection _baglanti;
		private static IModel _gonderimKanali;
		private static IModel _dinlemeKanali;
		private static DateTime _sonBasarisizDeneme = DateTime.MinValue;
		private static string _sonHataNedeni;

		private static string Adres {
			get { return ConfigurationManager.AppSettings["RabbitMqAdresi"]; }
		}

		/// <summary>Web.config'te RabbitMQ adresi var mı?</summary>
		public static bool Tanimli {
			get { return !string.IsNullOrWhiteSpace(Adres); }
		}

		/// <summary>Bağlantı şu an açık mı? (Kapalıysa saga tüketicisi veritabanı yedeğini hemen kullanır.)</summary>
		public static bool Bagli {
			get { return _baglanti != null && _baglanti.IsOpen; }
		}

		/// <summary>Dinleme bir kez başarıyla başlatıldı mı? (Kopan bağlantıyı istemci kendisi yeniden kurar.)</summary>
		public static bool DinlemeBasladi {
			get { return _dinlemeKanali != null; }
		}

		// ── MESAJ BİÇİMİ ────────────────────────────────────────
		public static byte[] MesajOlustur(KuyrukMesaji mesaj) {
			return Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(mesaj));
		}

		public static KuyrukMesaji MesajCoz(byte[] govde) {
			return JsonConvert.DeserializeObject<KuyrukMesaji>(Encoding.UTF8.GetString(govde));
		}

		// ── ÜRETİCİ ─────────────────────────────────────────────
		/// <summary>Mesajı kuyruğa yazar ve broker'ın aldığını onaylamasını bekler. Hata olursa istisna fırlatır.</summary>
		public static void Gonder(int sagaId, string takipNo, string mesajTipi, string korelasyonId) {
			var mesaj = new KuyrukMesaji {
				SagaId = sagaId, TakipNo = takipNo, MesajTipi = mesajTipi,
				KorelasyonId = korelasyonId, Zaman = DateTime.Now
			};

			lock (_kilit) {
				if (_gonderimKanali == null || !_gonderimKanali.IsOpen) {
					_gonderimKanali = BaglantiAl().CreateModel();
					KuyruguTanimla(_gonderimKanali);
					_gonderimKanali.ConfirmSelect();   // publisher confirm: broker "aldım" demeden başarılı sayma
				}

				IBasicProperties ozellikler = _gonderimKanali.CreateBasicProperties();
				ozellikler.Persistent = true;               // broker yeniden başlasa da mesaj kaybolmaz
				ozellikler.ContentType = "application/json";
				ozellikler.MessageId = sagaId.ToString();
				ozellikler.CorrelationId = korelasyonId;
				ozellikler.Type = mesajTipi;

				_gonderimKanali.BasicPublish("", KuyrukAdi, false, ozellikler, MesajOlustur(mesaj));
				_gonderimKanali.WaitForConfirmsOrDie(TimeSpan.FromSeconds(5));
			}
		}

		// ── TÜKETİCİ ────────────────────────────────────────────
		/// <summary>Kuyruğu dinlemeye başlar. Mesajlar tek tek (prefetch 1) gelir; işleyici bitince onaylanır.</summary>
		public static void DinlemeyeBasla(Action<KuyrukMesaji> isleyici) {
			lock (_kilit) {
				if (_dinlemeKanali != null) return;

				IModel kanal = BaglantiAl().CreateModel();
				KuyruguTanimla(kanal);
				kanal.BasicQos(0, 1, false);

				var tuketici = new EventingBasicConsumer(kanal);
				tuketici.Received += (gonderen, e) => {
					try {
						isleyici(MesajCoz(e.Body));
					} catch {
						// İşleyici kendi hatalarını saga günlüğüne yazar; bozuk mesaj kuyruğu tıkamasın
					} finally {
						try { kanal.BasicAck(e.DeliveryTag, false); } catch { }
					}
				};
				kanal.BasicConsume(KuyrukAdi, false, "", false, false, null, tuketici);
				_dinlemeKanali = kanal;
			}
		}

		// ── BAĞLANTI ────────────────────────────────────────────
		private static IConnection BaglantiAl() {
			if (_baglanti != null && _baglanti.IsOpen) return _baglanti;
			if (!Tanimli)
				throw new InvalidOperationException("RabbitMQ adresi tanımlı değil (Web.config appSettings: RabbitMqAdresi).");

			// RabbitMQ'ya az önce ulaşılamadıysa her istekte 5 sn beklememek için 30 sn tekrar deneme
			if ((DateTime.Now - _sonBasarisizDeneme).TotalSeconds < 30)
				throw new InvalidOperationException(
					"son bağlantı denemesi başarısız oldu (" + _sonHataNedeni + "), 30 sn içinde yeniden denenecek");

			try {
				var fabrika = new ConnectionFactory {
					Uri = new Uri(Adres),
					AutomaticRecoveryEnabled = true,                    // bağlantı koparsa kendisi yeniden kurar
					NetworkRecoveryInterval = TimeSpan.FromSeconds(10),
					RequestedHeartbeat = 30,
					RequestedConnectionTimeout = 5000
				};
				fabrika.Ssl.Version = SslProtocols.Tls12;              // CloudAMQP TLS 1.2 ister

				_baglanti = fabrika.CreateConnection("KargoWeb");
				AppDomain.CurrentDomain.DomainUnload += (s, e) => Kapat();
				return _baglanti;
			} catch (Exception ex) {
				_sonBasarisizDeneme = DateTime.Now;
				_sonHataNedeni = AsilNeden(ex);
				throw;
			}
		}

		/// <summary>İç içe istisnaların en içteki (asıl) nedenini kısa metin olarak verir.</summary>
		public static string AsilNeden(Exception ex) {
			while (ex.InnerException != null) ex = ex.InnerException;
			string metin = ex.Message.Replace("\r", " ").Replace("\n", " ").Trim();
			return metin.Length > 150 ? metin.Substring(0, 150) + "…" : metin;
		}

		private static void KuyruguTanimla(IModel kanal) {
			// Kalıcı (durable) kuyruk: broker yeniden başlasa da kuyruk ve içindeki mesajlar korunur
			kanal.QueueDeclare(KuyrukAdi, true, false, false, null);
		}

		public static void Kapat() {
			try { if (_baglanti != null) _baglanti.Close(); } catch { }
		}
	}
}
