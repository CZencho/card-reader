using System;
using Microsoft.Data.Sqlite;
using CardReaderAPI.Models; 

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddHostedService<DatabaseBackupService>();
var app = builder.Build();

var connectionString = builder.Configuration.GetConnectionString("DefaultConnection");

// Veritabanı tablolarını (Kullanıcılar ve Loglar) ilk açılışta otomatik oluşturur
using (var connection = new SqliteConnection(connectionString))
{
    connection.Open();
    var command = connection.CreateCommand();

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
    ";

    command.ExecuteNonQuery();

    // Veritabanındaki boş veya geçersiz UID'ye sahip satırları temizler
    command.CommandText = "DELETE FROM Users WHERE CardUid = '' OR CardUid IS NULL OR TRIM(CardUid) = ''";
    command.ExecuteNonQuery();
}

app.UseDefaultFiles();
app.UseStaticFiles();

// ESP32'den gelen donanım isteklerini karşılayan geçiş onaylama API'si
app.MapPost("/api/access", (CardRequest request) =>
{
    bool isGranted = false;
    string message = "Yetkisiz Kart";

    TimeSpan now = DateTime.Now.TimeOfDay;
    TimeSpan start = new TimeSpan(10, 0, 0);
    TimeSpan end = new TimeSpan(4, 0, 0);

    using (var connection = new SqliteConnection(connectionString))
    {
        connection.Open();
        var checkCmd = connection.CreateCommand();
        checkCmd.CommandText = "SELECT COUNT(1) FROM Users WHERE CardUid = @uid";
        checkCmd.Parameters.AddWithValue("@uid", request.CardUID);
        
        long userExists = Convert.ToInt64(checkCmd.ExecuteScalar());

        // Kullanıcı veritabanında varsa mesai saati kontrolü yapılır
        if (userExists > 0)
        {
            bool isWithinWorkingHours = start <= end 
                ? (now >= start && now <= end) 
                : (now >= start || now <= end);

            if (isWithinWorkingHours)
            {
                isGranted = true;
                message = "Onay";
            }
            else
            {
                message = "Mesai Dışı";
            }
        }

        // Onay veya Ret durumu AccessLogs tablosuna kaydedilir
        var logCmd = connection.CreateCommand();
        logCmd.CommandText = "INSERT INTO AccessLogs (CardUid, IsGranted) VALUES (@uid, @granted)";
        logCmd.Parameters.AddWithValue("@uid", request.CardUID);
        logCmd.Parameters.AddWithValue("@granted", isGranted ? 1 : 0);
        logCmd.ExecuteNonQuery();
    }

    return Results.Ok(new { granted = isGranted, message = message });
});

// Yönetim panelinden gelen yeni kullanıcı kayıtlarını işler
app.MapPost("/api/users", (UserRequest newUser) =>
{
    try
    {
        using (var connection = new SqliteConnection(connectionString))
        {
            connection.Open();
            var cmd = connection.CreateCommand();
            cmd.CommandText = "INSERT INTO Users (FirstName, LastName, CardUid) VALUES (@firstName, @lastName, @uid)";
            cmd.Parameters.AddWithValue("@firstName", newUser.FirstName);
            cmd.Parameters.AddWithValue("@lastName", newUser.LastName);
            cmd.Parameters.AddWithValue("@uid", newUser.CardUid);
            cmd.ExecuteNonQuery();
        }
        return Results.Ok(new { success = true, message = "Kullanici basariyla kaydedildi." });
    }
    catch (Exception ex)
    {
        return Results.BadRequest(new { success = false, message = "Kayit Hatasi: " + ex.Message });
    }
});

// Sisteme kayıtlı tüm kullanıcıları arayüze listeler
app.MapGet("/api/users", () =>
{
    var userList = new List<object>();
    using (var connection = new SqliteConnection(connectionString))
    {
        connection.Open();
        var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT FirstName, LastName, CardUid FROM Users";
        using (var reader = cmd.ExecuteReader())
        {
            while (reader.Read())
            {
                userList.Add(new {
                    FirstName = reader.GetString(0),
                    LastName = reader.GetString(1),
                    CardUid = reader.GetString(2)
                });
            }
        }
    }
    return Results.Ok(userList);
});

// Belirtilen UID'ye sahip kullanıcının bilgilerini günceller
app.MapPut("/api/users/{oldUid}", (string oldUid, UserRequest updatedUser) =>
{
    try
    {
        using (var connection = new SqliteConnection(connectionString))
        {
            connection.Open();
            var cmd = connection.CreateCommand();
            cmd.CommandText = "UPDATE Users SET FirstName = @fn, LastName = @ln, CardUid = @newUid WHERE CardUid = @oldUid";
            cmd.Parameters.AddWithValue("@fn", updatedUser.FirstName);
            cmd.Parameters.AddWithValue("@ln", updatedUser.LastName);
            cmd.Parameters.AddWithValue("@newUid", updatedUser.CardUid);
            cmd.Parameters.AddWithValue("@oldUid", oldUid);
            
            int rows = cmd.ExecuteNonQuery();
            return rows > 0 ? Results.Ok(new { success = true }) : Results.NotFound();
        }
    }
    catch { return Results.BadRequest(); }
});

// Yönetim panelinden seçilen kullanıcıları veritabanından kalıcı olarak siler
app.MapPost("/api/users/delete", async (HttpContext context) =>
{
    try
    {
        using var reader = new StreamReader(context.Request.Body);
        var body = await reader.ReadToEndAsync();
        
        var json = System.Text.Json.JsonDocument.Parse(body);
        
        string? uid = json.RootElement.TryGetProperty("UID", out var element) ? element.GetString() : null;

        if (string.IsNullOrEmpty(uid)) return Results.BadRequest("UID gereklidir.");

        using (var connection = new SqliteConnection(connectionString))
        {
            connection.Open();
            var cmd = connection.CreateCommand();
            cmd.CommandText = "DELETE FROM Users WHERE CardUid = @uid";
            cmd.Parameters.AddWithValue("@uid", uid);
            int rows = cmd.ExecuteNonQuery();
            return rows > 0 ? Results.Ok() : Results.NotFound();
        }
    }
    catch (Exception ex)
    {
        Console.WriteLine("Hata: " + ex.Message);
        return Results.BadRequest();
    }
});

// Sistemdeki tüm geçiş loglarını sıfırlar
app.MapPost("/api/logs/clear", () =>
{
    using (var connection = new SqliteConnection(connectionString))
    {
        connection.Open();
        var cmd = connection.CreateCommand();
        cmd.CommandText = "DELETE FROM AccessLogs";
        cmd.ExecuteNonQuery();
        return Results.Ok();
    }
});

// Arayüze geçiş loglarını, kullanıcı tablolarıyla birleştirerek (JOIN) iletir
app.MapGet("/api/logs", () =>
{
    var logList = new List<object>();
    using (var connection = new SqliteConnection(connectionString))
    {
        connection.Open();
        var cmd = connection.CreateCommand();
        
        cmd.CommandText = @"
            SELECT L.CardUid, L.AccessTime, L.IsGranted, U.FirstName, U.LastName 
            FROM AccessLogs L 
            LEFT JOIN Users U ON L.CardUid = U.CardUid 
            ORDER BY L.AccessTime DESC";
        
        using (var reader = cmd.ExecuteReader())
        {
            while (reader.Read())
            {
                string uid = reader.GetString(0);
                bool granted = reader.GetInt32(2) == 1;
                
                string fullName = reader.IsDBNull(3) ? "Tanımsız" : (reader.GetString(3) + " " + reader.GetString(4));
                string reason = granted ? "Onay" : (reader.IsDBNull(3) ? "Yetkisiz Kart" : "Mesai Dışı");

                logList.Add(new {
                    cardUid = uid,
                    accessTime = reader.GetDateTime(1),
                    isGranted = granted,
                    reason = reason,
                    userName = fullName
                });
            }
        }
    }
    return Results.Ok(logList);
});

app.Run("http://0.0.0.0:5000");

// Arka planda veritabanını otomatik yedekleyen servis sınıfı
public class DatabaseBackupService : BackgroundService
{
    private readonly IConfiguration _configuration;
    private readonly string _backupFolder = "Backups";

    public DatabaseBackupService(IConfiguration configuration)
    {
        _configuration = configuration;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var now = DateTime.Now;
            
            // Yedekleme her gece saat 03:00 olarak zamanlanmıştır
            var nextRunTime = new DateTime(now.Year, now.Month, now.Day, 3, 0, 0);
            
            if (now > nextRunTime)
            {
                nextRunTime = nextRunTime.AddDays(1);
            }

            var delay = nextRunTime - now;
            
            // İşlemciyi yormadan hedef saate kadar bekler
            await Task.Delay(delay, stoppingToken);

            try
            {
                BackupDatabase();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[HATA] Yedekleme başarısız: {ex.Message}");
            }
        }
    }

    private void BackupDatabase()
    {
        string connectionString = _configuration.GetConnectionString("DefaultConnection") ?? "Data Source=CardReaderDb.sqlite";
        string dbFilePath = connectionString.Replace("Data Source=", "").Trim();
        
        if (!File.Exists(dbFilePath)) 
        {
            Console.WriteLine($"[HATA] Veritabanı dosyası bulunamadı: {dbFilePath}");
            return;
        }

        if (!Directory.Exists(_backupFolder))
        {
            Directory.CreateDirectory(_backupFolder);
        }

        string timestamp = DateTime.Now.ToString("yyyyMMdd_HHmm");
        string backupFileName = $"backup_{timestamp}.db";
        string destPath = Path.Combine(_backupFolder, backupFileName);

        File.Copy(dbFilePath, destPath, true);
        Console.WriteLine($"[BAŞARILI] Veritabanı yedeği alındı: {destPath}");
    }
}