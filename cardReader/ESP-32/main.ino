#include <WiFi.h>
#include <HTTPClient.h>
#include <ArduinoJson.h>
#include <SPI.h>
#include <MFRC522.h>

// Ağ ve Sunucu Bağlantı Parametreleri
const char* WIFI_SSID = "esp32testing";
const char* WIFI_PASSWORD = "12345678";
const char* SERVER_URL = "http://192.168.137.1:5000/api/access";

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

  // Ağ Bağlantı Süreci
  WiFi.begin(WIFI_SSID, WIFI_PASSWORD);
  Serial.print("[NETWORK] Wi-Fi agina baglaniliyor...");

  while (WiFi.status() != WL_CONNECTED) {
    delay(500);
    Serial.print(".");
  }

  Serial.println("\n[NETWORK] Baglanti basarili.");
  Serial.println("[SYSTEM] Istemci hazir. Lutfen bir kart okutun...");
}

void loop() {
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
  http.begin(SERVER_URL);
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