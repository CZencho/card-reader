// Çevrimdışı mod: sunucuya ulaşılamadığında cihaz, sunucudan daha önce indirdiği yetkili kart
// listesine göre karar verir. Kararlar kalıcı hafızaya yazılır (elektrik kesilse de kaybolmaz)
// ve bağlantı gelince sunucuya gönderilir.
// Çevrimdışıyken mesai saati ve tatil kuralları uygulanmaz; yalnızca aktif ve süresi geçmemiş kartlar geçer.
// Liste ve gönderim cihaz anahtarı gerektirir.
//
// Kayıt zamanı: cihaz saati sunucudan ayarlandıysa gerçek zaman (Unix saniyesi) saklanır.
// Saat bilinmiyorsa (cihaz sunucuya hiç ulaşamadan yeniden başladıysa) kayıt "saat belirsiz" olarak gönderilir.
#pragma once

#include <WiFi.h>
#include <HTTPClient.h>
#include <Preferences.h>
#include <time.h>
#include "Ayarlar.h"
#include "KurulumPortali.h"
#include "SunucuIstemcisi.h"

// Kalıcı hafızaya olduğu gibi yazılan sabit boyutlu kayıt
struct CevrimdisiKayit {
  char uid[24];
  uint8_t onay;
  uint32_t zaman;      // Unix saniyesi; 0 = bilinmiyor
  uint32_t milisaniye; // millis() değeri (aynı çalışma oturumunda yaş hesabı için)
  uint32_t oturum;     // Kaydın alındığı açılış numarası
};

String beyazListe = "\n";   // "\nUID1\nUID2\n" biçiminde; arama kolay olsun diye başı ve sonu satır sonu
CevrimdisiKayit kuyruk[CEVRIMDISI_KUYRUK_BOYUTU];
int kuyrukAdedi = 0;
uint32_t oturumNumarasi = 0;
unsigned long sonListeGuncelleme = 0;
unsigned long sonKuyrukDenemesi = 0;
bool listeHicGuncellenmedi = true;

void kuyruguKaydet() {
  ayarlar.begin("kartokuyucu", false);
  if (kuyrukAdedi == 0) {
    ayarlar.remove("q");
  } else {
    ayarlar.putBytes("q", kuyruk, sizeof(CevrimdisiKayit) * kuyrukAdedi);
  }
  ayarlar.end();
}

// Açılışta: açılış numarasını artırır, bekleyen kayıtları ve kart listesini kalıcı hafızadan okur
void cevrimdisiModuBaslat() {
  ayarlar.begin("kartokuyucu", false);
  oturumNumarasi = ayarlar.getUInt("boot", 0) + 1;
  ayarlar.putUInt("boot", oturumNumarasi);

  size_t kuyrukBoyutu = ayarlar.getBytesLength("q");
  if (kuyrukBoyutu > 0 && kuyrukBoyutu % sizeof(CevrimdisiKayit) == 0) {
    int adet = (int)(kuyrukBoyutu / sizeof(CevrimdisiKayit));
    kuyrukAdedi = adet < CEVRIMDISI_KUYRUK_BOYUTU ? adet : CEVRIMDISI_KUYRUK_BOYUTU;
    ayarlar.getBytes("q", kuyruk, sizeof(CevrimdisiKayit) * kuyrukAdedi);
  }

  size_t listeBoyutu = ayarlar.getBytesLength("wl");
  if (listeBoyutu > 0) {
    char* tampon = new char[listeBoyutu + 1];
    ayarlar.getBytes("wl", tampon, listeBoyutu);
    tampon[listeBoyutu] = '\0';
    beyazListe = String("\n") + String(tampon) + String("\n");
    delete[] tampon;
  }
  ayarlar.end();

  Serial.print("[OFFLINE] Acilis no: ");
  Serial.print(oturumNumarasi);
  Serial.print("  Bekleyen cevrimdisi kayit: ");
  Serial.print(kuyrukAdedi);
  Serial.print("  Kart listesi boyutu: ");
  Serial.println(beyazListe.length());
}

void beyazListeyiGuncelle() {
  sonListeGuncelleme = millis();
  listeHicGuncellenmedi = false;
  if (WiFi.status() != WL_CONNECTED || cihazAnahtari.length() == 0) return;

  HTTPClient http;
  istekHazirla(http, sunucuKokAdresi() + "/api/device/whitelist");
  const char* basliklar[] = {"X-Server-Time"};
  http.collectHeaders(basliklar, 1);
  int kod = http.GET();
  if (kod == HTTP_CODE_OK) {
    saatiAyarla(atol(http.header("X-Server-Time").c_str()));

    String liste = http.getString();
    liste.trim();
    beyazListe = String("\n") + liste + String("\n");

    ayarlar.begin("kartokuyucu", false);
    ayarlar.putBytes("wl", liste.c_str(), liste.length());
    ayarlar.end();

    Serial.print("[OFFLINE] Yetkili kart listesi guncellendi, boyut: ");
    Serial.println(liste.length());
  } else {
    Serial.print("[OFFLINE] Yetkili kart listesi alinamadi, kod: ");
    Serial.println(kod);
  }
  http.end();
}

// Listeye göre karar verir ve kararı kalıcı kuyruğa yazar
bool cevrimdisiKararVer(const String& uid) {
  bool onay = beyazListe.indexOf(String("\n") + uid + String("\n")) >= 0;

  if (kuyrukAdedi >= CEVRIMDISI_KUYRUK_BOYUTU) {
    // Kuyruk doluysa en eski kayıt düşürülür
    for (int i = 1; i < CEVRIMDISI_KUYRUK_BOYUTU; i++) kuyruk[i - 1] = kuyruk[i];
    kuyrukAdedi = CEVRIMDISI_KUYRUK_BOYUTU - 1;
  }

  CevrimdisiKayit& kayit = kuyruk[kuyrukAdedi];
  memset(&kayit, 0, sizeof(kayit));
  strncpy(kayit.uid, uid.c_str(), sizeof(kayit.uid) - 1);
  kayit.onay = onay ? 1 : 0;
  kayit.zaman = saatAyarli() ? (uint32_t)time(nullptr) : 0;
  kayit.milisaniye = millis();
  kayit.oturum = oturumNumarasi;
  kuyrukAdedi++;
  kuyruguKaydet();

  Serial.print("[OFFLINE] Cevrimdisi karar: ");
  Serial.print(onay ? "ONAY" : "RET");
  Serial.print(saatAyarli() ? "" : " (saat bilinmiyor)");
  Serial.print("  Bekleyen kayit: ");
  Serial.println(kuyrukAdedi);
  return onay;
}

// Bekleyen çevrimdışı kayıtları sunucuya gönderir
void kuyruguGonder() {
  sonKuyrukDenemesi = millis();
  if (kuyrukAdedi == 0 || WiFi.status() != WL_CONNECTED || cihazAnahtari.length() == 0) return;

  // UID'ler onaltılık olduğu için JSON elle güvenle oluşturulabilir
  String govde = "[";
  unsigned long simdi = millis();
  for (int i = 0; i < kuyrukAdedi; i++) {
    const CevrimdisiKayit& k = kuyruk[i];
    if (i > 0) govde += ",";
    govde += "{\"cardUid\":\"" + String(k.uid) + "\",\"granted\":" + (k.onay ? "true" : "false");
    if (k.zaman > 0) {
      govde += ",\"timestamp\":" + String((unsigned long)k.zaman);
    } else if (k.oturum == oturumNumarasi) {
      govde += ",\"ageSeconds\":" + String((simdi - k.milisaniye) / 1000);
    } else {
      govde += ",\"timeUnknown\":true";
    }
    govde += "}";
  }
  govde += "]";

  HTTPClient http;
  istekHazirla(http, sunucuKokAdresi() + "/api/device/offline-logs");
  http.addHeader("Content-Type", "application/json");
  int kod = http.POST(govde);
  http.end();

  if (kod == HTTP_CODE_OK) {
    Serial.print("[OFFLINE] Cevrimdisi kayitlar gonderildi: ");
    Serial.println(kuyrukAdedi);
    kuyrukAdedi = 0;
    kuyruguKaydet();
  }
}

// loop() içinden çağrılır: listeyi ve kuyruğu zamanı gelince işler
void cevrimdisiModDongusu() {
  unsigned long simdi = millis();
  if (listeHicGuncellenmedi || simdi - sonListeGuncelleme >= BEYAZ_LISTE_YENILEME_MS) {
    beyazListeyiGuncelle();
  }
  if (kuyrukAdedi > 0 && simdi - sonKuyrukDenemesi >= KUYRUK_GONDERME_MS) {
    kuyruguGonder();
  }
}
