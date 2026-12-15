// Wi-Fi kurulum sayfası ve kalıcı ayarlar.
// Cihaz kayıtlı ağa bağlanamazsa kendi kurulum ağını açar; telefonla bu ağa bağlanıp açılan sayfadan
// Wi-Fi ağı, sunucu adresi, cihaz anahtarı ve kurulum şifresi girilir.
// Wi-Fi bilgileri ESP32'nin kalıcı hafızasında, diğerleri Preferences'ta saklanır.
#pragma once

#include <WiFi.h>
#include <WiFiManager.h>   // Kütüphane Yöneticisi: "WiFiManager" (tzapu)
#include <Preferences.h>
#include "Ayarlar.h"
#include "Geribildirim.h"

Preferences ayarlar;
WiFiManager wifiManager;
String sunucuAdresi;
String cihazAnahtari;
String kurulumSifresi;

// Kurulum sayfası etiketleri, tarayıcıda karakter sorunu olmasın diye Türkçe karakter içermez
WiFiManagerParameter sunucuParametresi("server", "Sunucu adresi (orn. http://192.168.1.10:5000/api/access)", "", 128);
WiFiManagerParameter anahtarParametresi("devkey", "Cihaz anahtari (paneldeki Cihazlar sayfasindan, bos birakilirsa degismez)", "", 64, " type='password'");
WiFiManagerParameter kurulumSifresiParametresi("appass", "Yeni kurulum agi sifresi (en az 8 karakter, bos birakilirsa degismez)", "", 64, " type='password'");

void ayarlariYukle() {
  ayarlar.begin("kartokuyucu", true);
  sunucuAdresi = ayarlar.getString("server", VARSAYILAN_SUNUCU_ADRESI);
  cihazAnahtari = ayarlar.getString("devkey", "");
  kurulumSifresi = ayarlar.getString("appass", VARSAYILAN_KURULUM_SIFRESI);
  ayarlar.end();

  sunucuParametresi.setValue(sunucuAdresi.c_str(), 128);

  if (kurulumSifresi == VARSAYILAN_KURULUM_SIFRESI) {
    Serial.println("[UYARI] Kurulum agi varsayilan sifreyi kullaniyor. Kurulum sayfasindan degistirin.");
  }
  if (cihazAnahtari.length() == 0) {
    Serial.println("[UYARI] Cihaz anahtari girilmemis. Panelde Cihazlar sayfasindan anahtar alip kurulum sayfasina girin.");
  }
}

// Kurulum sayfasında girilen değerleri kaydeder
void portalAyarlariniKaydet() {
  String yeniSunucu = String(sunucuParametresi.getValue());
  yeniSunucu.trim();
  String yeniAnahtar = String(anahtarParametresi.getValue());
  yeniAnahtar.trim();
  String yeniSifre = String(kurulumSifresiParametresi.getValue());
  yeniSifre.trim();

  ayarlar.begin("kartokuyucu", false);

  if (yeniSunucu.startsWith("http") && yeniSunucu != sunucuAdresi) {
    sunucuAdresi = yeniSunucu;
    ayarlar.putString("server", sunucuAdresi);
    Serial.print("[KURULUM] Yeni sunucu adresi kaydedildi: ");
    Serial.println(sunucuAdresi);
  }

  if (yeniAnahtar.length() > 0 && yeniAnahtar != cihazAnahtari) {
    cihazAnahtari = yeniAnahtar;
    ayarlar.putString("devkey", cihazAnahtari);
    Serial.println("[KURULUM] Cihaz anahtari kaydedildi.");
  }

  if (yeniSifre.length() >= 8 && yeniSifre != kurulumSifresi) {
    kurulumSifresi = yeniSifre;
    ayarlar.putString("appass", kurulumSifresi);
    Serial.println("[KURULUM] Kurulum agi sifresi degistirildi.");
  } else if (yeniSifre.length() > 0 && yeniSifre.length() < 8) {
    Serial.println("[KURULUM] Kurulum sifresi en az 8 karakter olmali; degistirilmedi.");
  }

  ayarlar.end();

  // Gizli alanlar sayfa tekrar açıldığında boş gelsin
  anahtarParametresi.setValue("", 64);
  kurulumSifresiParametresi.setValue("", 64);
}

void kurulumModunaGirildi(WiFiManager* wm) {
  (void)wm;
  Serial.print("[KURULUM] Kurulum agi acildi: ");
  Serial.println(KURULUM_AG_ADI);
  Serial.print("[KURULUM] Telefonla baglanip tarayicida acin: ");
  Serial.println(WiFi.softAPIP());
  kurulumModuGoster();
}

void wifiManagerHazirla() {
  WiFi.mode(WIFI_STA);

  wifiManager.setTitle("Kart Okuyucu Kurulumu");
  wifiManager.addParameter(&sunucuParametresi);
  wifiManager.addParameter(&anahtarParametresi);
  wifiManager.addParameter(&kurulumSifresiParametresi);

  // Kurulum sayfasında yalnızca Wi-Fi ayarı ve çıkış olsun.
  // Varsayılan menüdeki kablosuz firmware yükleme (update) güvenlik nedeniyle kapalı.
  static std::vector<const char*> menu = {"wifi", "exit"};
  wifiManager.setMenu(menu);
  wifiManager.setShowInfoUpdate(false);

  wifiManager.setConnectTimeout(20);
  wifiManager.setConfigPortalTimeout(KURULUM_ZAMAN_ASIMI_SN);
  wifiManager.setBreakAfterConfig(true);  // Bağlantı başarısız olsa da girilen ayarlar kaydedilsin
  wifiManager.setAPCallback(kurulumModunaGirildi);
}

void baglantiBilgisiYaz() {
  Serial.print("[NETWORK] Baglanti basarili. Ag: ");
  Serial.print(WiFi.SSID());
  Serial.print("  IP: ");
  Serial.println(WiFi.localIP());
  Serial.print("[NETWORK] Sunucu: ");
  Serial.println(sunucuAdresi);
}

// Kayıtlı ağa bağlanır; bağlanamazsa kurulum sayfasını açar, o da kullanılmazsa cihazı yeniden başlatır
void wifiBaglan() {
  pinMode(KURULUM_BUTON_PIN, INPUT_PULLUP);
  ayarlariYukle();
  wifiManagerHazirla();
  Serial.println("[NETWORK] Kayitli Wi-Fi agina baglaniliyor...");
  ekranYaz("Wi-Fi baglaniyor", "");

  if (!wifiManager.autoConnect(KURULUM_AG_ADI, kurulumSifresi.c_str())) {
    portalAyarlariniKaydet();
    Serial.println("[NETWORK] Baglanti kurulamadi. Cihaz yeniden baslatiliyor...");
    delay(1000);
    ESP.restart();
  }

  portalAyarlariniKaydet();
  ledleriKapat();
  WiFi.setAutoReconnect(true);
  baglantiBilgisiYaz();
}

// BOOT butonu 3 saniye basılı tutulursa kurulum sayfasını açar
void kurulumButonunuKontrolEt() {
  if (digitalRead(KURULUM_BUTON_PIN) != LOW) {
    return;
  }

  unsigned long baslangic = millis();
  while (digitalRead(KURULUM_BUTON_PIN) == LOW) {
    if (millis() - baslangic >= KURULUM_BUTON_SURESI_MS) {
      Serial.println("\n[KURULUM] Kurulum sayfasi istendi.");
      bool baglandi = wifiManager.startConfigPortal(KURULUM_AG_ADI, kurulumSifresi.c_str());
      portalAyarlariniKaydet();
      ledleriKapat();

      if (!baglandi || WiFi.status() != WL_CONNECTED) {
        Serial.println("[KURULUM] Ag baglantisi yok. Cihaz yeniden baslatiliyor...");
        delay(1000);
        ESP.restart();
      }

      baglantiBilgisiYaz();
      beklemeEkrani();
      return;
    }
    delay(10);
  }
}
