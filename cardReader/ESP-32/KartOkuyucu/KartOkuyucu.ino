// Kart okuyucu firmware'i (ESP32 + RC522)
//
// Dosyalar:
//   Ayarlar.h          Pinler, süreler, isteğe bağlı donanım (buzzer, LCD)
//   Geribildirim.h     LED, buzzer ve ekran
//   KurulumPortali.h   Wi-Fi kurulum sayfası ve kalıcı ayarlar (sunucu adresi, cihaz anahtarı)
//   SunucuIstemcisi.h  Sunucuya kart doğrulatma
//   CevrimdisiMod.h    Sunucuya ulaşılamazken yetkili kart listesiyle karar ve sonradan gönderme
//
// Gerekli kütüphaneler: MFRC522, ArduinoJson, WiFiManager (tzapu)
// Ekran kullanılıyorsa (Ayarlar.h -> EKRAN_VAR 1): LiquidCrystal I2C

#include <SPI.h>
#include <MFRC522.h>
#include "Ayarlar.h"
#include "Geribildirim.h"
#include "KurulumPortali.h"
#include "SunucuIstemcisi.h"
#include "CevrimdisiMod.h"

MFRC522 mfrc522(SS_PIN, RST_PIN);

void setup() {
  Serial.begin(115200);
  Serial.println("\n[SYSTEM] Boot sequence baslatildi.");

  geribildirimBaslat();

  // SPI donanım yolunu ve RFID modülünü başlat
  SPI.begin();
  mfrc522.PCD_Init();
  Serial.println("[SYSTEM] RFID-RC522 Modulu basariyla baslatildi.");

  cevrimdisiModuBaslat();

  // Ağ bağlantısı: kayıtlı ağa bağlanır, bağlanamazsa kurulum ağını açar
  wifiBaglan();

  Serial.println("[SYSTEM] Istemci hazir. Lutfen bir kart okutun...");
  Serial.println("[SYSTEM] Ayarlari degistirmek icin BOOT butonunu 3 saniye basili tutun.");
  beklemeEkrani();
}

// Okunan kartın UID veri bloğunu string formata dönüştürür (Örn: A1B2C3D4)
String uidOku() {
  String uid = "";
  for (byte i = 0; i < mfrc522.uid.size; i++) {
    uid += String(mfrc522.uid.uidByte[i] < 0x10 ? "0" : "");
    uid += String(mfrc522.uid.uidByte[i], HEX);
  }
  uid.toUpperCase();
  return uid;
}

void loop() {
  // BOOT butonu basılı tutulursa kurulum sayfasını açar
  kurulumButonunuKontrolEt();

  // Yetkili kart listesini güncel tutar, bekleyen çevrimdışı kayıtları gönderir
  cevrimdisiModDongusu();

  // Yeni bir kart okutulup okutulmadığını kontrol eder
  if (!mfrc522.PICC_IsNewCardPresent()) {
    return;
  }

  // Kartın seri numarasının (UID) okunabilirliğini denetler
  if (!mfrc522.PICC_ReadCardSerial()) {
    return;
  }

  String okunanUID = uidOku();

  Serial.println("\n--------------------------------------------------");
  Serial.println("[INPUT] RFID Kart Algilandi!");
  Serial.print("[PROCESS] Okunan UID: ");
  Serial.println(okunanUID);

  // Mükerrer (çoklu) okumayı engellemek için kart modülünü duraklatır
  mfrc522.PICC_HaltA();

  // UID'yi sunucuya doğrulatır; sunucuya ulaşılamazsa çevrimdışı listeyle karar verir
  DogrulamaSonucu sonuc = kartDogrula(okunanUID);

  if (sonuc.durum == DOGRULAMA_ULASILAMADI) {
    bool onay = cevrimdisiKararVer(okunanUID);
    sonucuGoster(onay, onay ? "Cevrimdisi Onay" : "Cevrimdisi Ret", "");
  } else {
    sonucuGoster(sonuc.durum == DOGRULAMA_ONAY, sonuc.mesaj, sonuc.isim);
  }

  delay(1000); // Sistemin yeni okumaya geçmesi için bekleme süresi
}
