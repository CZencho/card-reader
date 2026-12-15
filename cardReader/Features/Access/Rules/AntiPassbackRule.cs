using CardReaderAPI.AppSettings;
using CardReaderAPI.Features.Devices;
using CardReaderAPI.Features.Logs;
using Microsoft.Extensions.Options;

namespace CardReaderAPI.Features.Access.Rules
{
    // Aynı yönde art arda geçişi engeller: içerideyken giriş okuyucusuna, dışarıdayken çıkış okuyucusuna
    // okutulan kart reddedilir. Kartın başkasına uzatılmasını önler.
    // Access:AntiPassback açıkken ve yalnızca yönü Giriş/Çıkış olan cihazlarda çalışır.
    public sealed class AntiPassbackRule : IAccessRule
    {
        public const string AlreadyInside = "Zaten İçeride";
        public const string AlreadyOutside = "Zaten Dışarıda";

        private readonly IOptionsMonitor<AccessOptions> _options;
        private readonly AccessLogRepository _logs;

        public AntiPassbackRule(IOptionsMonitor<AccessOptions> options, AccessLogRepository logs)
        {
            _options = options;
            _logs = logs;
        }

        public int Order => 210;

        public RuleResult Evaluate(AccessContext context)
        {
            var options = _options.CurrentValue;
            if (!options.AntiPassback || context.User is null || context.Device is null) return RuleResult.Pass;

            var direction = context.Device.Direction;
            if (direction is not (DeviceDirections.In or DeviceDirections.Out)) return RuleResult.Pass;

            var since = context.LocalNow.ToUniversalTime().AddHours(-options.AntiPassbackResetHours);
            var last = _logs.GetLastDirection(context.User.UserId, since);
            if (last != direction) return RuleResult.Pass;

            return RuleResult.Deny(direction == DeviceDirections.In ? AlreadyInside : AlreadyOutside);
        }
    }
}
