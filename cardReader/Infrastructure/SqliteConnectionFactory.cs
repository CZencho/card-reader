using Microsoft.Data.Sqlite;

namespace CardReaderAPI.Infrastructure
{
    // Veritabanı bağlantısını tek bir yerden üretir.
    // Bağlantı dizesi okunamazsa önceki yedekleme servisinin kullandığı varsayılan dosyaya düşer.
    public sealed class SqliteConnectionFactory
    {
        public const string DefaultConnectionString = "Data Source=CardReaderDb.sqlite";

        public string ConnectionString { get; }

        public SqliteConnectionFactory(IConfiguration configuration)
        {
            var configured = configuration.GetConnectionString("DefaultConnection");
            ConnectionString = string.IsNullOrWhiteSpace(configured) ? DefaultConnectionString : configured;
        }

        public string DatabaseFilePath => new SqliteConnectionStringBuilder(ConnectionString).DataSource;

        public SqliteConnection Open()
        {
            var connection = new SqliteConnection(ConnectionString);
            connection.Open();
            return connection;
        }
    }
}
