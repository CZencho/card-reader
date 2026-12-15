using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace CardReader.Tests
{
    // Testlerde saati istediğimiz ana sabitlemek için (yerel saat = UTC)
    public sealed class FixedTimeProvider : TimeProvider
    {
        private DateTimeOffset _utcNow;

        public FixedTimeProvider(DateTimeOffset utcNow)
        {
            _utcNow = utcNow;
        }

        public override DateTimeOffset GetUtcNow() => _utcNow;

        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;

        public void SetTime(int hour, int minute = 0, int second = 0)
        {
            _utcNow = new DateTimeOffset(2026, 1, 15, hour, minute, second, TimeSpan.Zero);
        }

        public void Set(int year, int month, int day, int hour, int minute = 0)
        {
            _utcNow = new DateTimeOffset(year, month, day, hour, minute, 0, TimeSpan.Zero);
        }
    }

    // Her test için ayrı, geçici bir SQLite veritabanıyla uygulamayı başlatır
    public sealed class CardReaderFactory : WebApplicationFactory<Program>
    {
        private readonly Dictionary<string, string?> _settings;

        public string DbPath { get; } = Path.Combine(Path.GetTempPath(), $"cardreader-test-{Guid.NewGuid():N}.sqlite");
        public string BackupFolder { get; } = Path.Combine(Path.GetTempPath(), $"cardreader-backups-{Guid.NewGuid():N}");
        public FixedTimeProvider Time { get; } = new(new DateTimeOffset(2026, 1, 15, 12, 0, 0, TimeSpan.Zero));

        // Testin kendi servis değişiklikleri (ör. sahte HTTP istemcisi). İlk istekten önce atanmalı.
        public Action<IServiceCollection>? ExtraServices { get; init; }

        // Her test ayrı bir sunucu açar; ayar dosyası izleyicileri Linux'ta inotify sınırını (128) aşmasın diye kapatılır
        static CardReaderFactory()
        {
            Environment.SetEnvironmentVariable("DOTNET_hostBuilder__reloadConfigOnChange", "false");
        }

        public CardReaderFactory() : this(new Dictionary<string, string?>())
        {
        }

        public CardReaderFactory(Dictionary<string, string?> extraSettings)
        {
            _settings = new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] = $"Data Source={DbPath}",
                ["Backup:Folder"] = BackupFolder,
                ["Auth:LoginAttemptsPerMinute"] = "1000",
            };
            foreach (var pair in extraSettings) _settings[pair.Key] = pair.Value;
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Testing");
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(_settings));
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<TimeProvider>();
                services.AddSingleton<TimeProvider>(Time);
                ExtraServices?.Invoke(services);
            });
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            SqliteConnection.ClearAllPools();
            try { File.Delete(DbPath); } catch { /* geçici dosya */ }
            try { if (Directory.Exists(BackupFolder)) Directory.Delete(BackupFolder, true); } catch { /* geçici klasör */ }
        }

        public async Task<HttpClient> CreateAdminClientAsync(string pin = "1234")
        {
            var client = CreateClient();
            var token = await client.LoginAsync(pin);
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
            return client;
        }
    }

    // Dışarıya giden HTTP isteklerini yakalar (Telegram testleri için)
    public sealed class CapturingHttpHandler : HttpMessageHandler
    {
        public System.Collections.Concurrent.ConcurrentQueue<(string Url, string Body)> Requests { get; } = new();
        public System.Net.HttpStatusCode Status { get; set; } = System.Net.HttpStatusCode.OK;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
            Requests.Enqueue((request.RequestUri!.ToString(), body));
            return new HttpResponseMessage(Status) { Content = new StringContent("{\"ok\":true}") };
        }

        // Arka planda gönderilen mesajları bekler
        public async Task<bool> WaitForCountAsync(int count, int timeoutMs = 5000)
        {
            var waited = 0;
            while (Requests.Count < count && waited < timeoutMs)
            {
                await Task.Delay(50);
                waited += 50;
            }
            return Requests.Count >= count;
        }
    }

    public static class HttpTestExtensions
    {
        // ESP32'nin gönderdiği gövdenin birebir aynısı
        public static Task<HttpResponseMessage> ReadCardAsync(this HttpClient client, string uid) =>
            client.PostAsync("/api/access", new StringContent($"{{\"CardUID\":\"{uid}\"}}", Encoding.UTF8, "application/json"));

        public static async Task<string> LoginAsync(this HttpClient client, string pin)
        {
            var response = await client.PostAsJsonAsync("/api/auth/login", new { pin });
            response.EnsureSuccessStatusCode();
            var body = await response.Content.ReadFromJsonAsync<JsonElement>();
            return body.GetProperty("token").GetString()!;
        }

        public static Task<HttpResponseMessage> AddUserAsync(this HttpClient client, string firstName, string lastName, string uid) =>
            client.PostAsJsonAsync("/api/users", new { FirstName = firstName, LastName = lastName, CardUid = uid });

        public static async Task<JsonElement> GetJsonAsync(this HttpClient client, string url)
        {
            var response = await client.GetAsync(url);
            response.EnsureSuccessStatusCode();
            return await response.Content.ReadFromJsonAsync<JsonElement>();
        }

        public static async Task<JsonElement> ReadJsonAsync(this HttpResponseMessage response) =>
            await response.Content.ReadFromJsonAsync<JsonElement>();
    }
}
