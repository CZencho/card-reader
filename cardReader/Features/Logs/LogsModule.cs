using CardReaderAPI.Features.Audit;
using CardReaderAPI.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace CardReaderAPI.Features.Logs
{
    public static class LogsModule
    {
        public const int MaxPageSize = 500;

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
