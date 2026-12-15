namespace CardReaderAPI.AppSettings
{
    // Geçiş kuralları ayarları (appsettings.json -> "Access")
    // Varsayılanlar önceki sabit değerlerle aynıdır: 10:00 - 04:00 (gece yarısını aşan aralık)
    public sealed class AccessOptions
    {
        public const string SectionName = "Access";

        public TimeSpan WorkStart { get; set; } = new TimeSpan(10, 0, 0);
        public TimeSpan WorkEnd { get; set; } = new TimeSpan(4, 0, 0);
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
