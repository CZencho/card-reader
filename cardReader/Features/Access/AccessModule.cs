using CardReaderAPI.AppSettings;
using CardReaderAPI.Features.Access.Events;
using CardReaderAPI.Features.Access.Rules;
using CardReaderAPI.Features.Devices;
using CardReaderAPI.Features.Groups;
using CardReaderAPI.Features.Users;
using CardReaderAPI.Infrastructure;
using CardReaderAPI.Models;
using Microsoft.Extensions.Options;

namespace CardReaderAPI.Features.Access
{
    // Cihazın çevrimdışıyken gönderdiği karar. Zaman üç biçimden biriyle gelir:
    //   Timestamp: Unix saniyesi (cihaz saati sunucudan ayarlanmışsa)
    //   AgeSeconds: kararın kaç saniye önce verildiği (aynı çalışma oturumunda)
    //   TimeUnknown: cihaz arada yeniden başladı ve saati bilinmiyor; gönderim anı kullanılır
    public sealed record OfflineLogEntry(string? CardUid, bool Granted, long? AgeSeconds = null, long? Timestamp = null, bool TimeUnknown = false);

    // Cihazın sunucuya ulaşamadığında kullanacağı yetkili kart listesi.
    // Saat ve tatil kuralları uygulanmaz; yalnızca aktif, süresi geçmemiş ve bu kapıya izni olan kartlar.
    public sealed class OfflineWhitelist
    {
        private readonly UserRepository _users;
        private readonly GroupRepository _groups;
        private readonly TimeProvider _time;

        public OfflineWhitelist(UserRepository users, GroupRepository groups, TimeProvider time)
        {
            _users = users;
            _groups = groups;
            _time = time;
        }

        public List<string> GetAllowedUids(AccessDevice device)
        {
            var today = LocalDays.Today(_time);
            var groups = _groups.GetAll().ToDictionary(g => g.GroupId);

            return _users.GetActive()
                .Where(u => u.ValidUntil is null || u.ValidUntil.Value >= today)
                .Where(u => u.GroupId is not { } gid || !groups.TryGetValue(gid, out var g) || g.AllowsDoor(device.DoorName))
                .Select(u => u.CardUid)
                .OrderBy(uid => uid, StringComparer.Ordinal)
                .ToList();
        }
    }

    public static class AccessModule
    {
        public const int MaxOfflineEntries = 500;
        public const string ServerTimeHeader = "X-Server-Time";

        // Geçiş özelliğinin servisleri. Yeni kural eklemek için buraya bir satır eklenir.
        public static IServiceCollection AddAccessFeature(this IServiceCollection services)
        {
            services.AddSingleton<IAccessRule, CardRegisteredRule>();
            services.AddSingleton<IAccessRule, UserActiveRule>();
            services.AddSingleton<IAccessRule, CardExpiryRule>();
            services.AddSingleton<IAccessRule, WorkingHoursRule>();
            services.AddSingleton<IAccessRule, AntiPassbackRule>();
            services.AddSingleton<AccessService>();
            services.AddSingleton<OfflineWhitelist>();

            // Karar olayları arka planda dinleyicilere (bildirim, canlı panel vb.) dağıtılır
            services.AddSingleton<AccessEventQueue>();
            services.AddHostedService<AccessEventDispatcher>();
            return services;
        }

        // Cihaz (ESP32) uç noktaları. Panel girişi gerektirmez; cihaz anahtarıyla (X-Device-Key) doğrulanır.
        public static IEndpointRouteBuilder MapAccessEndpoints(this IEndpointRouteBuilder app)
        {
            // Firmware ile sözleşme: POST /api/access  { "CardUID": "..." }
            //   -> { "granted": bool, "message": "...", "userName": "..." }
            // Anahtarsız istekler Devices:RequireKey kapalıyken kabul edilir (eski firmware).
            app.MapPost("/api/access", (CardRequest request, HttpContext http, DeviceAuthenticator devices, AccessService access, TimeProvider time) =>
            {
                var auth = devices.Authenticate(http, allowAnonymous: true);
                if (auth.Status == DeviceAuthStatus.Rejected)
                {
                    return Results.Json(new { granted = false, message = "Cihaz anahtarı geçersiz" }, statusCode: StatusCodes.Status401Unauthorized);
                }

                if (string.IsNullOrWhiteSpace(request.CardUID))
                {
                    return Results.BadRequest(new { granted = false, message = "Kart UID gerekli" });
                }

                var decision = access.Evaluate(request.CardUID, auth.Device);

                // serverTime: cihaz saatini ayarlamak için (çevrimdışı kayıtların zamanı)
                return Results.Ok(new
                {
                    granted = decision.Granted,
                    message = decision.Message,
                    userName = decision.UserName,
                    serverTime = time.GetUtcNow().ToUnixTimeSeconds(),
                });
            }).AllowAnonymous();

            // Çevrimdışı mod için yetkili kart listesi (her satırda bir UID)
            app.MapGet("/api/device/whitelist", (HttpContext http, DeviceAuthenticator devices, OfflineWhitelist whitelist, IOptionsMonitor<DevicesOptions> options, TimeProvider time) =>
            {
                var auth = devices.Authenticate(http, allowAnonymous: false);
                if (auth.Device is null) return Results.Unauthorized();

                // Cihaz açılışta bu listeyi ister; saatini de buradan ayarlar
                http.Response.Headers[ServerTimeHeader] = time.GetUtcNow().ToUnixTimeSeconds().ToString(System.Globalization.CultureInfo.InvariantCulture);

                var uids = options.CurrentValue.OfflineWhitelist ? whitelist.GetAllowedUids(auth.Device) : new List<string>();
                return Results.Text(string.Join("\n", uids), "text/plain; charset=utf-8");
            }).AllowAnonymous();

            // Cihazın çevrimdışıyken verdiği kararlar, bağlantı geri gelince gönderilir
            app.MapPost("/api/device/offline-logs", (OfflineLogEntry[] entries, HttpContext http, DeviceAuthenticator devices, AccessService access, TimeProvider time, IOptionsMonitor<DevicesOptions> options) =>
            {
                var auth = devices.Authenticate(http, allowAnonymous: false);
                if (auth.Device is null) return Results.Unauthorized();
                if (entries.Length > MaxOfflineEntries) return Results.BadRequest(new { message = $"En fazla {MaxOfflineEntries} kayıt gönderilebilir." });

                var now = time.GetUtcNow();
                var maxAge = TimeSpan.FromHours(options.CurrentValue.OfflineMaxAgeHours);
                var accepted = 0;

                foreach (var entry in entries)
                {
                    if (string.IsNullOrWhiteSpace(entry.CardUid)) continue;

                    DateTimeOffset when;
                    var timeUnknown = false;
                    if (entry.Timestamp is > 0)
                    {
                        when = DateTimeOffset.FromUnixTimeSeconds(entry.Timestamp.Value);
                        if (when > now) when = now;   // cihaz saati ileri gitmişse
                    }
                    else if (entry.AgeSeconds is >= 0)
                    {
                        when = now - TimeSpan.FromSeconds(entry.AgeSeconds.Value);
                    }
                    else if (entry.TimeUnknown)
                    {
                        when = now;
                        timeUnknown = true;
                    }
                    else
                    {
                        continue;
                    }

                    if (now - when > maxAge) continue;

                    access.RecordOffline(entry.CardUid.Trim(), auth.Device, entry.Granted, when, timeUnknown);
                    accepted++;
                }

                return Results.Ok(new { accepted });
            }).AllowAnonymous();

            return app;
        }
    }
}
