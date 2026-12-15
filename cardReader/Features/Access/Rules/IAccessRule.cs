using CardReaderAPI.Features.Users;

namespace CardReaderAPI.Features.Access.Rules
{
    // Bir geçiş isteği hakkında kuralların ihtiyaç duyduğu bilgiler
    public sealed record AccessContext(string CardUid, AccessUser? User, DateTimeOffset LocalNow)
    {
        // Yerel takvim günü
        public DateOnly Today => DateOnly.FromDateTime(LocalNow.DateTime);
    }

    public sealed record RuleResult(bool Allowed, string? DenyReason)
    {
        public static readonly RuleResult Pass = new(true, null);
        public static RuleResult Deny(string reason) => new(false, reason);
    }

    // Yeni bir geçiş kuralı eklemek için bu arayüzü uygulayan bir sınıf yazıp
    // ilgili modülde AddSingleton<IAccessRule, ...>() ile kaydetmek yeterlidir.
    // Kurallar Order'a göre sırayla çalışır, ilk reddeden kural kararı belirler.
    //
    // Mevcut sıra:
    //   100 CardRegisteredRule  Yetkisiz Kart
    //   150 UserActiveRule      Pasif Kart
    //   160 CardExpiryRule      Süresi Dolmuş
    //   190 HolidayRule         Tatil Günü     (Holidays modülü)
    //   200 WorkingHoursRule    Mesai Dışı
    public interface IAccessRule
    {
        int Order { get; }
        RuleResult Evaluate(AccessContext context);
    }
}
