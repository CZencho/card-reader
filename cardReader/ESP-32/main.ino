#include <WiFi.h>
#include <HTTPClient.h>
#include <ArduinoJson.h>
#include <SPI.h>
#include <MFRC522.h>
#include <WiFiManager.h>   // https://github.com/tzapu/WiFiManager (Kütüphane Yöneticisi: "WiFiManager" by tzapu)
#include <Preferences.h>

// --- Ağ ve Sunucu Ayarları ---
// Wi-Fi adı ve şifresi artık kodda tutulmuyor. Cihaz kayıtlı ağa bağlanamazsa
// kendi kurulum ağını açar; telefonla bu ağa bağlanıp açılan sayfadan ağ seçilir.
// Wi-Fi bilgileri ESP32'nin kalıcı hafızasında, sunucu adresi ve kurulum şifresi Preferences'ta saklanır.
const char* KURULUM_AG_ADI = "KartOkuyucu-Kurulum";
const char* VARSAYILAN_KURULUM_SIFRESI = "kartokuyucu";   // İlk kurulumda değiştirilmesi önerilir (en az 8 karakter)
const char* VARSAYILAN_SUNUCU_ADRESI = "http://192.168.137.1:5000/api/access";

const int KURULUM_BUTON_PIN = 0;                  // Kart üzerindeki BOOT butonu
const unsigned long KURULUM_BUTON_SURESI_MS = 3000; // Bu süre basılı tutulursa kurulum sayfası açılır
const unsigned long KURULUM_ZAMAN_ASIMI_SN = 180;   // Kurulum sayfası bu süre kullanılmazsa cihaz yeniden başlar

Preferences ayarlar;
WiFiManager wifiManager;
String sunucuAdresi;
String kurulumSifresi;

// Kurulum sayfası etiketleri, tarayıcıda karakter sorunu olmasın diye Türkçe karakter içermez
WiFiManagerParameter sunucuParametresi("server", "Sunucu adresi (orn. http://192.168.1.10:5000/api/access)", "", 128);
WiFiManagerParameter kurulumSifresiParametresi("appass", "Yeni kurulum agi sifresi (en az 8 karakter, bos birakilirsa degismez)", "", 64, " type='password'");

// Fonksiyon bildirimleri (tanımları dosyanın sonunda)
void ayarlariYukle();
void wifiManagerHazirla();
void kurulumModunaGirildi(WiFiManager* wm);
void portalAyarlariniKaydet();
void kurulumButonunuKontrolEt();
void ledleriKapat();
void parmakIziDogrula(const char* fingerprintId);
void ledDurumGoster(bool eslesmeVarMi);

// RFID Modülü Donanım Pin Tanımlamaları
#define RST_PIN 22 
#define SS_PIN 5   

MFRC522 mfrc522(SS_PIN, RST_PIN);

const int LED_YESIL_PIN = 26;
const int LED_KIRMIZI_PIN = 27;

void setup() {
  Serial.begin(115200);

  pinMode(LED_YESIL_PIN, OUTPUT);
  pinMode(LED_KIRMIZI_PIN, OUTPUT);
  digitalWrite(LED_YESIL_PIN, LOW);
  digitalWrite(LED_KIRMIZI_PIN, LOW);

  Serial.println("\n[SYSTEM] Boot sequence baslatildi.");

  // SPI donanım yolunu ve RFID modülünü başlat
  SPI.begin();
  mfrc522.PCD_Init();
  Serial.println("[SYSTEM] RFID-RC522 Modulu basariyla baslatildi.");

  pinMode(KURULUM_BUTON_PIN, INPUT_PULLUP);
  ayarlariYukle();

  // Ağ Bağlantı Süreci: kayıtlı ağa bağlanır, bağlanamazsa kurulum ağını açar
  wifiManagerHazirla();
  Serial.println("[NETWORK] Kayitli Wi-Fi agina baglaniliyor...");

  if (!wifiManager.autoConnect(KURULUM_AG_ADI, kurulumSifresi.c_str())) {
    portalAyarlariniKaydet();
    Serial.println("[NETWORK] Baglanti kurulamadi. Cihaz yeniden baslatiliyor...");
    delay(1000);
    ESP.restart();
  }

  portalAyarlariniKaydet();
  ledleriKapat();
  WiFi.setAutoReconnect(true);

  Serial.print("[NETWORK] Baglanti basarili. Ag: ");
  Serial.print(WiFi.SSID());
  Serial.print("  IP: ");
  Serial.println(WiFi.localIP());
  Serial.print("[NETWORK] Sunucu: ");
  Serial.println(sunucuAdresi);
  Serial.println("[SYSTEM] Istemci hazir. Lutfen bir kart okutun...");
  Serial.println("[SYSTEM] Ayarlari degistirmek icin BOOT butonunu 3 saniye basili tutun.");
}

void loop() {
  // BOOT butonu basılı tutulursa kurulum sayfasını açar
  kurulumButonunuKontrolEt();

  // Yeni bir kart okutulup okutulmadığını kontrol eder
  if (!mfrc522.PICC_IsNewCardPresent()) {
    return;
  }

  // Kartın seri numarasının (UID) okunabilirliğini denetler
  if (!mfrc522.PICC_ReadCardSerial()) {
    return;
  }

  // Okunan kartın UID veri bloğunu string formata dönüştürür (Örn: A1B2C3D4)
  String okunanUID = "";
  for (byte i = 0; i < mfrc522.uid.size; i++) {
    okunanUID += String(mfrc522.uid.uidByte[i] < 0x10 ? "0" : "");
    okunanUID += String(mfrc522.uid.uidByte[i], HEX);
  }
  okunanUID.toUpperCase(); 

  Serial.println("\n--------------------------------------------------");
  Serial.println("[INPUT] RFID Kart Algilandi!");
  Serial.print("[PROCESS] Okunan UID: ");
  Serial.println(okunanUID);

  // Mükerrer (çoklu) okumayı engellemek için kart modülünü duraklatır
  mfrc522.PICC_HaltA();

  // Elde edilen UID bilgisini onay için C# API'sine iletir
  parmakIziDogrula(okunanUID.c_str());

  delay(1000); // Sistemin yeni okumaya geçmesi için bekleme süresi
}

// Okunan UID'yi JSON formatına dönüştürüp HTTP POST isteğiyle sunucuya gönderir
void parmakIziDogrula(const char* fingerprintId) {
  if (WiFi.status() != WL_CONNECTED) {
    Serial.println("[ERROR] Ag baglantisi kayip. Istek iptal edildi.");
    ledDurumGoster(false);
    return;
  }

  HTTPClient http;
  http.begin(sunucuAdresi);
  http.addHeader("Content-Type", "application/json");

  StaticJsonDocument<128> gonderilecekJson;
  gonderilecekJson["CardUID"] = fingerprintId;
  String gonderilecekVeri;
  serializeJson(gonderilecekJson, gonderilecekVeri);

  Serial.print("[NETWORK] POST Istegi Gonderiliyor Payload: ");
  Serial.println(gonderilecekVeri);

  int httpKodu = http.POST(gonderilecekVeri);
  Serial.print("[NETWORK] HTTP Status Code: ");
  Serial.println(httpKodu);

  // Sunucudan başarılı yanıt (200 OK) alınırsa veriyi işler
  if (httpKodu == HTTP_CODE_OK) {
    String yanit = http.getString();
    Serial.print("[NETWORK] Sunucu Yaniti (Body): ");
    Serial.println(yanit);
   
    StaticJsonDocument<256> gelenJson;
    DeserializationError hata = deserializeJson(gelenJson, yanit);
    
    if (!hata) {
      bool eslesmeVarMi = gelenJson["granted"] | false;
      ledDurumGoster(eslesmeVarMi);
    } else {
      Serial.println("[ERROR] JSON parse islemi basarisiz.");
      ledDurumGoster(false);
    }
  } else {
    Serial.println("[ERROR] Sunucuya erisim saglanamadi veya beklemeyen yanit alindi.");
    ledDurumGoster(false);
  }
  
  http.end();
}

// Sunucunun yetki sonucuna göre fiziksel donanımı (Röle ve LED) tetikler
void ledDurumGoster(bool eslesmeVarMi) {
  if (eslesmeVarMi) {
    Serial.println("[OUTPUT] Yetkilendirme BASARILI. Yesil LED aktif edildi.");
    digitalWrite(LED_YESIL_PIN, HIGH);
    digitalWrite(LED_KIRMIZI_PIN, LOW);
  } else {
    Serial.println("[OUTPUT] Yetkilendirme REDDEDILDI. Kirmizi LED aktif edildi.");
    digitalWrite(LED_YESIL_PIN, LOW);
    digitalWrite(LED_KIRMIZI_PIN, HIGH);
  }
  
  // LED gösterimi veya Kapı kilit mekanizmasının açık kalacağı süre
  delay(2000);
  
  digitalWrite(LED_YESIL_PIN, LOW);
  digitalWrite(LED_KIRMIZI_PIN, LOW);
  Serial.println("[SYSTEM] LED statuleri sifirlandi. Beklemeye geciliyor...");
}

// ------------------------------------------------------------------
// Wi-Fi kurulum sayfası ve kalıcı ayarlar
// ------------------------------------------------------------------

// Sunucu adresini ve kurulum şifresini kalıcı hafızadan okur
void ayarlariYukle() {
  ayarlar.begin("kartokuyucu", true);
  sunucuAdresi = ayarlar.getString("server", VARSAYILAN_SUNUCU_ADRESI);
  kurulumSifresi = ayarlar.getString("appass", VARSAYILAN_KURULUM_SIFRESI);
  ayarlar.end();

  sunucuParametresi.setValue(sunucuAdresi.c_str(), 128);

  if (kurulumSifresi == VARSAYILAN_KURULUM_SIFRESI) {
    Serial.println("[UYARI] Kurulum agi varsayilan sifreyi kullaniyor. Kurulum sayfasindan degistirin.");
  }
}

void wifiManagerHazirla() {
  WiFi.mode(WIFI_STA);

  wifiManager.setTitle("Kart Okuyucu Kurulumu");
  wifiManager.addParameter(&sunucuParametresi);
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

// Kurulum ağı açıldığında iki LED birlikte yanar
void kurulumModunaGirildi(WiFiManager* wm) {
  Serial.print("[KURULUM] Kurulum agi acildi: ");
  Serial.println(KURULUM_AG_ADI);
  Serial.print("[KURULUM] Telefonla baglanip tarayicida acin: ");
  Serial.println(WiFi.softAPIP());
  digitalWrite(LED_YESIL_PIN, HIGH);
  digitalWrite(LED_KIRMIZI_PIN, HIGH);
}

// Kurulum sayfasında girilen sunucu adresini ve kurulum şifresini kaydeder
void portalAyarlariniKaydet() {
  String yeniSunucu = String(sunucuParametresi.getValue());
  yeniSunucu.trim();
  String yeniSifre = String(kurulumSifresiParametresi.getValue());
  yeniSifre.trim();

  ayarlar.begin("kartokuyucu", false);

  if (yeniSunucu.startsWith("http") && yeniSunucu != sunucuAdresi) {
    sunucuAdresi = yeniSunucu;
    ayarlar.putString("server", sunucuAdresi);
    Serial.print("[KURULUM] Yeni sunucu adresi kaydedildi: ");
    Serial.println(sunucuAdresi);
  }

  if (yeniSifre.length() >= 8 && yeniSifre != kurulumSifresi) {
    kurulumSifresi = yeniSifre;
    ayarlar.putString("appass", kurulumSifresi);
    Serial.println("[KURULUM] Kurulum agi sifresi degistirildi.");
  } else if (yeniSifre.length() > 0 && yeniSifre.length() < 8) {
    Serial.println("[KURULUM] Kurulum sifresi en az 8 karakter olmali; degistirilmedi.");
  }

  ayarlar.end();
  kurulumSifresiParametresi.setValue("", 64);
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

      Serial.print("[NETWORK] Baglanti basarili. Ag: ");
      Serial.println(WiFi.SSID());
      return;
    }
    delay(10);
  }
}

void ledleriKapat() {
  digitalWrite(LED_YESIL_PIN, LOW);
  digitalWrite(LED_KIRMIZI_PIN, LOW);
}
