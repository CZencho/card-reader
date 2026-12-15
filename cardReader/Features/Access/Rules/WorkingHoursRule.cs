using CardReaderAPI.AppSettings;
using Microsoft.Extensions.Options;

namespace CardReaderAPI.Features.Access.Rules
{
    // Mesai saatleri dışında reddeder. Başlangıç bitişten büyükse (ör. 10:00 - 04:00)
    // aralık gece yarısını aşıyor kabul edilir.
    public sealed class WorkingHoursRule : IAccessRule
    {
        public const string DenyReason = "Mesai Dışı";

        private readonly AccessOptions _options;

        public WorkingHoursRule(IOptions<AccessOptions> options)
        {
            _options = options.Value;
        }

        public int Order => 200;

        public RuleResult Evaluate(AccessContext context)
        {
            var now = context.LocalNow.TimeOfDay;
            var start = _options.WorkStart;
            var end = _options.WorkEnd;

            var isWithinWorkingHours = start <= end
                ? (now >= start && now <= end)
                : (now >= start || now <= end);

            return isWithinWorkingHours ? RuleResult.Pass : RuleResult.Deny(DenyReason);
        }
    }
}
