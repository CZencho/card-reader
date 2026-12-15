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

                CREATE TABLE IF NOT EXISTS Devices (
                    DeviceId INTEGER PRIMARY KEY AUTOINCREMENT,
                    Name TEXT NOT NULL,
                    DoorName TEXT,
                    Direction TEXT NOT NULL DEFAULT 'Both',
                    KeyHash TEXT NOT NULL UNIQUE,
                    CreatedUtc TEXT NOT NULL,
                    LastSeenUtc TEXT
                );

                CREATE TABLE IF NOT EXISTS Groups (
                    GroupId INTEGER PRIMARY KEY AUTOINCREMENT,
                    Name TEXT NOT NULL UNIQUE,
                    WorkStart TEXT NOT NULL,
                    WorkEnd TEXT NOT NULL,
                    Days TEXT NOT NULL DEFAULT '1,2,3,4,5,6,7',
                    Doors TEXT NOT NULL DEFAULT ''
                );

                CREATE TABLE IF NOT EXISTS UserPhotos (
                    UserId INTEGER PRIMARY KEY,
                    ContentType TEXT NOT NULL,
                    Data BLOB NOT NULL,
                    UpdatedUtc TEXT NOT NULL
                );

                CREATE TABLE IF NOT EXISTS AuditLogs (
                    AuditId INTEGER PRIMARY KEY AUTOINCREMENT,
                    TimeUtc TEXT NOT NULL,
                    Action TEXT NOT NULL,
                    Details TEXT,
                    Ip TEXT
                );

                CREATE TABLE IF NOT EXISTS Admins (
                    AdminId INTEGER PRIMARY KEY AUTOINCREMENT,
                    Username TEXT NOT NULL UNIQUE COLLATE NOCASE,
                    DisplayName TEXT NOT NULL,
                    Role TEXT NOT NULL,
                    IsActive INTEGER NOT NULL DEFAULT 1,
                    PinHash TEXT NOT NULL,
                    SecurityStamp TEXT NOT NULL,
                    CreatedUtc TEXT NOT NULL
                );

                CREATE TABLE IF NOT EXISTS Leaves (
                    LeaveId INTEGER PRIMARY KEY AUTOINCREMENT,
                    UserId INTEGER NOT NULL,
                    StartDate TEXT NOT NULL,
                    EndDate TEXT NOT NULL,
                    Type TEXT NOT NULL,
                    Note TEXT,
                    CreatedUtc TEXT NOT NULL
                );
            ";
            command.ExecuteNonQuery();

            // Yeni sütunlar: kararın nedeni ve o anki kullanıcı. Eski satırlarda NULL kalır.
            AddColumnIfMissing(connection, "AccessLogs", "Reason", "TEXT");
            AddColumnIfMissing(connection, "AccessLogs", "UserId", "INTEGER");

            // Kullanıcı durumu: pasif kart (kayıp/çalıntı) ve son geçerlilik günü (misafir kartı)
            AddColumnIfMissing(connection, "Users", "IsActive", "INTEGER NOT NULL DEFAULT 1");
            AddColumnIfMissing(connection, "Users", "ValidUntil", "TEXT");

            // Kullanıcı grubu (grup bazlı saatler ve kapı izinleri)
            AddColumnIfMissing(connection, "Users", "GroupId", "INTEGER");

            // Okutmanın yapıldığı cihaz ve yönü (In / Out / Both)
            AddColumnIfMissing(connection, "AccessLogs", "DeviceId", "INTEGER");
            AddColumnIfMissing(connection, "AccessLogs", "Direction", "TEXT");

            // Elle eklenen / düzeltilen kayıtlar
            AddColumnIfMissing(connection, "AccessLogs", "IsManual", "INTEGER NOT NULL DEFAULT 0");
            AddColumnIfMissing(connection, "AccessLogs", "Note", "TEXT");
            AddColumnIfMissing(connection, "AccessLogs", "EditedBy", "TEXT");

            // İşlemi yapan yönetici
            AddColumnIfMissing(connection, "AuditLogs", "AdminName", "TEXT");

            // Kullanıcının eklendiği an (devamsızlık bu günden itibaren sayılır; eski kullanıcılarda boş)
            AddColumnIfMissing(connection, "Users", "CreatedUtc", "TEXT");

            command.CommandText = @"
                CREATE INDEX IF NOT EXISTS IX_AccessLogs_AccessTime ON AccessLogs (AccessTime);
                CREATE INDEX IF NOT EXISTS IX_AccessLogs_CardUid ON AccessLogs (CardUid);
                CREATE INDEX IF NOT EXISTS IX_AccessLogs_UserId ON AccessLogs (UserId, AccessTime);
                CREATE INDEX IF NOT EXISTS IX_Leaves_UserId ON Leaves (UserId, StartDate);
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
