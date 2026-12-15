# Kart Okuyucu Geçiş Kontrol Sistemi

ESP32 + RC522 RFID okuyucu, .NET 10 Web API ve tarayıcı tabanlı yönetim panelinden oluşan geçiş kontrol sistemi.

```
[RFID kart] → ESP32 (RC522) ── HTTP ──> .NET API ──> SQLite
                  ↑                         │
           yeşil/kırmızı LED                ├─> Yönetim paneli (tarayıcı)
                                            └─> Telegram bildirimleri
```

## Özellikler

- **Geçiş kontrolü:** Kart okutulunca sunucu kuralları sırayla uygular ve ESP32'ye onay/ret döner.
  - Kayıtsız kart → *Yetkisiz Kart*
  - Pasife alınmış kart (kayıp, çalıntı) → *Pasif Kart*
  - Son geçerlilik günü geçmiş kart (misafir) → *Süresi Dolmuş*
  - Tatil günü → *Tatil Günü*
  - Mesai saatleri dışı (varsayılan 10:00–04:00) → *Mesai Dışı*
- **Yönetim paneli:**
  - *Kayıtlar:* Geçiş logları, günlük özet, filtreler, CSV dışa aktarma.
  - *Denetim:* Kullanıcı ekleme ve düzenleme, aktif/pasif durumu, geçerlilik tarihi. Okutulan kayıtsız kartlar otomatik olarak forma düşer.
  - *Puantaj:* Kişi bazında giriş/çıkış, süre, geç kalma raporu ve CSV dışa aktarma.
  - *Ayarlar:* Tatil günleri, Telegram bildirim durumu.
- **Telegram bildirimleri:** Reddedilen geçişlerde mesaj gönderilir; aynı kart için tekrar eden mesajlar sınırlanır.
- **Güvenlik:** Panel şifresi sunucuda PBKDF2 özeti olarak saklanır, yönetim API'si token gerektirir, giriş denemeleri sınırlıdır.
- **Otomatik yedek:** Her gece 03:00'te tutarlı veritabanı yedeği alınır, en yeni 30 yedek saklanır.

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

Gerekli kütüphaneler (Arduino IDE → Kütüphane Yöneticisi): `MFRC522`, `ArduinoJson`, `WiFiManager` (tzapu)

`cardReader/ESP-32/main.ino` dosyasını Arduino IDE ile yükle. Wi-Fi adı, şifresi ve sunucu adresi kodda yazılı değil; cihazın kurulum sayfasından girilir:

1. Cihaz kayıtlı bir ağa bağlanamazsa **KartOkuyucu-Kurulum** adında kendi Wi-Fi ağını açar. Bu sırada iki LED birlikte yanar.
2. Telefonla bu ağa bağlan. Varsayılan şifre `kartokuyucu`'dur. Kurulum sayfası kendiliğinden açılmazsa tarayıcıda `192.168.4.1` adresine git.
3. *Configure WiFi* sayfasında ağı seç, şifresini gir. **Sunucu adresi** alanına bilgisayarın adresini yaz (ör. `http://192.168.1.10:5000/api/access`). **Kurulum ağı şifresini** de burada değiştir.
4. Kaydet. Cihaz yeni ağa bağlanır; ayarlar elektrik kesilse de silinmez.

Ağ ya da sunucu adresi değiştiğinde kartın üzerindeki **BOOT** butonunu 3 saniye basılı tut; kurulum sayfası yeniden açılır. Sayfa 3 dakika kullanılmazsa cihaz yeniden başlar ve kayıtlı ağa tekrar bağlanmayı dener.

| RC522 | ESP32 |
|---|---|
| SDA (SS) | GPIO 5 |
| RST | GPIO 22 |
| SCK / MOSI / MISO | GPIO 18 / 23 / 19 (varsayılan SPI) |
| Yeşil LED | GPIO 26 |
| Kırmızı LED | GPIO 27 |

### Testler

```bash
dotnet test cardReader.Tests
```

## Ayarlar

Tüm ayarlar `cardReader/Web-API/appsettings.json` dosyasındadır.

| Bölüm | Anahtar | Varsayılan | Açıklama |
|---|---|---|---|
| Access | WorkStart / WorkEnd | 10:00:00 / 04:00:00 | Mesai aralığı. Başlangıç bitişten büyükse gece yarısını aşar |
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
├── ESP-32/main.ino             ESP32 firmware'i
├── Web-API/Program.cs          Uygulama girişi: modülleri bağlar
├── Features/                   Her özellik kendi klasöründe
│   ├── Access/                 Kart okutma uç noktası, kural zinciri, olaylar
│   │   ├── Rules/              Geçiş kuralları (IAccessRule)
│   │   └── Events/             Karar olayları ve dağıtıcı (IAccessEventHandler)
│   ├── Users/                  Kullanıcı yönetimi
│   ├── Logs/                   Geçiş logları
│   ├── Holidays/               Tatil günleri ve tatil kuralı
│   ├── Reports/                Puantaj raporu
│   ├── Notifications/          Telegram bildirimleri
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

**Yeni panel sayfası:** `wwwroot/js/shell.js` içindeki `PAGES` listesine bir satır ekle; sayfa kodunda `renderShell('sayfa.html')` ve `initAuth(...)` çağır.

## API

| Yöntem | Yol | Giriş | Açıklama |
|---|---|---|---|
| POST | `/api/access` | Hayır | ESP32: `{ "CardUID": "..." }` → `{ "granted": bool, "message": "..." }` |
| POST | `/api/auth/login` | Hayır | `{ "pin": "..." }` → `{ "token": "..." }` |
| POST | `/api/auth/change-pin` | Evet | Şifre değiştirir, diğer oturumları kapatır |
| GET | `/api/logs` | Evet | Geçiş logları |
| POST | `/api/logs/clear` | Evet | Tüm logları siler |
| GET/POST | `/api/users` | Evet | Kullanıcı listesi / ekleme |
| PUT/DELETE | `/api/users/{uid}` | Evet | Kullanıcı güncelleme / silme |
| GET/POST | `/api/holidays` | Evet | Tatil günleri |
| DELETE | `/api/holidays/{yyyy-MM-dd}` | Evet | Tatil günü silme |
| GET | `/api/reports/attendance?from=&to=` | Evet | Puantaj raporu |
| GET | `/api/notifications/status` | Evet | Telegram durumu |
| POST | `/api/notifications/test` | Evet | Deneme mesajı gönderir |

Giriş gerektiren isteklerde `Authorization: Bearer <token>` başlığı gönderilir.
