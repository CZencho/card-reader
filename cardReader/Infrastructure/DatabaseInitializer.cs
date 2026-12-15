namespace CardReaderAPI.Infrastructure
{
    // Tabloları ilk açılışta oluşturur ve eski veritabanlarını yeni sütunlarla günceller.
    // Mevcut veriler silinmez; yalnızca eksik tablo, sütun ve indeksler eklenir.
    public sealed class DatabaseInitializer
    {
        private readonly SqliteConnectionFactory _db;

        public DatabaseInitializer(SqliteConnectionFactory db)
        {
            _db = db;
        }

        public void Initialize()
        {
            using var connection = _db.Open();
            using var command = connection.CreateCommand();

            command.CommandText = @"
                CREATE TABLE IF NOT EXISTS Users (
                    UserId INTEGER PRIMARY KEY AUTOINCREMENT,
                    FirstName TEXT NOT NULL,
                    LastName TEXT NOT NULL,
                    CardUid TEXT UNIQUE NOT NULL
                );

                CREATE TABLE IF NOT EXISTS AccessLogs (
                    LogId INTEGER PRIMARY KEY AUTOINCREMENT,
                    CardUid TEXT NOT NULL,
                    AccessTime DATETIME DEFAULT CURRENT_TIMESTAMP,
                    IsGranted INTEGER NOT NULL
                );

                CREATE TABLE IF NOT EXISTS Settings (
                    Key TEXT PRIMARY KEY,
                    Value TEXT NOT NULL
                );

                CREATE TABLE IF NOT EXISTS Holidays (
                    Date TEXT PRIMARY KEY,
                    Name TEXT NOT NULL
                );
            ";
            command.ExecuteNonQuery();

            // Yeni sütunlar: kararın nedeni ve o anki kullanıcı. Eski satırlarda NULL kalır.
            AddColumnIfMissing(connection, "AccessLogs", "Reason", "TEXT");
            AddColumnIfMissing(connection, "AccessLogs", "UserId", "INTEGER");

            // Kullanıcı durumu: pasif kart (kayıp/çalıntı) ve son geçerlilik günü (misafir kartı)
            AddColumnIfMissing(connection, "Users", "IsActive", "INTEGER NOT NULL DEFAULT 1");
            AddColumnIfMissing(connection, "Users", "ValidUntil", "TEXT");

            command.CommandText = @"
                CREATE INDEX IF NOT EXISTS IX_AccessLogs_AccessTime ON AccessLogs (AccessTime);
                CREATE INDEX IF NOT EXISTS IX_AccessLogs_CardUid ON AccessLogs (CardUid);
            ";
            command.ExecuteNonQuery();

            // Veritabanındaki boş veya geçersiz UID'ye sahip satırları temizler (önceki davranış)
            command.CommandText = "DELETE FROM Users WHERE CardUid = '' OR CardUid IS NULL OR TRIM(CardUid) = ''";
            command.ExecuteNonQuery();
        }

        private static void AddColumnIfMissing(Microsoft.Data.Sqlite.SqliteConnection connection, string table, string column, string type)
        {
            using var check = connection.CreateCommand();
            check.CommandText = $"SELECT COUNT(1) FROM pragma_table_info('{table}') WHERE name = @column";
            check.Parameters.AddWithValue("@column", column);
            var exists = Convert.ToInt64(check.ExecuteScalar()) > 0;
            if (exists) return;

            using var alter = connection.CreateCommand();
            alter.CommandText = $"ALTER TABLE {table} ADD COLUMN {column} {type}";
            alter.ExecuteNonQuery();
        }
    }
}
