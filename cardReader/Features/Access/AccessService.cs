using CardReaderAPI.Features.Access.Events;
using CardReaderAPI.Features.Access.Rules;
using CardReaderAPI.Features.Devices;
using CardReaderAPI.Features.Logs;
using CardReaderAPI.Features.Users;

namespace CardReaderAPI.Features.Access
{
    // UserName: cihaz ekranında gösterilebilsin diye (kayıtsız kartta null)
    public sealed record AccessDecision(bool Granted, string Message, string? UserName = null)
    {
        public const string GrantedMessage = "Onay";
        public const string OfflineGranted = "Çevrimdışı Onay";
        public const string OfflineDenied = "Çevrimdışı Ret";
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

        public AccessDecision Evaluate(string cardUid, AccessDevice? device = null)
        {
            var user = _users.FindByCardUid(cardUid);
            var context = new AccessContext(cardUid, user, device, _time.GetLocalNow());

            var decision = new AccessDecision(true, AccessDecision.GrantedMessage, user?.FullName);
            foreach (var rule in _rules)
            {
                var result = rule.Evaluate(context);
                if (!result.Allowed)
                {
                    decision = new AccessDecision(false, result.DenyReason ?? "Reddedildi", user?.FullName);
                    break;
                }
            }

            Record(cardUid, user, device, decision.Granted, decision.Message, _time.GetUtcNow());
            return decision;
        }

        // Cihazın sunucuya ulaşamadığı sırada kendi listesiyle verdiği kararı kaydeder
        // timeUnknown: cihaz arada yeniden başladığı için gerçek zaman bilinmiyor (gönderim anı yazılır)
        public void RecordOffline(string cardUid, AccessDevice device, bool granted, DateTimeOffset timeUtc, bool timeUnknown = false)
        {
            var user = _users.FindByCardUid(cardUid);
            var reason = granted ? AccessDecision.OfflineGranted : AccessDecision.OfflineDenied;
            if (timeUnknown) reason += " (saat belirsiz)";
            Record(cardUid, user, device, granted, reason, timeUtc);
        }

        private void Record(string cardUid, AccessUser? user, AccessDevice? device, bool granted, string reason, DateTimeOffset timeUtc)
        {
            // Karar nedeni, cihaz ve yönüyle birlikte AccessLogs tablosuna kaydedilir
            _logs.Add(cardUid, user?.UserId, granted, reason, timeUtc, device?.DeviceId, device?.Direction);

            _events.Publish(new AccessDecidedEvent(cardUid, user?.FullName, granted, reason, timeUtc, device?.Name));
        }
    }
}
