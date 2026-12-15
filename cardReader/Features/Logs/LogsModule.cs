using CardReaderAPI.Features.Admins;
using CardReaderAPI.Features.Audit;
using CardReaderAPI.Features.Devices;
using CardReaderAPI.Features.Users;
using CardReaderAPI.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace CardReaderAPI.Features.Logs
{
    // Elle kayıt. Time: yerel saat (ör. "2026-12-15T09:00"). Direction: "In", "Out" veya boş
    public sealed record ManualLogRequest(string? CardUid, DateTime? Time, string? Direction, string? Note);

    public static class LogsModule
    {
        public const int MaxPageSize = 500;

        public const string ManualReason = "Elle Eklendi";

        private static string? Clean(string? note) => string.IsNullOrWhiteSpace(note) ? null : note.Trim();

        private static (DateTimeOffset TimeUtc, string? Direction, string? Error) ValidateManual(ManualLogRequest request, TimeProvider time)
        {
            if (request.Time is null) return (default, null, "Zaman gereklidir.");

            var direction = string.IsNullOrWhiteSpace(request.Direction) || request.Direction == DeviceDirections.Both ? null : request.Direction;
            if (direction is not null && direction is not (DeviceDirections.In or DeviceDirections.Out))
            {
                return (default, null, "Yön In, Out veya boş olmalıdır.");
            }

            var local = DateTime.SpecifyKind(request.Time.Value, DateTimeKind.Unspecified);
            var utc = new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(local, time.LocalTimeZone), TimeSpan.Zero);
            if (utc > time.GetUtcNow().AddMinutes(5)) return (default, null, "Gelecekteki bir zaman girilemez.");

            return (utc, direction, null);
        }

        public static IServiceCollection AddLogsFeature(this IServiceCollection services)
        {
            services.AddSingleton<AccessLogRepository>();
            return services;
        }

        // Geçiş logları uç noktaları (yalnızca yönetici girişi ile)
        public static RouteGroupBuilder MapLogEndpoints(this RouteGroupBuilder api)
        {
            // Tüm loglar (geriye dönük uyumluluk). Panel artık /logs/query kullanıyor.
            api.MapGet("/logs", (AccessLogRepository logs) => Results.Ok(logs.GetAll()));

            // Sayfalı ve filtreli sorgu.
            // Örn: /api/logs/query?page=2&pageSize=15&search=ali&status=denied&from=2026-12-01&to=2026-12-15
            // status: granted | denied, from/to: yerel gün (dahil), all=true: sayfalama yok (CSV için)
            api.MapGet("/logs/query", (
                int? page,
                int? pageSize,
                string? search,
                string? status,
                [FromQuery(Name = "from")] DateOnly? fromDate,
                [FromQuery(Name = "to")] DateOnly? toDate,
                string? cardUid,
                bool? all,
                AccessLogRepository logs,
                TimeProvider time) =>
            {
                var zone = time.LocalTimeZone;
                var query = new LogQuery(
                    Search: search,
                    Granted: status switch { "granted" => (bool?)true, "denied" => false, _ => null },
                    FromUtc: fromDate is { } f ? (DateTimeOffset?)LocalDays.StartUtc(f, zone) : null,
                    ToUtc: toDate is { } t ? (DateTimeOffset?)LocalDays.StartUtc(t.AddDays(1), zone) : null,
                    CardUid: cardUid,
                    Page: Math.Max(1, page ?? 1),
                    PageSize: Math.Clamp(pageSize ?? 15, 1, MaxPageSize),
                    All: all == true);

                var (items, total) = logs.Query(query);
                return Results.Ok(new { items, total, page = query.Page, pageSize = query.PageSize });
            });

            // Özet kartlar: toplam kayıt, bugün onaylanan ve reddedilen
            api.MapGet("/logs/stats", (AccessLogRepository logs, TimeProvider time) =>
            {
                var today = LocalDays.Today(time);
                var zone = time.LocalTimeZone;
                return Results.Ok(logs.GetStats(LocalDays.StartUtc(today, zone), LocalDays.StartUtc(today.AddDays(1), zone)));
            });

            // Elle kayıt ekleme: kartını unutan ya da okutmayı atlayan kişi için
            api.MapPost("/logs/manual", (ManualLogRequest request, HttpContext http, UserRepository users, AccessLogRepository logs, TimeProvider time) =>
            {
                if (string.IsNullOrWhiteSpace(request.CardUid)) return Results.BadRequest(new { message = "Kişi seçilmelidir." });
                var user = users.FindByCardUid(request.CardUid.Trim());
                if (user is null) return Results.BadRequest(new { message = "Bu karta kayıtlı kişi bulunamadı." });

                var (timeUtc, direction, error) = ValidateManual(request, time);
                if (error is not null) return Results.BadRequest(new { message = error });

                var id = logs.Add(user.CardUid, user.UserId, true, ManualReason, timeUtc, direction: direction,
                    isManual: true, note: Clean(request.Note), editedBy: AdminClaims.UsernameOf(http.User));
                return Results.Ok(new { logId = id });
            }).Audited("Elle kayıt eklendi");

            // Elle düzeltme: kaydın zamanı, yönü ve notu değiştirilebilir
            api.MapPut("/logs/{id:long}", (long id, ManualLogRequest request, HttpContext http, AccessLogRepository logs, TimeProvider time) =>
            {
                if (logs.Find(id) is null) return Results.NotFound();

                var (timeUtc, direction, error) = ValidateManual(request, time);
                if (error is not null) return Results.BadRequest(new { message = error });

                logs.UpdateManual(id, timeUtc, direction, Clean(request.Note), AdminClaims.UsernameOf(http.User));
                return Results.Ok(new { success = true });
            }).Audited("Kayıt düzeltildi");

            // Hatalı okutmayı silme
            api.MapDelete("/logs/{id:long}", (long id, AccessLogRepository logs) =>
                logs.Delete(id) > 0 ? Results.Ok() : Results.NotFound())
                .Audited("Kayıt silindi");

            // Sistemdeki tüm geçiş loglarını sıfırlar
            api.MapPost("/logs/clear", (AccessLogRepository logs) =>
            {
                logs.Clear();
                return Results.Ok();
            }).Audited("Geçiş kayıtları silindi");

            return api;
        }
    }
}
