using CardReaderAPI.AppSettings;
using CardReaderAPI.Features.Groups;
using Microsoft.Extensions.Options;

namespace CardReaderAPI.Features.Access.Rules
{
    // Mesai saatleri dışında reddeder. Kullanıcının grubu varsa grubun saatleri ve çalışma günleri,
    // yoksa genel ayar (varsayılan 10:00 - 04:00, her gün) kullanılır.
    // Başlangıç bitişten büyükse (ör. 22:00 - 06:00) aralık gece yarısını aşıyor kabul edilir;
    // gece saatleri vardiyanın başladığı güne sayılır.
    public sealed class WorkingHoursRule : IAccessRule
    {
        public const string DenyReason = "Mesai Dışı";

        private readonly AccessOptions _options;
        private readonly GroupRepository _groups;

        public WorkingHoursRule(IOptions<AccessOptions> options, GroupRepository groups)
        {
            _options = options.Value;
            _groups = groups;
        }

        public int Order => 200;

        public RuleResult Evaluate(AccessContext context)
        {
            var group = context.User?.GroupId is { } groupId ? _groups.Find(groupId) : null;
            var start = group?.WorkStart ?? _options.WorkStart;
            var end = group?.WorkEnd ?? _options.WorkEnd;

            var now = context.LocalNow.TimeOfDay;
            var overnight = start > end;
            var isWithinWorkingHours = overnight
                ? (now >= start || now <= end)
                : (now >= start && now <= end);

            if (!isWithinWorkingHours) return RuleResult.Deny(DenyReason);

            if (group is not null)
            {
                var shiftDay = overnight && now <= end
                    ? context.LocalNow.AddDays(-1).DayOfWeek
                    : context.LocalNow.DayOfWeek;
                if (!group.AllowsDay(shiftDay)) return RuleResult.Deny(DenyReason);
            }

            return RuleResult.Pass;
        }
    }
}
