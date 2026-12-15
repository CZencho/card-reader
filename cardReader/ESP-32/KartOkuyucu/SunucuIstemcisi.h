// Sunucu ile iletişim: kart doğrulama ve cihaz anahtarı başlığı
#pragma once

#include <WiFi.h>
#include <HTTPClient.h>
#include <ArduinoJson.h>
#include <sys/time.h>
#include <time.h>
#include "Ayarlar.h"
#include "KurulumPortali.h"

enum DogrulamaDurumu {
  DOGRULAMA_ONAY,
  DOGRULAMA_RET,
  DOGRULAMA_ANAHTAR_HATASI,   // Sunucu cihaz anahtarını kabul etmedi (401)
  DOGRULAMA_ULASILAMADI       // Ağ yok veya sunucu cevap vermedi: çevrimdışı karar verilir
};

struct DogrulamaSonucu {
  DogrulamaDurumu durum;
  String mesaj;
  String isim;
};

// --- Cihaz saati ---
// Cihazda pil destekli saat yok. Sunucu her cevapta kendi saatini (Unix saniyesi) gönderir;
// cihaz saatini buna göre ayarlar. Böylece çevrimdışı kayıtlar gerçek zamanla saklanır.
const time_t GECERLI_SAAT_ALT_SINIRI = 1700000000;   // 2023: bundan küçükse saat ayarlanmamış demektir

bool saatAyarli() {
  return time(nullptr) > GECERLI_SAAT_ALT_SINIRI;
}

void saatiAyarla(long long unixSaniye) {
  if (unixSaniye <= GECERLI_SAAT_ALT_SINIRI) return;
  struct timeval tv;
  tv.tv_sec = (time_t)unixSaniye;
  tv.tv_usec = 0;
  settimeofday(&tv, nullptr);
}

// "http://192.168.1.10:5000/api/access" -> "http://192.168.1.10:5000"
String sunucuKokAdresi() {
  String kok = sunucuAdresi;
  if (kok.endsWith("/api/access")) {
    kok = kok.substring(0, kok.length() - String("/api/access").length());
  }
  while (kok.endsWith("/")) {
    kok = kok.substring(0, kok.length() - 1);
  }
  return kok;
}

// İsteği hazırlar: zaman aşımı ve cihaz anahtarı başlığı
void istekHazirla(HTTPClient& http, const String& adres) {
  http.begin(adres);
  http.setConnectTimeout(SUNUCU_ZAMAN_ASIMI_MS);
  http.setTimeout(SUNUCU_ZAMAN_ASIMI_MS);
  if (cihazAnahtari.length() > 0) {
    http.addHeader("X-Device-Key", cihazAnahtari);
  }
}

// Okunan UID'yi JSON formatına dönüştürüp HTTP POST isteğiyle sunucuya gönderir
DogrulamaSonucu kartDogrula(const String& uid) {
  DogrulamaSonucu sonuc = {DOGRULAMA_ULASILAMADI, "Sunucuya ulasilamadi", ""};

  if (WiFi.status() != WL_CONNECTED) {
    Serial.println("[ERROR] Ag baglantisi yok.");
    return sonuc;
  }

  HTTPClient http;
  istekHazirla(http, sunucuAdresi);
  http.addHeader("Content-Type", "application/json");

  StaticJsonDocument<128> gonderilecekJson;
  gonderilecekJson["CardUID"] = uid.c_str();
  String gonderilecekVeri;
  serializeJson(gonderilecekJson, gonderilecekVeri);

  Serial.print("[NETWORK] POST Istegi Gonderiliyor Payload: ");
  Serial.println(gonderilecekVeri);

  int httpKodu = http.POST(gonderilecekVeri);
  Serial.print("[NETWORK] HTTP Status Code: ");
  Serial.println(httpKodu);

  if (httpKodu == HTTP_CODE_OK) {
    String yanit = http.getString();
    Serial.print("[NETWORK] Sunucu Yaniti (Body): ");
    Serial.println(yanit);

    StaticJsonDocument<512> gelenJson;
    DeserializationError hata = deserializeJson(gelenJson, yanit);
    if (!hata) {
      bool onay = gelenJson["granted"] | false;
      sonuc.durum = onay ? DOGRULAMA_ONAY : DOGRULAMA_RET;
      sonuc.mesaj = String(gelenJson["message"] | "");
      sonuc.isim = String(gelenJson["userName"] | "");
      saatiAyarla(gelenJson["serverTime"] | 0L);
    } else {
      Serial.println("[ERROR] JSON parse islemi basarisiz.");
      sonuc.durum = DOGRULAMA_RET;
      sonuc.mesaj = "Gecersiz yanit";
    }
  } else if (httpKodu == 401) {
    Serial.println("[ERROR] Cihaz anahtari sunucu tarafindan reddedildi. Kurulum sayfasindan dogru anahtari girin.");
    sonuc.durum = DOGRULAMA_ANAHTAR_HATASI;
    sonuc.mesaj = "Anahtar hatali";
  } else if (httpKodu > 0) {
    // Sunucu cevap verdi ama beklenmeyen kod (ör. 400, 500): güvenli tarafta kal, reddet
    Serial.println("[ERROR] Beklenmeyen sunucu yaniti.");
    sonuc.durum = DOGRULAMA_RET;
    sonuc.mesaj = "Sunucu hatasi";
  } else {
    Serial.println("[ERROR] Sunucuya erisim saglanamadi.");
  }

  http.end();
  return sonuc;
}
