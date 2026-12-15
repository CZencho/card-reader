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

        // Yedeği geri yükler. Önce mevcut durumun yedeği alınır. Yönetici hesapları ve ayarlar
        // (Admins ve Settings tabloları) korunur; böylece geri yüklemeden sonra mevcut şifrelerle giriş yapılabilir.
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
                    var preserved = Snapshot(live);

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
                    RestoreSnapshot(live, preserved);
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

        // Geri yüklemede korunan tablolar: yönetici hesapları ve ayarlar (şifreler, oturum anahtarı)
        private static readonly string[] PreservedTables = { "Settings", "Admins" };

        private sealed record TableSnapshot(string Table, List<string> Columns, List<object[]> Rows);

        private static List<TableSnapshot> Snapshot(SqliteConnection connection)
        {
            var snapshots = new List<TableSnapshot>();
            foreach (var table in PreservedTables)
            {
                using var cmd = connection.CreateCommand();
                cmd.CommandText = $"SELECT * FROM {table}";
                using var reader = cmd.ExecuteReader();
                var columns = Enumerable.Range(0, reader.FieldCount).Select(reader.GetName).ToList();
                var rows = new List<object[]>();
                while (reader.Read())
                {
                    var values = new object[reader.FieldCount];
                    reader.GetValues(values);
                    rows.Add(values);
                }
                snapshots.Add(new TableSnapshot(table, columns, rows));
            }
            return snapshots;
        }

        private static void RestoreSnapshot(SqliteConnection connection, List<TableSnapshot> snapshots)
        {
            using var transaction = connection.BeginTransaction();
            foreach (var snapshot in snapshots)
            {
                using (var clear = connection.CreateCommand())
                {
                    clear.Transaction = transaction;
                    clear.CommandText = $"DELETE FROM {snapshot.Table}";
                    clear.ExecuteNonQuery();
                }

                var columnList = string.Join(", ", snapshot.Columns);
                var parameterList = string.Join(", ", snapshot.Columns.Select((_, i) => "@p" + i));
                foreach (var row in snapshot.Rows)
                {
                    using var insert = connection.CreateCommand();
                    insert.Transaction = transaction;
                    insert.CommandText = $"INSERT INTO {snapshot.Table} ({columnList}) VALUES ({parameterList})";
                    for (var i = 0; i < row.Length; i++) insert.Parameters.AddWithValue("@p" + i, row[i]);
                    insert.ExecuteNonQuery();
                }
            }
            transaction.Commit();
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
