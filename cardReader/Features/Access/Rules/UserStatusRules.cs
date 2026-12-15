namespace CardReaderAPI.Features.Access.Rules
{
    // Pasife alınmış kartları (kayıp, çalıntı, ayrılan personel) reddeder.
    // Kullanıcı silinmediği için geçmiş kayıtları korunur.
    public sealed class UserActiveRule : IAccessRule
    {
        public const string DenyReason = "Pasif Kart";

        public int Order => 150;

        public RuleResult Evaluate(AccessContext context) =>
            context.User is { IsActive: false } ? RuleResult.Deny(DenyReason) : RuleResult.Pass;
    }

    // Son geçerlilik günü geçmiş kartları (misafir, stajyer) reddeder. O gün dahil geçerlidir.
    public sealed class CardExpiryRule : IAccessRule
    {
        public const string DenyReason = "Süresi Dolmuş";

        public int Order => 160;

        public RuleResult Evaluate(AccessContext context) =>
            context.User?.ValidUntil is { } validUntil && context.Today > validUntil
                ? RuleResult.Deny(DenyReason)
                : RuleResult.Pass;
    }
}
