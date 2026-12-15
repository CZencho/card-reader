# Kart Okuyucu Geçiş Kontrol Sistemi

ESP32 + RC522 RFID okuyucu, .NET 10 Web API ve tarayıcı tabanlı yönetim panelinden oluşan geçiş kontrol sistemi.

```
[RFID kart] → ESP32 (RC522) ── HTTP + cihaz anahtarı ──> .NET API ──> SQLite
                  ↑      ↑                                   │
     LED, buzzer, LCD    └── çevrimdışı kart listesi         ├─> Yönetim paneli (canlı akış)
                                                             └─> Telegram bildirimleri
```

## Özellikler

- **Geçiş kontrolü:** Kart okutulunca sunucu kuralları sırayla uygular ve ESP32'ye onay/ret döner.
  - Kayıtsız kart → *Yetkisiz Kart*
  - Pasife alınmış kart (kayıp, çalıntı) → *Pasif Kart*
  - Son geçerlilik günü geçmiş kart (misafir) → *Süresi Dolmuş*
  - Grubun izin vermediği kapı → *Kapı Yetkisi Yok*
  - Tatil günü → *Tatil Günü*
  - Mesai saatleri dışı (grup varsa grubun saat ve günleri, yoksa genel 10:00–04:00) → *Mesai Dışı*
  - Anti-passback açıksa aynı yönde art arda geçiş → *Zaten İçeride* / *Zaten Dışarıda*
- **Cihazlar ve kapılar:** Her okuyucu panelden tanımlanır ve kendi anahtarını alır. Cihazlara kapı adı ve yön (giriş / çıkış / ikisi) verilir; ayrı giriş ve çıkış okuyucusu kullanılabilir.
- **Gruplar:** Gruba özel mesai saatleri, çalışma günleri ve girilebilecek kapılar.
- **Çevrimdışı mod:** Sunucuya ulaşılamazsa cihaz son indirdiği yetkili kart listesine göre karar verir; kararlar bağlantı gelince sunucuya gönderilir.
- **Yönetim paneli:**
  - *Kayıtlar:* Sunucu tarafında sayfalanan geçiş logları, günlük özet, filtreler, CSV. Yeni geçişler canlı akışla anında görünür.
  - *Denetim:* Kullanıcı ekleme ve düzenleme, aktif/pasif durumu, geçerlilik tarihi, grup, fotoğraf. Okutulan kayıtsız kartlar canlı olarak forma düşer.
  - *Puantaj:* Kişi bazında giriş/çıkış, süre, geç kalma raporu, CSV ve şu an içeride olanlar.
  - *Gruplar:* Grup saatleri, günleri ve kapı izinleri.
  - *Cihazlar:* Okuyucular, kapı adları, yönler, cihaz anahtarları ve bağlantı durumu.
  - *Ayarlar:* Tatil günleri, Telegram durumu, yedek alma/indirme/geri yükleme, işlem geçmişi.
- **Telegram bildirimleri:** Reddedilen geçişlerde mesaj gönderilir; aynı kart için tekrar eden mesajlar sınırlanır.
- **Güvenlik:** Panel şifresi sunucuda PBKDF2 özeti olarak saklanır, yönetim API'si token gerektirir, giriş denemeleri sınırlıdır.
- **Otomatik yedek:** Her gece 03:00'te tutarlı veritabanı yedeği alınır, en yeni 30 yedek saklanır. Panelden elle yedek alınabilir ve geri yüklenebilir.
- **İşlem geçmişi:** Panel girişleri, hatalı şifre denemeleri ve tüm yönetim işlemleri kaydedilir.

## Kurulum

### Sunucu

Gereksinim: [.NET 10 SDK](https://dotnet.microsoft.com/download)

```bash
dotnet run --project cardReader
```

Sunucu `http://0.0.0.0:5000` adresinde açılır. Panel: `http://localhost:5000`. İlk giriş şifresi **1234**'tür; panelden değiştirilmesi önerilir.

Yayınlamak için:

```bash
dotnet publish cardReader -c Release -o publish
```

### ESP32

Firmware `cardReader/ESP-32/KartOkuyucu/` klasöründedir. Arduino IDE'de `KartOkuyucu.ino` dosyasını aç; aynı klasördeki diğer dosyalar sekme olarak açılır.

| Dosya | İçerik |
|---|---|
| `Ayarlar.h` | Pinler, süreler, isteğe bağlı donanım (buzzer, LCD) |
| `Geribildirim.h` | LED, buzzer, ekran |
| `KurulumPortali.h` | Wi-Fi kurulum sayfası ve kalıcı ayarlar |
| `SunucuIstemcisi.h` | Sunucuya kart doğrulatma |
| `CevrimdisiMod.h` | Çevrimdışı kart listesi ve bekleyen kayıtlar |

Gerekli kütüphaneler (Kütüphane Yöneticisi): `MFRC522`, `ArduinoJson`, `WiFiManager` (tzapu). LCD kullanılacaksa `LiquidCrystal I2C` (Frank de Brabander).

**Bağlantılar**

| Parça | ESP32 |
|---|---|
| RC522 SDA (SS) / RST | GPIO 5 / GPIO 22 |
| RC522 SCK / MOSI / MISO | GPIO 18 / 23 / 19 |
| Yeşil LED / Kırmızı LED | GPIO 26 / GPIO 27 |
| Aktif buzzer (+) | GPIO 25 |
| I2C LCD SDA / SCL (isteğe bağlı) | GPIO 21 / GPIO 32 |

Buzzer veya LCD yoksa `Ayarlar.h` içinde `BUZZER_VAR` / `EKRAN_VAR` değerini `0` yap.

**İlk kurulum**

1. Panelde *Cihazlar* sayfasından cihazı ekle; gösterilen **cihaz anahtarını** kopyala.
2. Cihaz kayıtlı bir ağa bağlanamazsa **KartOkuyucu-Kurulum** adında kendi Wi-Fi ağını açar. Bu sırada iki LED birlikte yanar.
3. Telefonla bu ağa bağlan. Varsayılan şifre `kartokuyucu`'dur. Kurulum sayfası kendiliğinden açılmazsa tarayıcıda `192.168.4.1` adresine git.
4. *Configure WiFi* sayfasında ağı seç, şifresini gir. **Sunucu adresi** (ör. `http://192.168.1.10:5000/api/access`), **cihaz anahtarı** ve yeni **kurulum ağı şifresi** alanlarını doldur.
5. Kaydet. Cihaz yeni ağa bağlanır; ayarlar elektrik kesilse de silinmez.

Ayarları sonradan değiştirmek için kartın üzerindeki **BOOT** butonunu 3 saniye basılı tut. Sayfa 3 dakika kullanılmazsa cihaz yeniden başlar ve kayıtlı ağa tekrar bağlanmayı dener.

**Çevrimdışı mod:** Cihaz 5 dakikada bir sunucudan yetkili kart listesini indirir ve kalıcı hafızaya yazar. Sunucuya ulaşamazsa bu listeye göre karar verir (mesai saati ve tatil kuralları uygulanmaz). Bu kararlar en fazla 50 kayıt olarak bellekte tutulur ve bağlantı gelince *Çevrimdışı Onay / Ret* olarak loglara eklenir. Cihaz yeniden başlarsa gönderilmemiş kayıtlar kaybolur. Çevrimdışı mod cihaz anahtarı gerektirir.

### Testler

```bash
dotnet test cardReader.Tests
```

## Ayarlar

Tüm ayarlar `cardReader/Web-API/appsettings.json` dosyasındadır.

| Bölüm | Anahtar | Varsayılan | Açıklama |
|---|---|---|---|
| Access | WorkStart / WorkEnd | 10:00:00 / 04:00:00 | Genel mesai aralığı (grubu olmayanlar). Başlangıç bitişten büyükse gece yarısını aşar |
| Access | AntiPassback | false | Aynı yönde art arda geçişi engeller (yalnızca yönü Giriş/Çıkış olan cihazlarda) |
| Access | AntiPassbackResetHours | 12 | Son geçişten bu kadar saat sonra anti-passback sıfırlanır |
| Devices | RequireKey | false | `true`: anahtarsız (eski firmware) istekler reddedilir. Tüm cihazlara anahtar girildikten sonra açılmalı |
| Devices | OfflineWhitelist | true | Cihazların çevrimdışı kart listesi indirmesine izin verir |
| Devices | OfflineMaxAgeHours | 72 | Bundan eski çevrimdışı kayıtlar kabul edilmez |
| Attendance | LateToleranceMinutes | 15 | Mesai başlangıcından sonra geç sayılmayan süre |
| Backup | Folder / RunAt / RetentionCount | Backups / 03:00:00 / 30 | Yedek klasörü, saati ve tutulacak yedek sayısı |
| Auth | InitialPin | 1234 | Veritabanında şifre yokken kullanılan ilk şifre |
| Auth | TokenLifetimeHours | 12 | Panel oturum süresi |
| Auth | LoginAttemptsPerMinute | 10 | IP başına giriş denemesi sınırı |
| Telegram | Enabled / BotToken / ChatId | false / boş / boş | Bildirimleri açmak için üçü de dolu olmalı |
| Telegram | NotifyOnDenied / NotifyOnGranted | true / false | Hangi geçişlerde mesaj atılacağı |
| Telegram | ThrottleMinutes | 5 | Aynı kart ve neden için tekrar mesaj aralığı |

### Telegram kurulumu

1. Telegram'da [@BotFather](https://t.me/BotFather) ile yeni bir bot oluştur ve token'ı al.
2. Bota bir mesaj gönder, sonra `https://api.telegram.org/bot<TOKEN>/getUpdates` adresinden `chat.id` değerini bul.
3. `appsettings.json` içinde `Telegram:Enabled` değerini `true` yap; `BotToken` ve `ChatId` alanlarını doldur.
4. Sunucuyu yeniden başlat ve panelde *Ayarlar → Deneme Mesajı Gönder* ile dene.

> Bot token'ını herkese açık bir depoya gönderme. Gerçek değerleri `appsettings.Development.json` dosyasına ya da ortam değişkenlerine (`Telegram__BotToken`) koyabilirsin.

## Proje yapısı

```
cardReader/
├── ESP-32/KartOkuyucu/         ESP32 firmware'i (sketch klasörü)
├── Web-API/Program.cs          Uygulama girişi: modülleri bağlar
├── Features/                   Her özellik kendi klasöründe
│   ├── Access/                 Cihaz uç noktaları, kural zinciri, olaylar, çevrimdışı liste
│   │   ├── Rules/              Geçiş kuralları (IAccessRule)
│   │   └── Events/             Karar olayları ve dağıtıcı (IAccessEventHandler)
│   ├── Devices/                Cihazlar, anahtarlar, kapı ve yön
│   ├── Groups/                 Gruplar ve kapı izni kuralı
│   ├── Users/                  Kullanıcı yönetimi
│   ├── Photos/                 Kullanıcı fotoğrafları (veritabanında)
│   ├── Logs/                   Geçiş logları, sayfalı sorgu, özet
│   ├── Live/                   Canlı akış (Server-Sent Events)
│   ├── Holidays/               Tatil günleri ve tatil kuralı
│   ├── Reports/                Puantaj raporu, şu an içeride
│   ├── Notifications/          Telegram bildirimleri
│   ├── Backups/                Panelden yedek alma ve geri yükleme
│   ├── Audit/                  İşlem geçmişi ve .Audited(...) filtresi
│   └── Auth/                   Panel girişi
├── Infrastructure/             Veritabanı, şema, yedekleme
├── AppSettings/                appsettings.json bölümlerinin sınıfları
└── wwwroot/                    Yönetim paneli
    ├── css/common.css          Ortak stiller
    └── js/                     Ortak modüller (api, auth, shell, ...) ve sayfa kodları (pages/)
cardReader.Tests/               xUnit entegrasyon testleri
```

### Genişletme

**Yeni bir geçiş kuralı:** `IAccessRule` uygulayan bir sınıf yaz ve modülünde kaydet. Ret nedeni loga ve ESP32'ye gider; firmware'in değişmesi gerekmez.

```csharp
public sealed class WeekendRule : IAccessRule
{
    public int Order => 180;

    public RuleResult Evaluate(AccessContext context) =>
        context.LocalNow.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday
            ? RuleResult.Deny("Hafta Sonu")
            : RuleResult.Pass;
}

// AccessModule.AddAccessFeature içinde:
services.AddSingleton<IAccessRule, WeekendRule>();
```

**Geçişlere tepki veren yeni bir özellik** (e-posta, webhook, kapı zili vb.): `IAccessEventHandler` uygula ve `AddSingleton<IAccessEventHandler, ...>()` ile kaydet. Olaylar arka planda işlenir; ESP32'nin cevabını geciktirmez.

**Bir işlemi işlem geçmişine yazdırmak:** uç noktaya `.Audited("İşlemin adı")` ekle. Şifre gibi gizli alanlar içeren isteklerde `.Audited("...", includeBody: false)` kullan.

**Yeni panel sayfası:** `wwwroot/js/shell.js` içindeki `PAGES` listesine bir satır ekle; sayfa kodunda `renderShell('sayfa.html')` ve `initAuth(...)` çağır. Canlı olaylar için `subscribeLive(...)` (`js/live.js`) kullanılabilir.

## API

Cihaz uç noktaları (`X-Device-Key` başlığı ile):

| Yöntem | Yol | Açıklama |
|---|---|---|
| POST | `/api/access` | `{ "CardUID": "..." }` → `{ "granted": bool, "message": "...", "userName": "..." }`. `RequireKey` kapalıyken anahtarsız da çalışır |
| GET | `/api/device/whitelist` | Çevrimdışı mod için yetkili kartlar (her satırda bir UID) |
| POST | `/api/device/offline-logs` | `[{ "cardUid", "granted", "ageSeconds" }]` çevrimdışı kararlar |

Panel uç noktaları (`Authorization: Bearer <token>` ile, giriş hariç):

| Yöntem | Yol | Açıklama |
|---|---|---|
| POST | `/api/auth/login` | `{ "pin": "..." }` → `{ "token": "..." }` |
| POST | `/api/auth/change-pin` | Şifre değiştirir, diğer oturumları kapatır |
| GET | `/api/logs/query?page=&pageSize=&search=&status=&from=&to=&cardUid=&all=` | Sayfalı log sorgusu |
| GET | `/api/logs/stats` | Toplam, bugün onay/ret |
| GET | `/api/logs` | Tüm loglar (geriye dönük uyumluluk) |
| POST | `/api/logs/clear` | Tüm logları siler |
| GET | `/api/live` | Canlı akış (Server-Sent Events) |
| GET/POST | `/api/users` | Kullanıcı listesi / ekleme |
| PUT/DELETE | `/api/users/{uid}` | Kullanıcı güncelleme / silme |
| GET/PUT/DELETE | `/api/users/{uid}/photo` | Fotoğraf (PUT gövdesi: ham JPEG/PNG/WEBP, en fazla 2 MB) |
| GET/POST, PUT/DELETE | `/api/groups`, `/api/groups/{id}` | Gruplar |
| GET/POST, PUT/DELETE | `/api/devices`, `/api/devices/{id}` | Cihazlar |
| POST | `/api/devices/{id}/regenerate-key` | Yeni cihaz anahtarı |
| GET/POST, DELETE | `/api/holidays`, `/api/holidays/{yyyy-MM-dd}` | Tatil günleri |
| GET | `/api/reports/attendance?from=&to=` | Puantaj raporu |
| GET | `/api/reports/present` | Şu an içeride olanlar |
| GET/POST | `/api/backups` | Yedek listesi / elle yedek |
| GET | `/api/backups/{name}` | Yedeği indir |
| POST | `/api/backups/{name}/restore` | Yedeği geri yükle |
| GET | `/api/audit?page=&pageSize=` | İşlem geçmişi |
| GET | `/api/notifications/status` | Telegram durumu |
| POST | `/api/notifications/test` | Deneme mesajı gönderir |
