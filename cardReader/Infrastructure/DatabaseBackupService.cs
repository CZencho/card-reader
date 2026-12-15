using CardReaderAPI.AppSettings;
using Microsoft.Extensions.Options;

namespace CardReaderAPI.Infrastructure
{
    // Arka planda veritabanını her gün belirlenen saatte (varsayılan 03:00) yedekler.
    // Açık veritabanında tutarlı kopya için dosya kopyalama yerine SQLite'ın VACUUM INTO komutu kullanılır.
    public sealed class DatabaseBackupService : BackgroundService
    {
        private readonly SqliteConnectionFactory _db;
        private readonly BackupOptions _options;
        private readonly TimeProvider _time;
        private readonly ILogger<DatabaseBackupService> _logger;

        public DatabaseBackupService(
            SqliteConnectionFactory db,
            IOptions<BackupOptions> options,
            TimeProvider time,
            ILogger<DatabaseBackupService> logger)
        {
            _db = db;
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

        // Elle de çağrılabilir; oluşturulan yedeğin yolunu döndürür.
        public string? BackupNow()
        {
            var dbFilePath = _db.DatabaseFilePath;
            if (!File.Exists(dbFilePath))
            {
                _logger.LogError("[HATA] Veritabanı dosyası bulunamadı: {Path}", dbFilePath);
                return null;
            }

            Directory.CreateDirectory(_options.Folder);

            var timestamp = _time.GetLocalNow().ToString("yyyyMMdd_HHmmss");
            var destPath = Path.GetFullPath(Path.Combine(_options.Folder, $"backup_{timestamp}.db"));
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
            return destPath;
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
