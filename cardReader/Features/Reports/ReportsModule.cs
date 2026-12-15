using CardReaderAPI.AppSettings;
using CardReaderAPI.Features.Logs;
using CardReaderAPI.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace CardReaderAPI.Features.Reports
{
    public static class ReportsModule
    {
        public const int MaxRangeDays = 366;

        public static IServiceCollection AddReportsFeature(this IServiceCollection services, IConfiguration configuration)
        {
            services.Configure<AttendanceOptions>(configuration.GetSection(AttendanceOptions.SectionName));
            services.AddSingleton<AttendanceService>();
            return services;
        }

        // Tarih aralığını doğrular (boşsa bu ayın başından bugüne)
        private static (DateOnly Start, DateOnly End, string? Error) Range(DateOnly? fromDate, DateOnly? toDate, TimeProvider time)
        {
            var today = LocalDays.Today(time);
            var start = fromDate ?? new DateOnly(today.Year, today.Month, 1);
            var end = toDate ?? today;

            if (end < start) return (start, end, "Bitiş tarihi başlangıçtan önce olamaz.");
            if (end.DayNumber - start.DayNumber > MaxRangeDays) return (start, end, $"En fazla {MaxRangeDays} günlük rapor alınabilir.");
            return (start, end, null);
        }

        public static RouteGroupBuilder MapReportEndpoints(this RouteGroupBuilder api)
        {
            // Örn: /api/reports/attendance?from=2026-12-01&to=2026-12-31
            api.MapGet("/reports/attendance", (
                [FromQuery(Name = "from")] DateOnly? fromDate,
                [FromQuery(Name = "to")] DateOnly? toDate,
                AttendanceService attendance,
                TimeProvider time) =>
            {
                var (start, end, error) = Range(fromDate, toDate, time);
                return error is not null
                    ? Results.BadRequest(new { message = error })
                    : Results.Ok(attendance.GetReport(start, end));
            });

            // Aynı rapor Excel dosyası olarak ("Özet" ve "Günlük" sayfaları)
            api.MapGet("/reports/attendance.xlsx", (
                [FromQuery(Name = "from")] DateOnly? fromDate,
                [FromQuery(Name = "to")] DateOnly? toDate,
                AttendanceService attendance,
                TimeProvider time) =>
            {
                var (start, end, error) = Range(fromDate, toDate, time);
                if (error is not null) return Results.BadRequest(new { message = error });

                var report = attendance.GetReport(start, end);
                return Results.File(AttendanceExcel.Build(report, time.LocalTimeZone), AttendanceExcel.ContentType, AttendanceExcel.FileName(report));
            });

            // Bugün: gelmeyenler, izinliler, çıkışı eksik olanlar
            api.MapGet("/reports/today", (AttendanceService attendance) => Results.Ok(attendance.GetToday()));

            // Şu an içeride olanlar: son 24 saatte son yönlü (giriş/çıkış) onaylı geçişi giriş olan kişiler.
            // Yalnızca yönü Giriş/Çıkış olarak tanımlanmış cihazlar kullanılıyorsa anlamlıdır.
            api.MapGet("/reports/present", (AccessLogRepository logs, TimeProvider time) =>
                Results.Ok(logs.GetPresent(time.GetUtcNow().AddHours(-24))));

            return api;
        }
    }
}
