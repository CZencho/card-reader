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

        // Grubu olmayan kullanıcıların çalışma günleri (1 = Pazartesi ... 7 = Pazar), devamsızlık hesabı için
        public string WorkDays { get; set; } = "1,2,3,4,5";

        public int[] WorkDayNumbers => WorkDays
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(d => int.TryParse(d, out var n) ? n : 0)
            .Where(n => n is >= 1 and <= 7)
            .ToArray();
    }

    // E-posta (appsettings.json -> "Email"). Aylık puantaj raporu Excel eki olarak gönderilir.
    public sealed class EmailOptions
    {
        public const string SectionName = "Email";

        public bool Enabled { get; set; }
        public string Host { get; set; } = string.Empty;
        public int Port { get; set; } = 587;
        public bool UseSsl { get; set; } = true;
        public string Username { get; set; } = string.Empty;
        public string Password { get; set; } = string.Empty;
        public string From { get; set; } = string.Empty;

        // Alıcılar, virgülle ayrılmış
        public string To { get; set; } = string.Empty;

        // Her ayın bu gününde, bu saatten sonra bir önceki ayın raporu gönderilir
        public bool MonthlyReport { get; set; } = true;
        public int MonthlyReportDay { get; set; } = 1;
        public TimeSpan SendAt { get; set; } = new TimeSpan(8, 0, 0);

        public string[] Recipients => To
            .Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        public bool IsConfigured => Enabled && !string.IsNullOrWhiteSpace(Host) && !string.IsNullOrWhiteSpace(From) && Recipients.Length > 0;
    }
}
