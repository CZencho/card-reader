namespace CardReaderAPI.Infrastructure
{
    // Basit anahtar-değer ayarları (yönetici şifresi özeti, token imza anahtarı vb.)
    public sealed class SettingsRepository
    {
        private readonly SqliteConnectionFactory _db;

        public SettingsRepository(SqliteConnectionFactory db)
        {
            _db = db;
        }

        public string? Get(string key)
        {
            using var connection = _db.Open();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = "SELECT Value FROM Settings WHERE Key = @key";
            cmd.Parameters.AddWithValue("@key", key);
            return cmd.ExecuteScalar() as string;
        }

        public void Set(string key, string value)
        {
            using var connection = _db.Open();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = @"
                INSERT INTO Settings (Key, Value) VALUES (@key, @value)
                ON CONFLICT(Key) DO UPDATE SET Value = excluded.Value";
            cmd.Parameters.AddWithValue("@key", key);
            cmd.Parameters.AddWithValue("@value", value);
            cmd.ExecuteNonQuery();
        }

        // Anahtar yoksa verilen değeri yazar; varsa mevcut değeri döndürür.
        public string GetOrAdd(string key, Func<string> createValue)
        {
            var existing = Get(key);
            if (existing is not null) return existing;

            using var connection = _db.Open();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = "INSERT OR IGNORE INTO Settings (Key, Value) VALUES (@key, @value)";
            cmd.Parameters.AddWithValue("@key", key);
            cmd.Parameters.AddWithValue("@value", createValue());
            cmd.ExecuteNonQuery();

            return Get(key)!;
        }
    }
}
