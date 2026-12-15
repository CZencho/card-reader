# Değişiklikler

Bu güncelleme sunucu ve paneli kapsar. **ESP32 firmware'i değişmedi.** Cihazın kullandığı `POST /api/access` adresi, `{ "CardUID": "..." }` isteği, `{ "granted": ..., "message": ... }` cevabı ve 5000 portu aynı.

## İlk çalıştırmadan önce bilmen gerekenler

1. **Panel şifresi artık sunucuda tutuluyor.** Eski şifre tarayıcıda (`localStorage`) durduğu için taşınamadı. İlk girişte varsayılan **1234** ile gir, ardından "Şifre Değiştir"den yenisini belirle.
2. **Tarayıcıda Ctrl+F5 yap.** Eski sayfa önbellekte kaldıysa saatler 3 saat kaymış görünebilir.
3. **`bin/`, `obj/` ve `publish/` klasörleri arşive eklenmedi.** Eski `publish` klasöründe eski panel vardı. Yeniden yayınlamak için: `dotnet publish cardReader -c Release -o publish`
4. **Yedek klasöründe en yeni 30 yedek tutulur**, daha eskileri silinir. Bunu `Backup:RetentionCount` ile değiştirebilirsin (`0` = hiçbirini silme).

## Çalıştırma ve test

```bash
dotnet run --project cardReader
dotnet test cardReader.Tests
```

Testler her seferinde geçici bir veritabanı kullanır; gerçek `CardReaderDb.sqlite` dosyasına dokunmaz.

## Yeni klasör yapısı

```
cardReader/
├── Web-API/Program.cs            Uygulamayı ayağa kaldırır, modülleri bağlar
├── Features/
│   ├── Access/                   Kart okutma (ESP32 uç noktası) ve kural zinciri
│   │   └── Rules/                Her kural ayrı bir sınıf
│   ├── Users/                    Kullanıcı ekleme/listeleme/güncelleme/silme
│   ├── Logs/                     Geçiş logları
│   └── Auth/                     Panel girişi ve şifre değiştirme
├── Infrastructure/               Veritabanı bağlantısı, tablo kurulumu, ayarlar, yedekleme
├── AppSettings/                  appsettings.json bölümlerinin karşılığı olan sınıflar
└── wwwroot/js/                   Panelin ortak JavaScript modülleri
    └── pages/                    Her sayfaya özel kod (logs.js, users.js)
```

## Ne değişti

**Davranışı değiştirmeyenler**
- `Program.cs` özellik modüllerine bölündü. SQL sorguları aynı; sadece repository sınıflarına taşındı.
- Geçiş kararı bir kural zinciri olarak çalışıyor: önce `CardRegisteredRule` ("Yetkisiz Kart"), sonra `WorkingHoursRule` ("Mesai Dışı"). Mesajlar ve sıralama eskisiyle aynı.
- Mesai saatleri `appsettings.json` → `Access` bölümüne taşındı. Varsayılanlar eskisiyle aynı: 10:00–04:00.
- Panelin iki sayfasında tekrar eden kod (giriş, şifre, kullanıcı penceresi, CSV, tarih biçimi) ortak modüllere alındı. Görünüm değişmedi.

**Bilerek değiştirilenler (hata düzeltmeleri)**
- **Yönetim API'si kilitlendi.** `/api/users` ve `/api/logs` uç noktaları giriş yapılmadan kullanılamıyor (401). `/api/access` cihaz için açık kaldı.
- **Şifre sunucuda tuzlu PBKDF2 özeti olarak saklanıyor.** Giriş denemeleri IP başına dakikada 10 ile sınırlı. Şifre değişince diğer tarayıcılardaki oturumlar kapanıyor.
- **Log nedeni karar anında kaydediliyor.** Kullanıcı sonradan silinse de bir "Mesai Dışı" kaydı "Yetkisiz Kart"a dönüşmüyor. Kart başka birine verilirse eski kayıtlar yeni sahibin adıyla görünmüyor. Bunun için `AccessLogs` tablosuna `Reason` ve `UserId` sütunları ekleniyor; mevcut kayıtlar silinmiyor, eski satırlar önceki hesaplamayla gösterilmeye devam ediyor.
- **Saatler UTC olarak gönderiliyor**, panel tarayıcının saat dilimine çeviriyor. Elle eklenen `+3` kaldırıldı.
- **XSS açığı kapatıldı.** İsimler artık HTML olarak çalıştırılmıyor, düz metin olarak gösteriliyor.
- **Yedekleme `VACUUM INTO` ile yapılıyor.** Açık veritabanında bile tutarlı bir kopya alınıyor.
- **`appsettings.json` gerçekten okunuyor.** Dosya `Web-API/` klasöründe durduğu için önceden okunmuyor olabilirdi; artık açıkça yükleniyor. Okunamazsa da yine `CardReaderDb.sqlite` kullanılıyor.
- **Kart UID'si boş olan istekler 400 alıyor** ve loga yazılmıyor.
- **`DELETE /api/users/{uid}` eklendi.** Eski `POST /api/users/delete` de çalışmaya devam ediyor.
- **Takvim kütüphanesi yüklenemezse sayfa çökmüyor.** İnternet yokken tarih alanına GG/AA/YYYY elle yazılabiliyor.
- **Panelde sunucu hataları artık kullanıcıya gösteriliyor.** Örneğin "Güncellendi!" mesajı yalnızca güncelleme gerçekten başarılı olunca çıkıyor.

## Yeni bir geçiş kuralı eklemek

1. `Features/Access/Rules/` içine `IAccessRule` uygulayan bir sınıf yaz:

```csharp
public sealed class WeekendRule : IAccessRule
{
    public int Order => 300;   // Mevcut kurallardan sonra çalışır

    public RuleResult Evaluate(AccessContext context) =>
        context.LocalNow.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday
            ? RuleResult.Deny("Hafta Sonu")
            : RuleResult.Pass;
}
```

2. `Features/Access/AccessModule.cs` içinde kaydet:

```csharp
services.AddSingleton<IAccessRule, WeekendRule>();
```

Ret nedeni loga ve ESP32'ye `message` olarak gider; firmware'in değişmesi gerekmez.

## Ayarlar (`Web-API/appsettings.json`)

| Bölüm | Anahtar | Varsayılan | Açıklama |
|---|---|---|---|
| Access | WorkStart / WorkEnd | 10:00:00 / 04:00:00 | Başlangıç bitişten büyükse aralık gece yarısını aşar |
| Backup | Folder | Backups | Yedek klasörü |
| Backup | RunAt | 03:00:00 | Günlük yedek saati |
| Backup | RetentionCount | 30 | Tutulacak yedek sayısı |
| Auth | InitialPin | 1234 | Yalnızca veritabanında şifre yokken kullanılır |
| Auth | TokenLifetimeHours | 12 | Panel oturum süresi |
| Auth | LoginAttemptsPerMinute | 10 | IP başına giriş denemesi sınırı |

## Şifreyi unutursan

Veritabanındaki `Settings` tablosundan `AdminPinHash` satırını sil ve uygulamayı yeniden başlat. Şifre `InitialPin` değerine (1234) döner.
