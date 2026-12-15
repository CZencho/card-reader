using System.Collections.Concurrent;
using System.Globalization;
using System.Net.Http.Json;
using CardReaderAPI.AppSettings;
using CardReaderAPI.Features.Access.Events;
using Microsoft.Extensions.Options;

namespace CardReaderAPI.Features.Notifications
{
    // Telegram Bot API ile mesaj gönderir
    public sealed class TelegramClient
    {
        public const string HttpClientName = "telegram";

        private readonly IHttpClientFactory _httpFactory;
        private readonly IOptionsMonitor<TelegramOptions> _options;

        public TelegramClient(IHttpClientFactory httpFactory, IOptionsMonitor<TelegramOptions> options)
        {
            _httpFactory = httpFactory;
            _options = options;
        }

        public bool IsConfigured
        {
            get
            {
                var o = _options.CurrentValue;
                return o.Enabled && !string.IsNullOrWhiteSpace(o.BotToken) && !string.IsNullOrWhiteSpace(o.ChatId);
            }
        }

        public async Task SendAsync(string text, CancellationToken cancellationToken)
        {
            var o = _options.CurrentValue;
            var client = _httpFactory.CreateClient(HttpClientName);
            var url = $"{o.ApiBaseUrl.TrimEnd('/')}/bot{o.BotToken}/sendMessage";

            using var response = await client.PostAsJsonAsync(url, new { chat_id = o.ChatId, text }, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                var body = await response.Content.ReadAsStringAsync(cancellationToken);
                throw new HttpRequestException($"Telegram {(int)response.StatusCode} döndü: {body}");
            }
        }
    }

    // Reddedilen (isteğe bağlı olarak onaylanan) geçişlerde Telegram mesajı gönderir
    public sealed class TelegramAccessNotifier : IAccessEventHandler
    {
        private readonly TelegramClient _telegram;
        private readonly IOptionsMonitor<TelegramOptions> _options;
        private readonly TimeProvider _time;
        private readonly ConcurrentDictionary<string, DateTimeOffset> _lastSent = new();

        public TelegramAccessNotifier(TelegramClient telegram, IOptionsMonitor<TelegramOptions> options, TimeProvider time)
        {
            _telegram = telegram;
            _options = options;
            _time = time;
        }

        public async Task HandleAsync(AccessDecidedEvent e, CancellationToken cancellationToken)
        {
            var o = _options.CurrentValue;
            if (!_telegram.IsConfigured) return;
            if (e.Granted ? !o.NotifyOnGranted : !o.NotifyOnDenied) return;

            // Aynı kart aynı nedenle kısa sürede tekrar okutulursa tek mesaj atılır
            var key = $"{e.CardUid}|{e.Reason}";
            if (_lastSent.TryGetValue(key, out var last) && e.TimeUtc - last < TimeSpan.FromMinutes(o.ThrottleMinutes))
            {
                return;
            }
            _lastSent[key] = e.TimeUtc;

            await _telegram.SendAsync(FormatMessage(e), cancellationToken);
        }

        public string FormatMessage(AccessDecidedEvent e)
        {
            var localTime = TimeZoneInfo.ConvertTime(e.TimeUtc, _time.LocalTimeZone);
            var who = e.UserName is null ? $"Kayıtsız kart ({e.CardUid})" : $"{e.UserName} ({e.CardUid})";
            var title = e.Granted ? "✅ Geçiş onaylandı" : "⛔ Geçiş reddedildi";

            var device = e.DeviceName is null ? string.Empty : $"\nCihaz: {e.DeviceName}";

            return $"{title}\nKişi: {who}\nDurum: {e.Reason}{device}\nZaman: {localTime.ToString("dd.MM.yyyy HH:mm:ss", CultureInfo.InvariantCulture)}";
        }
    }

    public static class NotificationsModule
    {
        public static IServiceCollection AddNotificationsFeature(this IServiceCollection services, IConfiguration configuration)
        {
            services.Configure<TelegramOptions>(configuration.GetSection(TelegramOptions.SectionName));
            services.AddHttpClient(TelegramClient.HttpClientName, client => client.Timeout = TimeSpan.FromSeconds(10));
            services.AddSingleton<TelegramClient>();
            services.AddSingleton<IAccessEventHandler, TelegramAccessNotifier>();
            return services;
        }

        public static RouteGroupBuilder MapNotificationEndpoints(this RouteGroupBuilder api)
        {
            api.MapGet("/notifications/status", (TelegramClient telegram) =>
                Results.Ok(new { telegramEnabled = telegram.IsConfigured }));

            // Ayarları doğrulamak için deneme mesajı
            api.MapPost("/notifications/test", async (TelegramClient telegram, CancellationToken cancellationToken) =>
            {
                if (!telegram.IsConfigured)
                {
                    return Results.BadRequest(new { message = "Telegram ayarları eksik veya kapalı (appsettings.json -> Telegram)." });
                }

                try
                {
                    await telegram.SendAsync("🔔 Kart okuyucu: deneme mesajı", cancellationToken);
                    return Results.Ok(new { success = true });
                }
                catch (Exception ex)
                {
                    return Results.Json(new { message = "Mesaj gönderilemedi: " + ex.Message }, statusCode: StatusCodes.Status502BadGateway);
                }
            });

            return api;
        }
    }
}
