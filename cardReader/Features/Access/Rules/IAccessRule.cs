using CardReaderAPI.Features.Users;

namespace CardReaderAPI.Features.Access.Rules
{
    // Bir geçiş isteği hakkında kuralların ihtiyaç duyduğu bilgiler
    public sealed record AccessContext(string CardUid, AccessUser? User, DateTimeOffset LocalNow);

    public sealed record RuleResult(bool Allowed, string? DenyReason)
    {
        public static readonly RuleResult Pass = new(true, null);
        public static RuleResult Deny(string reason) => new(false, reason);
    }

    // Yeni bir geçiş kuralı eklemek için bu arayüzü uygulayan bir sınıf yazıp
    // AccessModule içinde kaydetmek yeterlidir. Kurallar Order'a göre sırayla çalışır,
    // ilk reddeden kural kararı belirler.
    public interface IAccessRule
    {
        int Order { get; }
        RuleResult Evaluate(AccessContext context);
    }
}
