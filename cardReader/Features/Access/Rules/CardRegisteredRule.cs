namespace CardReaderAPI.Features.Access.Rules
{
    // Kart sistemde kayıtlı bir kullanıcıya ait değilse reddeder
    public sealed class CardRegisteredRule : IAccessRule
    {
        public const string DenyReason = "Yetkisiz Kart";

        public int Order => 100;

        public RuleResult Evaluate(AccessContext context) =>
            context.User is null ? RuleResult.Deny(DenyReason) : RuleResult.Pass;
    }
}
