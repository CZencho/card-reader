using CardReaderAPI.Features.Access.Events;
using CardReaderAPI.Features.Access.Rules;
using CardReaderAPI.Features.Logs;
using CardReaderAPI.Features.Users;

namespace CardReaderAPI.Features.Access
{
    public sealed record AccessDecision(bool Granted, string Message)
    {
        public const string GrantedMessage = "Onay";
    }

    // Kart okutulduğunda kuralları sırayla çalıştırır, kararı loglar, olayı yayınlar ve kararı döndürür
    public sealed class AccessService
    {
        private readonly UserRepository _users;
        private readonly AccessLogRepository _logs;
        private readonly IReadOnlyList<IAccessRule> _rules;
        private readonly AccessEventQueue _events;
        private readonly TimeProvider _time;

        public AccessService(
            UserRepository users,
            AccessLogRepository logs,
            IEnumerable<IAccessRule> rules,
            AccessEventQueue events,
            TimeProvider time)
        {
            _users = users;
            _logs = logs;
            _rules = rules.OrderBy(r => r.Order).ToList();
            _events = events;
            _time = time;
        }

        public AccessDecision Evaluate(string cardUid)
        {
            var user = _users.FindByCardUid(cardUid);
            var context = new AccessContext(cardUid, user, _time.GetLocalNow());

            var decision = new AccessDecision(true, AccessDecision.GrantedMessage);
            foreach (var rule in _rules)
            {
                var result = rule.Evaluate(context);
                if (!result.Allowed)
                {
                    decision = new AccessDecision(false, result.DenyReason ?? "Reddedildi");
                    break;
                }
            }

            // Onay veya ret durumu nedeniyle birlikte AccessLogs tablosuna kaydedilir
            var nowUtc = _time.GetUtcNow();
            _logs.Add(cardUid, user?.UserId, decision.Granted, decision.Message, nowUtc);

            _events.Publish(new AccessDecidedEvent(cardUid, user?.FullName, decision.Granted, decision.Message, nowUtc));
            return decision;
        }
    }
}
