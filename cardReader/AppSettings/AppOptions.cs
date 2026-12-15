namespace CardReaderAPI.AppSettings
{
    // Geçiş kuralları ayarları (appsettings.json -> "Access")
    // Varsayılanlar önceki sabit değerlerle aynıdır: 10:00 - 04:00 (gece yarısını aşan aralık)
    public sealed class AccessOptions
    {
        public const string SectionName = "Access";

        public TimeSpan WorkStart { get; set; } = new TimeSpan(10, 0, 0);
        public TimeSpan WorkEnd { get; set; } = new TimeSpan(4, 0, 0);

        // Aynı yönde art arda geçişi engeller (giriş okuyucusunda iki giriş, çıkışta iki çıkış).
        // Yalnızca yönü Giriş veya Çıkış olarak tanımlanmış cihazlarda çalışır.
        public bool AntiPassback { get; set; }

        // Son geçişten bu kadar saat sonra anti-passback sıfırlanır (çıkış okutmayı unutanlar için)
        public int AntiPassbackResetHours { get; set; } = 12;
    }

    // Otomatik yedekleme ayarları (appsettings.json -> "Backup")
    public sealed class BackupOptions
    {
        public const string SectionName = "Backup";

        public string Folder { get; set; } = "Backups";
        public TimeSpan RunAt { get; set; } = new TimeSpan(3, 0, 0);

        // Klasörde tutulacak en fazla yedek sayısı. 0 veya altı: hiçbirini silme.
        public int RetentionCount { get; set; } = 30;
    }

    // Yönetim paneli girişi ayarları (appsettings.json -> "Auth")
    public sealed class AuthOptions
    {
        public const string SectionName = "Auth";

        // Veritabanında henüz şifre yoksa ilk açılışta kullanılacak şifre (eski paneldeki varsayılanla aynı)
        public string InitialPin { get; set; } = "1234";
        public int TokenLifetimeHours { get; set; } = 12;
        public int LoginAttemptsPerMinute { get; set; } = 10;
        public int MinPinLength { get; set; } = 4;
    }

    // Kart okuyucu cihazlar (appsettings.json -> "Devices")
    public sealed class DevicesOptions
    {
        public const string SectionName = "Devices";

        // true: anahtarsız (eski firmware) istekler reddedilir. Tüm cihazlara anahtar girildikten sonra açılmalı.
        public bool RequireKey { get; set; }

        // true: cihazlar sunucuya ulaşamadığında kullanmak üzere yetkili kart listesini indirebilir
        public bool OfflineWhitelist { get; set; } = true;

        // Bundan eski çevrimdışı kayıtlar kabul edilmez
        public int OfflineMaxAgeHours { get; set; } = 72;
    }

    // Telegram bildirimleri (appsettings.json -> "Telegram")
    public sealed class TelegramOptions
    {
        public const string SectionName = "Telegram";

        public bool Enabled { get; set; }
        public string BotToken { get; set; } = string.Empty;
        public string ChatId { get; set; } = string.Empty;
        public bool NotifyOnDenied { get; set; } = true;
        public bool NotifyOnGranted { get; set; }

        // Aynı kart ve aynı neden için bu süre içinde tekrar mesaj atılmaz (spam önleme)
        public int ThrottleMinutes { get; set; } = 5;

        public string ApiBaseUrl { get; set; } = "https://api.telegram.org";
    }

    // Puantaj raporu (appsettings.json -> "Attendance")
    public sealed class AttendanceOptions
    {
        public const string SectionName = "Attendance";

        // Mesai başlangıcından sonra bu kadar dakikaya kadar gelenler geç sayılmaz
        public int LateToleranceMinutes { get; set; } = 15;
    }
}
