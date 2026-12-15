// Çevrimdışı mod: sunucuya ulaşılamadığında cihaz, sunucudan daha önce indirdiği yetkili kart
// listesine göre karar verir. Bu kararlar RAM'de sıraya alınır ve bağlantı gelince sunucuya gönderilir.
// Çevrimdışıyken mesai saati ve tatil kuralları uygulanmaz; yalnızca aktif ve süresi geçmemiş kartlar geçer.
// Liste cihaz anahtarı gerektirir; anahtarsız cihazda çevrimdışı modda tüm kartlar reddedilir.
#pragma once

#include <WiFi.h>
#include <HTTPClient.h>
#include <Preferences.h>
#include "Ayarlar.h"
#include "KurulumPortali.h"
#include "SunucuIstemcisi.h"

struct CevrimdisiKayit {
  String uid;
  bool onay;
  unsigned long zamanMs;
};

String beyazListe = "\n";   // "\nUID1\nUID2\n" biçiminde; arama kolay olsun diye başı ve sonu satır sonu
CevrimdisiKayit kuyruk[CEVRIMDISI_KUYRUK_BOYUTU];
int kuyrukAdedi = 0;
unsigned long sonListeGuncelleme = 0;
unsigned long sonKuyrukDenemesi = 0;
bool listeHicGuncellenmedi = true;

// Önceki çalışmadan kalan listeyi kalıcı hafızadan okur (elektrik kesilip sunucu kapalıysa da çalışsın)
void beyazListeyiYukle() {
  ayarlar.begin("kartokuyucu", true);
  size_t boyut = ayarlar.getBytesLength("wl");
  if (boyut > 0) {
    char* tampon = new char[boyut + 1];
    ayarlar.getBytes("wl", tampon, boyut);
    tampon[boyut] = '\0';
    beyazListe = String("\n") + String(tampon) + String("\n");
    delete[] tampon;
  }
  ayarlar.end();
  Serial.print("[OFFLINE] Kayitli yetkili kart listesi yuklendi, boyut: ");
  Serial.println(beyazListe.length());
}

void beyazListeyiGuncelle() {
  sonListeGuncelleme = millis();
  listeHicGuncellenmedi = false;
  if (WiFi.status() != WL_CONNECTED || cihazAnahtari.length() == 0) return;

  HTTPClient http;
  istekHazirla(http, sunucuKokAdresi() + "/api/device/whitelist");
  int kod = http.GET();
  if (kod == HTTP_CODE_OK) {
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

// Listeye göre karar verir ve kararı gönderilmek üzere sıraya alır
bool cevrimdisiKararVer(const String& uid) {
  bool onay = beyazListe.indexOf(String("\n") + uid + String("\n")) >= 0;

  if (kuyrukAdedi >= CEVRIMDISI_KUYRUK_BOYUTU) {
    // Kuyruk doluysa en eski kayıt düşürülür
    for (int i = 1; i < CEVRIMDISI_KUYRUK_BOYUTU; i++) kuyruk[i - 1] = kuyruk[i];
    kuyrukAdedi = CEVRIMDISI_KUYRUK_BOYUTU - 1;
  }
  kuyruk[kuyrukAdedi].uid = uid;
  kuyruk[kuyrukAdedi].onay = onay;
  kuyruk[kuyrukAdedi].zamanMs = millis();
  kuyrukAdedi++;

  Serial.print("[OFFLINE] Cevrimdisi karar: ");
  Serial.print(onay ? "ONAY" : "RET");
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
    if (i > 0) govde += ",";
    govde += "{\"cardUid\":\"" + kuyruk[i].uid + "\",\"granted\":" + (kuyruk[i].onay ? "true" : "false") +
             ",\"ageSeconds\":" + String((simdi - kuyruk[i].zamanMs) / 1000) + "}";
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
