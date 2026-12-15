using CardReaderAPI.AppSettings;
using CardReaderAPI.Features.Logs;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace CardReaderAPI.Features.Reports
{
    // Bir kişinin bir vardiya günündeki puantaj satırı. Saatler UTC gönderilir.
    public sealed record AttendanceRow(
        DateOnly Date,
        string Name,
        string CardUid,
        DateTime FirstAccess,
        DateTime LastAccess,
        int DurationMinutes,
        int ReadCount,
        int LateMinutes,
        bool IsLate);

    public sealed record AttendanceSummary(
        string Name,
        string CardUid,
        int DaysPresent,
        int TotalMinutes,
        int LateDays);

    public sealed record AttendanceReport(
        DateOnly From,
        DateOnly To,
        List<AttendanceRow> Rows,
        List<AttendanceSummary> Summary);

    // Tek okuyucu olduğu için giriş = günün ilk onaylı okutması, çıkış = son onaylı okutma kabul edilir.
    // Mesai gece yarısını aşıyorsa (ör. 10:00-04:00) gece okutmaları bir önceki vardiya gününe yazılır.
    public sealed class AttendanceService
    {
        private readonly AccessLogRepository _logs;
        private readonly AccessOptions _access;
        private readonly AttendanceOptions _attendance;
        private readonly TimeProvider _time;

        public AttendanceService(
            AccessLogRepository logs,
            IOptions<AccessOptions> access,
            IOptions<AttendanceOptions> attendance,
            TimeProvider time)
        {
            _logs = logs;
            _access = access.Value;
            _attendance = attendance.Value;
            _time = time;
        }

        public DateOnly ShiftDateOf(DateTime localTime)
        {
            var date = DateOnly.FromDateTime(localTime);
            var overnight = _access.WorkStart > _access.WorkEnd;
            return overnight && localTime.TimeOfDay <= _access.WorkEnd ? date.AddDays(-1) : date;
        }

        public AttendanceReport GetReport(DateOnly firstDay, DateOnly lastDay)
        {
            var zone = _time.LocalTimeZone;

            // Gece vardiyalarını kaçırmamak için aralık iki yandan genişletilip sonra vardiya gününe göre süzülür
            var fromUtc = new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(firstDay.AddDays(-1).ToDateTime(TimeOnly.MinValue), zone), TimeSpan.Zero);
            var toUtc = new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(lastDay.AddDays(2).ToDateTime(TimeOnly.MinValue), zone), TimeSpan.Zero);

            var accesses = _logs.GetGrantedBetween(fromUtc, toUtc)
                .Select(a => new
                {
                    Access = a,
                    Local = TimeZoneInfo.ConvertTimeFromUtc(a.AccessTimeUtc, zone),
                })
                .Select(x => new { x.Access, x.Local, ShiftDate = ShiftDateOf(x.Local) })
                .Where(x => x.ShiftDate >= firstDay && x.ShiftDate <= lastDay);

            var rows = accesses
                .GroupBy(x => new
                {
                    x.ShiftDate,
                    PersonKey = x.Access.UserId?.ToString() ?? "card:" + x.Access.CardUid,
                })
                .Select(g =>
                {
                    var first = g.First();
                    var last = g.Last();
                    var name = first.Access.FirstName is null
                        ? "Tanımsız"
                        : $"{first.Access.FirstName} {first.Access.LastName}";

                    var shiftStart = g.Key.ShiftDate.ToDateTime(TimeOnly.FromTimeSpan(_access.WorkStart));
                    var lateMinutes = Math.Max(0, (int)(first.Local - shiftStart).TotalMinutes);

                    return new AttendanceRow(
                        g.Key.ShiftDate,
                        name,
                        last.Access.CardUid,
                        first.Access.AccessTimeUtc,
                        last.Access.AccessTimeUtc,
                        (int)(last.Access.AccessTimeUtc - first.Access.AccessTimeUtc).TotalMinutes,
                        g.Count(),
                        lateMinutes,
                        lateMinutes > _attendance.LateToleranceMinutes);
                })
                .OrderBy(r => r.Date)
                .ThenBy(r => r.Name, StringComparer.CurrentCulture)
                .ToList();

            var summary = rows
                .GroupBy(r => new { r.Name, r.CardUid })
                .Select(g => new AttendanceSummary(
                    g.Key.Name,
                    g.Key.CardUid,
                    g.Count(),
                    g.Sum(r => r.DurationMinutes),
                    g.Count(r => r.IsLate)))
                .OrderBy(s => s.Name, StringComparer.CurrentCulture)
                .ToList();

            return new AttendanceReport(firstDay, lastDay, rows, summary);
        }
    }

    public static class ReportsModule
    {
        public const int MaxRangeDays = 366;

        public static IServiceCollection AddReportsFeature(this IServiceCollection services, IConfiguration configuration)
        {
            services.Configure<AttendanceOptions>(configuration.GetSection(AttendanceOptions.SectionName));
            services.AddSingleton<AttendanceService>();
            return services;
        }

        public static RouteGroupBuilder MapReportEndpoints(this RouteGroupBuilder api)
        {
            // Örn: /api/reports/attendance?from=2026-12-01&to=2026-12-31 (boşsa bu ayın başından bugüne)
            api.MapGet("/reports/attendance", (
                [FromQuery(Name = "from")] DateOnly? fromDate,
                [FromQuery(Name = "to")] DateOnly? toDate,
                AttendanceService attendance,
                TimeProvider time) =>
            {
                var today = DateOnly.FromDateTime(time.GetLocalNow().DateTime);
                var start = fromDate ?? new DateOnly(today.Year, today.Month, 1);
                var end = toDate ?? today;

                if (end < start)
                {
                    return Results.BadRequest(new { message = "Bitiş tarihi başlangıçtan önce olamaz." });
                }
                if (end.DayNumber - start.DayNumber > MaxRangeDays)
                {
                    return Results.BadRequest(new { message = $"En fazla {MaxRangeDays} günlük rapor alınabilir." });
                }

                return Results.Ok(attendance.GetReport(start, end));
            });

            return api;
        }
    }
}
