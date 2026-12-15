using CardReaderAPI.Features.Devices;
using CardReaderAPI.Features.Users;

namespace CardReaderAPI.Features.Access.Rules
{
    // Bir geçiş isteği hakkında kuralların ihtiyaç duyduğu bilgiler
    // Device: okutmanın yapıldığı cihaz (anahtarsız eski firmware ise null)
    public sealed record AccessContext(string CardUid, AccessUser? User, AccessDevice? Device, DateTimeOffset LocalNow)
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
    //   170 DoorPermissionRule  Kapı Yetkisi Yok  (Groups modülü)
    //   190 HolidayRule         Tatil Günü        (Holidays modülü)
    //   200 WorkingHoursRule    Mesai Dışı        (grup varsa grubun saat ve günleri)
    //   210 AntiPassbackRule    Zaten İçeride / Zaten Dışarıda
    public interface IAccessRule
    {
        int Order { get; }
        RuleResult Evaluate(AccessContext context);
    }
}
