using CardReaderAPI.AppSettings;
using CardReaderAPI.Features.Devices;
using CardReaderAPI.Features.Groups;
using CardReaderAPI.Features.Holidays;
using CardReaderAPI.Features.Leaves;
using CardReaderAPI.Features.Logs;
using CardReaderAPI.Features.Users;
using CardReaderAPI.Infrastructure;
using Microsoft.Extensions.Options;

namespace CardReaderAPI.Features.Reports
{
    public static class AttendanceStatus
    {
        public const string Present = "Geldi";
        public const string Late = "Geç";
        public const string Absent = "Gelmedi";
        public const string OnLeave = "İzinli";
    }

    // Bir kişinin bir vardiya günündeki puantaj satırı. Saatler UTC gönderilir.
    // Gelmedi / İzinli satırlarında giriş-çıkış boştur.
    public sealed record AttendanceRow(
        DateOnly Date,
        string Name,
        string CardUid,
        DateTime? FirstAccess,
        DateTime? LastAccess,
        int DurationMinutes,
        int ReadCount,
        int LateMinutes,
        bool IsLate,
        string Status = AttendanceStatus.Present,
        string? LeaveType = null,
        bool MissingExit = false);

    public readonly record struct ShiftHours(TimeSpan Start, TimeSpan End);

    public sealed record AttendanceSummary(
        string Name,
        string CardUid,
        int DaysPresent,
        int TotalMinutes,
        int LateDays,
        int AbsentDays = 0,
        int LeaveDays = 0,
        int MissingExitDays = 0);

    public sealed record AttendanceReport(
        DateOnly From,
        DateOnly To,
        List<AttendanceRow> Rows,
        List<AttendanceSummary> Summary);

    // Bugünün özeti: gelmeyenler, izinliler, çıkışı eksik olanlar (dün ve bugün)
    public sealed record TodayOverview(DateOnly Date, List<AttendanceRow> Absent, List<AttendanceRow> OnLeave, List<AttendanceRow> MissingExit);

    // Giriş = günün ilk onaylı giriş okutması, çıkış = son onaylı çıkış okutması.
    // Yönü tanımlı olmayan (tek) okuyucularda her okutma hem giriş hem çıkış sayılır.
    // Mesai gece yarısını aşıyorsa (ör. 10:00-04:00) gece okutmaları bir önceki vardiya gününe yazılır.
    // Kullanıcının grubu varsa vardiya, çalışma günleri ve geç kalma grubun saatlerine göre hesaplanır.
    //
    // Devamsızlık: aktif kullanıcının çalışma gününde (tatil değil, izinli değil) hiç onaylı okutması yoksa "Gelmedi".
    // Bugün için ancak mesai başlangıcı + tolerans geçtikten sonra yazılır. Kullanıcı eklendiği günden sonra sayılır.
    // Eksik çıkış: vardiya bittiği halde çıkış görünmüyor (tek okuyucuda tek okutma, yönlü okuyucuda son okutma giriş).
    public sealed class AttendanceService
    {
        private readonly AccessLogRepository _logs;
        private readonly GroupRepository _groups;
        private readonly UserRepository _users;
        private readonly LeaveRepository _leaves;
        private readonly HolidayRepository _holidays;
        private readonly AccessOptions _access;
        private readonly AttendanceOptions _attendance;
        private readonly TimeProvider _time;

        public AttendanceService(
            AccessLogRepository logs,
            GroupRepository groups,
            UserRepository users,
            LeaveRepository leaves,
            HolidayRepository holidays,
            IOptions<AccessOptions> access,
            IOptions<AttendanceOptions> attendance,
            TimeProvider time)
        {
            _logs = logs;
            _groups = groups;
            _users = users;
            _leaves = leaves;
            _holidays = holidays;
            _access = access.Value;
            _attendance = attendance.Value;
            _time = time;
        }

        public static DateOnly ShiftDateOf(DateTime localTime, TimeSpan workStart, TimeSpan workEnd)
        {
            var date = DateOnly.FromDateTime(localTime);
            var overnight = workStart > workEnd;
            return overnight && localTime.TimeOfDay <= workEnd ? date.AddDays(-1) : date;
        }

        private static DateTime ShiftEnd(DateOnly shiftDate, ShiftHours hours)
        {
            var end = shiftDate.ToDateTime(TimeOnly.FromTimeSpan(hours.End));
            return hours.Start > hours.End ? end.AddDays(1) : end;
        }

        public AttendanceReport GetReport(DateOnly firstDay, DateOnly lastDay)
        {
            var zone = _time.LocalTimeZone;
            var nowLocal = _time.GetLocalNow().DateTime;
            var today = DateOnly.FromDateTime(nowLocal);

            var groups = _groups.GetAll().ToDictionary(g => g.GroupId);
            ShiftHours HoursOf(long? groupId) =>
                groupId is { } id && groups.TryGetValue(id, out var grp)
                    ? new ShiftHours(grp.WorkStart, grp.WorkEnd)
                    : new ShiftHours(_access.WorkStart, _access.WorkEnd);

            var leaves = _leaves.Query(firstDay, lastDay)
                .GroupBy(l => l.UserId)
                .ToDictionary(g => g.Key, g => g.ToList());
            string? LeaveTypeOn(long? userId, DateOnly day) =>
                userId is { } id && leaves.TryGetValue(id, out var list)
                    ? list.FirstOrDefault(l => l.StartDate <= day && l.EndDate >= day)?.Type
                    : null;

            // --- Gelinen günler ---
            var fromUtc = LocalDays.StartUtc(firstDay.AddDays(-1), zone);
            var toUtc = LocalDays.StartUtc(lastDay.AddDays(2), zone);

            var accesses = _logs.GetGrantedBetween(fromUtc, toUtc)
                .Select(a =>
                {
                    var local = TimeZoneInfo.ConvertTimeFromUtc(a.AccessTimeUtc, zone);
                    var hours = HoursOf(a.GroupId);
                    return new { Access = a, Local = local, Hours = hours, ShiftDate = ShiftDateOf(local, hours.Start, hours.End) };
                })
                .Where(x => x.ShiftDate >= firstDay && x.ShiftDate <= lastDay);

            var presentKeys = new HashSet<(long UserId, DateOnly Date)>();
            var rows = new List<AttendanceRow>();

            foreach (var g in accesses.GroupBy(x => new { x.ShiftDate, PersonKey = x.Access.UserId?.ToString() ?? "card:" + x.Access.CardUid }))
            {
                // Yönlü okuyucularda giriş için ilk "Out olmayan", çıkış için son "In olmayan" okutma alınır
                var first = g.FirstOrDefault(x => x.Access.Direction != DeviceDirections.Out) ?? g.First();
                var last = g.LastOrDefault(x => x.Access.Direction != DeviceDirections.In) ?? g.Last();
                var userId = first.Access.UserId;
                if (userId is { } uid) presentKeys.Add((uid, g.Key.ShiftDate));

                var name = first.Access.FirstName is null ? "Tanımsız" : $"{first.Access.FirstName} {first.Access.LastName}";
                var shiftStart = g.Key.ShiftDate.ToDateTime(TimeOnly.FromTimeSpan(first.Hours.Start));
                var lateMinutes = Math.Max(0, (int)(first.Local - shiftStart).TotalMinutes);
                var isLate = lateMinutes > _attendance.LateToleranceMinutes;

                var shiftEnded = nowLocal > ShiftEnd(g.Key.ShiftDate, first.Hours);
                var directional = g.Where(x => x.Access.Direction is DeviceDirections.In or DeviceDirections.Out).ToList();
                var missingExit = shiftEnded && (directional.Count > 0
                    ? directional[^1].Access.Direction == DeviceDirections.In
                    : g.Count() == 1);

                rows.Add(new AttendanceRow(
                    g.Key.ShiftDate,
                    name,
                    last.Access.CardUid,
                    first.Access.AccessTimeUtc,
                    last.Access.AccessTimeUtc,
                    Math.Max(0, (int)(last.Access.AccessTimeUtc - first.Access.AccessTimeUtc).TotalMinutes),
                    g.Count(),
                    lateMinutes,
                    isLate,
                    isLate ? AttendanceStatus.Late : AttendanceStatus.Present,
                    LeaveTypeOn(userId, g.Key.ShiftDate),
                    missingExit));
            }

            // --- Gelinmeyen ve izinli günler ---
            var holidays = _holidays.GetAll().Select(h => h.Date).ToHashSet();
            var lastCountedDay = lastDay < today ? lastDay : today;

            foreach (var user in _users.GetForReport().Where(u => u.IsActive))
            {
                var group = user.GroupId is { } gid && groups.TryGetValue(gid, out var gg) ? gg : null;
                var hours = HoursOf(user.GroupId);
                var firstCounted = user.CreatedUtc is { } created
                    ? DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(created, zone)).AddDays(1)
                    : DateOnly.MinValue;

                for (var day = firstDay; day <= lastCountedDay; day = day.AddDays(1))
                {
                    if (day < firstCounted || holidays.Contains(day) || presentKeys.Contains((user.UserId, day))) continue;

                    var isoDay = AccessGroup.IsoDay(day.DayOfWeek);
                    var workDays = group?.Days ?? _attendance.WorkDayNumbers;
                    if (!workDays.Contains(isoDay)) continue;

                    var leaveType = LeaveTypeOn(user.UserId, day);
                    if (leaveType is not null)
                    {
                        rows.Add(new AttendanceRow(day, user.Name, user.CardUid, null, null, 0, 0, 0, false, AttendanceStatus.OnLeave, leaveType));
                        continue;
                    }

                    // Bugün: mesai başlangıcı + tolerans geçmediyse henüz gelmedi sayılmaz
                    var deadline = day.ToDateTime(TimeOnly.FromTimeSpan(hours.Start)).AddMinutes(_attendance.LateToleranceMinutes);
                    if (day == today && nowLocal <= deadline) continue;

                    rows.Add(new AttendanceRow(day, user.Name, user.CardUid, null, null, 0, 0, 0, false, AttendanceStatus.Absent));
                }
            }

            rows = rows
                .OrderBy(r => r.Date)
                .ThenBy(r => r.Name, StringComparer.CurrentCulture)
                .ToList();

            var summary = rows
                .GroupBy(r => new { r.Name, r.CardUid })
                .Select(g => new AttendanceSummary(
                    g.Key.Name,
                    g.Key.CardUid,
                    g.Count(r => r.ReadCount > 0),
                    g.Sum(r => r.DurationMinutes),
                    g.Count(r => r.IsLate),
                    g.Count(r => r.Status == AttendanceStatus.Absent),
                    g.Count(r => r.Status == AttendanceStatus.OnLeave),
                    g.Count(r => r.MissingExit)))
                .OrderBy(s => s.Name, StringComparer.CurrentCulture)
                .ToList();

            return new AttendanceReport(firstDay, lastDay, rows, summary);
        }

        public TodayOverview GetToday()
        {
            var today = LocalDays.Today(_time);
            var report = GetReport(today.AddDays(-1), today);
            return new TodayOverview(
                today,
                report.Rows.Where(r => r.Date == today && r.Status == AttendanceStatus.Absent).ToList(),
                report.Rows.Where(r => r.Date == today && r.Status == AttendanceStatus.OnLeave).ToList(),
                report.Rows.Where(r => r.MissingExit).ToList());
        }
    }
}
