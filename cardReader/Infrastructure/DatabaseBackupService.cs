using System.Text.RegularExpressions;
using CardReaderAPI.AppSettings;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Options;

namespace CardReaderAPI.Infrastructure
{
    // Arka planda veritabanını her gün belirlenen saatte (varsayılan 03:00) yedekler.
    // Açık veritabanında tutarlı kopya için dosya kopyalama yerine SQLite'ın VACUUM INTO komutu kullanılır.
    public sealed record BackupFileInfo(string Name, long SizeBytes, DateTime CreatedUtc);

    public sealed class DatabaseBackupService : BackgroundService
    {
        // Yalnızca bu servisin ürettiği dosya adları kabul edilir (klasör dışına çıkılamaz)
        private static readonly Regex BackupNamePattern = new(@"^backup_[0-9A-Za-z_\-]+\.db$", RegexOptions.CultureInvariant);

        private readonly SqliteConnectionFactory _db;
        private readonly DatabaseInitializer _initializer;
        private readonly BackupOptions _options;
        private readonly TimeProvider _time;
        private readonly ILogger<DatabaseBackupService> _logger;

        public DatabaseBackupService(
            SqliteConnectionFactory db,
            DatabaseInitializer initializer,
            IOptions<BackupOptions> options,
            TimeProvider time,
            ILogger<DatabaseBackupService> logger)
        {
            _db = db;
            _initializer = initializer;
            _options = options.Value;
            _time = time;
            _logger = logger;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                var now = _time.GetLocalNow();
                var nextRun = new DateTimeOffset(now.Date + _options.RunAt, now.Offset);
                if (now >= nextRun)
                {
                    nextRun = nextRun.AddDays(1);
                }

                try
                {
                    // İşlemciyi yormadan hedef saate kadar bekler
                    await Task.Delay(nextRun - now, stoppingToken);
                }
                catch (OperationCanceledException)
                {
                    return;
                }

                try
                {
                    BackupNow();
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "[HATA] Yedekleme başarısız: {Message}", ex.Message);
                }
            }
        }

        public List<BackupFileInfo> List()
        {
            if (!Directory.Exists(_options.Folder)) return new List<BackupFileInfo>();

            return new DirectoryInfo(_options.Folder)
                .GetFiles("backup_*.db")
                .Where(f => BackupNamePattern.IsMatch(f.Name))
                .OrderByDescending(f => f.Name, StringComparer.Ordinal)
                .Select(f => new BackupFileInfo(f.Name, f.Length, f.CreationTimeUtc))
                .ToList();
        }

        // Geçerli bir yedek adıysa tam yolunu döndürür
        public string? ResolvePath(string name)
        {
            if (!BackupNamePattern.IsMatch(name)) return null;
            var path = Path.GetFullPath(Path.Combine(_options.Folder, name));
            return File.Exists(path) ? path : null;
        }

        // Yedeği geri yükler. Önce mevcut durumun yedeği alınır. Yönetici şifresi ve oturum anahtarı
        // (Settings tablosu) korunur; böylece geri yüklemeden sonra mevcut şifreyle giriş yapılabilir.
        public string? Restore(string name)
        {
            var resolved = ResolvePath(name);
            if (resolved is null) return null;

            // Saklama sınırı yüzünden geri yüklenecek dosya silinmesin diye önce geçici kopyası alınır
            var source = Path.Combine(Path.GetTempPath(), $"cardreader-restore-{Guid.NewGuid():N}.db");
            File.Copy(resolved, source);

            try
            {
                var safetyBackup = BackupNow("geri_yukleme_oncesi");

                using (var live = _db.Open())
                {
                    var settings = ReadSettings(live);

                    var backupConnectionString = new SqliteConnectionStringBuilder
                    {
                        DataSource = source,
                        Mode = SqliteOpenMode.ReadOnly,
                        Pooling = false,
                    }.ToString();

                    using (var backup = new SqliteConnection(backupConnectionString))
                    {
                        backup.Open();
                        backup.BackupDatabase(live);
                    }

                    // Eski yedeklerde eksik olabilecek tablo ve sütunlar eklenir
                    _initializer.Initialize();
                    WriteSettings(live, settings);
                }

                SqliteConnection.ClearAllPools();
                _logger.LogInformation("Yedek geri yüklendi: {Name}. Önceki durumun yedeği: {Safety}", name, safetyBackup);
                return safetyBackup;
            }
            finally
            {
                try { File.Delete(source); } catch (IOException) { /* geçici dosya */ }
            }
        }

        private static List<(string Key, string Value)> ReadSettings(SqliteConnection connection)
        {
            var settings = new List<(string, string)>();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = "SELECT Key, Value FROM Settings";
            using var reader = cmd.ExecuteReader();
            while (reader.Read()) settings.Add((reader.GetString(0), reader.GetString(1)));
            return settings;
        }

        private static void WriteSettings(SqliteConnection connection, List<(string Key, string Value)> settings)
        {
            foreach (var (key, value) in settings)
            {
                using var cmd = connection.CreateCommand();
                cmd.CommandText = "INSERT INTO Settings (Key, Value) VALUES (@key, @value) ON CONFLICT(Key) DO UPDATE SET Value = excluded.Value";
                cmd.Parameters.AddWithValue("@key", key);
                cmd.Parameters.AddWithValue("@value", value);
                cmd.ExecuteNonQuery();
            }
        }

        // Elle de çağrılabilir; oluşturulan yedeğin adını döndürür.
        // suffix: dosya adının sonuna eklenecek açıklama (ör. "elle", "geri_yukleme_oncesi")
        public string? BackupNow(string? suffix = null)
        {
            var dbFilePath = _db.DatabaseFilePath;
            if (!File.Exists(dbFilePath))
            {
                _logger.LogError("[HATA] Veritabanı dosyası bulunamadı: {Path}", dbFilePath);
                return null;
            }

            Directory.CreateDirectory(_options.Folder);

            var timestamp = _time.GetLocalNow().ToString("yyyyMMdd_HHmmss");
            var fileName = string.IsNullOrEmpty(suffix) ? $"backup_{timestamp}.db" : $"backup_{timestamp}_{suffix}.db";
            var destPath = Path.GetFullPath(Path.Combine(_options.Folder, fileName));
            if (File.Exists(destPath))
            {
                File.Delete(destPath);
            }

            using (var connection = _db.Open())
            using (var cmd = connection.CreateCommand())
            {
                cmd.CommandText = $"VACUUM INTO '{destPath.Replace("'", "''")}'";
                cmd.ExecuteNonQuery();
            }

            _logger.LogInformation("[BAŞARILI] Veritabanı yedeği alındı: {Path}", destPath);
            ApplyRetention();
            return fileName;
        }

        private void ApplyRetention()
        {
            if (_options.RetentionCount <= 0) return;

            var oldBackups = new DirectoryInfo(_options.Folder)
                .GetFiles("backup_*.db")
                .OrderByDescending(f => f.Name, StringComparer.Ordinal)
                .Skip(_options.RetentionCount);

            foreach (var file in oldBackups)
            {
                try
                {
                    file.Delete();
                    _logger.LogInformation("Eski yedek silindi: {File}", file.Name);
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Eski yedek silinemedi: {File}", file.Name);
                }
            }
        }
    }
}
