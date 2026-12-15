// Donanım pinleri, süreler ve isteğe bağlı donanım seçenekleri.
// Kendi devrene göre yalnızca bu dosyayı düzenlemen yeterli.
#pragma once

// --- İsteğe bağlı donanım (1 = var, 0 = yok) ---
// (#ifndef: otomatik derlemede -DEKRAN_VAR=1 gibi dışarıdan da verilebilsin diye)
#ifndef BUZZER_VAR
#define BUZZER_VAR 1   // Aktif buzzer (kendi osilatörü olan, HIGH verince öten tip)
#endif
#ifndef EKRAN_VAR
#define EKRAN_VAR 0    // 16x2 I2C LCD ekran. 1 yaparsan "LiquidCrystal I2C" kütüphanesi gerekir.
#endif

// --- RFID-RC522 (SPI: SCK 18, MOSI 23, MISO 19) ---
#define RST_PIN 22
#define SS_PIN 5

// --- Çıkışlar ---
const int LED_YESIL_PIN = 26;
const int LED_KIRMIZI_PIN = 27;
const int BUZZER_PIN = 25;

// --- I2C ekran (RST pini 22'yi kullandığı için SCL 32'ye alındı) ---
const int EKRAN_SDA_PIN = 21;
const int EKRAN_SCL_PIN = 32;
const int EKRAN_ADRESI = 0x27;   // Bazı modüllerde 0x3F

// --- Kurulum sayfası ---
const char* KURULUM_AG_ADI = "KartOkuyucu-Kurulum";
const char* VARSAYILAN_KURULUM_SIFRESI = "kartokuyucu";   // İlk kurulumda değiştirilmesi önerilir (en az 8 karakter)
const char* VARSAYILAN_SUNUCU_ADRESI = "http://192.168.137.1:5000/api/access";
const int KURULUM_BUTON_PIN = 0;                      // Kart üzerindeki BOOT butonu
const unsigned long KURULUM_BUTON_SURESI_MS = 3000;   // Bu süre basılı tutulursa kurulum sayfası açılır
const unsigned long KURULUM_ZAMAN_ASIMI_SN = 180;     // Kurulum sayfası bu süre kullanılmazsa cihaz yeniden başlar

// --- Sunucu ve çevrimdışı mod ---
const int SUNUCU_ZAMAN_ASIMI_MS = 3000;                     // Bu sürede cevap gelmezse çevrimdışı karar verilir
const unsigned long BEYAZ_LISTE_YENILEME_MS = 5UL * 60 * 1000; // Yetkili kart listesi 5 dakikada bir güncellenir
const unsigned long KUYRUK_GONDERME_MS = 30UL * 1000;        // Çevrimdışı kayıtlar 30 saniyede bir gönderilmeye çalışılır
const int CEVRIMDISI_KUYRUK_BOYUTU = 100;                    // Kalıcı hafızada tutulan en fazla çevrimdışı kayıt

// --- Sonuç gösterimi ---
const unsigned long SONUC_GOSTERME_MS = 2000;   // LED (ve ileride kapı kilidi) açık kalma süresi
