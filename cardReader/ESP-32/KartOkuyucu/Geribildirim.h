// Kullanıcıya geri bildirim: LED'ler, buzzer ve isteğe bağlı LCD ekran
#pragma once

#include <WiFi.h>
#include "Ayarlar.h"

#if EKRAN_VAR
#include <Wire.h>
#include <LiquidCrystal_I2C.h>   // Kütüphane Yöneticisi: "LiquidCrystal I2C" (Frank de Brabander)
LiquidCrystal_I2C ekran(EKRAN_ADRESI, 16, 2);
#endif

// LCD Türkçe karakter gösteremediği için ASCII'ye çevirir
String asciiYap(String metin) {
  const char* turkce[] = {"ç", "Ç", "ğ", "Ğ", "ı", "İ", "ö", "Ö", "ş", "Ş", "ü", "Ü"};
  const char* ascii[]  = {"c", "C", "g", "G", "i", "I", "o", "O", "s", "S", "u", "U"};
  for (int i = 0; i < 12; i++) {
    metin.replace(turkce[i], ascii[i]);
  }
  return metin;
}

void ekranYaz(const String& satir1, const String& satir2) {
#if EKRAN_VAR
  ekran.clear();
  ekran.setCursor(0, 0);
  ekran.print(asciiYap(satir1).substring(0, 16));
  ekran.setCursor(0, 1);
  ekran.print(asciiYap(satir2).substring(0, 16));
#else
  (void)satir1;
  (void)satir2;
#endif
}

void geribildirimBaslat() {
  pinMode(LED_YESIL_PIN, OUTPUT);
  pinMode(LED_KIRMIZI_PIN, OUTPUT);
  digitalWrite(LED_YESIL_PIN, LOW);
  digitalWrite(LED_KIRMIZI_PIN, LOW);

#if BUZZER_VAR
  pinMode(BUZZER_PIN, OUTPUT);
  digitalWrite(BUZZER_PIN, LOW);
#endif

#if EKRAN_VAR
  Wire.begin(EKRAN_SDA_PIN, EKRAN_SCL_PIN);
  ekran.init();
  ekran.backlight();
#endif
  ekranYaz("Kart Okuyucu", "Baslatiliyor...");
}

void bipSesi(int adet, int sureMs) {
#if BUZZER_VAR
  for (int i = 0; i < adet; i++) {
    digitalWrite(BUZZER_PIN, HIGH);
    delay(sureMs);
    digitalWrite(BUZZER_PIN, LOW);
    if (i < adet - 1) delay(80);
  }
#else
  (void)adet;
  (void)sureMs;
#endif
}

void ledleriKapat() {
  digitalWrite(LED_YESIL_PIN, LOW);
  digitalWrite(LED_KIRMIZI_PIN, LOW);
}

void beklemeEkrani() {
  ekranYaz("Kart okutun", WiFi.status() == WL_CONNECTED ? "" : "(Cevrimdisi)");
}

// Kurulum modunda iki LED birlikte yanar
void kurulumModuGoster() {
  digitalWrite(LED_YESIL_PIN, HIGH);
  digitalWrite(LED_KIRMIZI_PIN, HIGH);
  ekranYaz("Kurulum modu", KURULUM_AG_ADI);
}

// Sunucunun (ya da çevrimdışı listenin) kararına göre LED, buzzer ve ekranı sürer
void sonucuGoster(bool onay, const String& mesaj, const String& isim) {
  if (onay) {
    Serial.println("[OUTPUT] Yetkilendirme BASARILI. Yesil LED aktif edildi.");
    digitalWrite(LED_YESIL_PIN, HIGH);
    digitalWrite(LED_KIRMIZI_PIN, LOW);
    ekranYaz(isim.length() > 0 ? "Hos geldin" : mesaj, isim.length() > 0 ? isim : "");
    bipSesi(1, 120);
  } else {
    Serial.print("[OUTPUT] Yetkilendirme REDDEDILDI (");
    Serial.print(mesaj);
    Serial.println("). Kirmizi LED aktif edildi.");
    digitalWrite(LED_YESIL_PIN, LOW);
    digitalWrite(LED_KIRMIZI_PIN, HIGH);
    ekranYaz("Reddedildi", mesaj);
    bipSesi(3, 80);
  }

  // LED gösterimi veya kapı kilit mekanizmasının açık kalacağı süre
  delay(SONUC_GOSTERME_MS);

  ledleriKapat();
  beklemeEkrani();
  Serial.println("[SYSTEM] LED statuleri sifirlandi. Beklemeye geciliyor...");
}
