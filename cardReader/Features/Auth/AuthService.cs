using System.Security.Claims;
using System.Security.Cryptography;
using CardReaderAPI.Infrastructure;
using CardReaderAPI.AppSettings;
using CardReaderAPI.Features.Admins;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace CardReaderAPI.Features.Auth
{
    public sealed record IssuedToken(string Token, DateTimeOffset ExpiresAt);

    // Şifreyi düz metin yerine tuzlu PBKDF2 özeti olarak saklar
    public static class PinHasher
    {
        private const string Scheme = "pbkdf2-sha256";
        private const int Iterations = 100_000;
        private const int SaltSize = 16;
        private const int HashSize = 32;

        public static string Hash(string pin)
        {
            var salt = RandomNumberGenerator.GetBytes(SaltSize);
            var hash = Rfc2898DeriveBytes.Pbkdf2(pin, salt, Iterations, HashAlgorithmName.SHA256, HashSize);
            return $"{Scheme}.{Iterations}.{Convert.ToBase64String(salt)}.{Convert.ToBase64String(hash)}";
        }

        public static bool Verify(string pin, string stored)
        {
            var parts = stored.Split('.');
            if (parts.Length != 4 || parts[0] != Scheme || !int.TryParse(parts[1], out var iterations))
            {
                return false;
            }

            var salt = Convert.FromBase64String(parts[2]);
            var expected = Convert.FromBase64String(parts[3]);
            var actual = Rfc2898DeriveBytes.Pbkdf2(pin, salt, iterations, HashAlgorithmName.SHA256, expected.Length);
            return CryptographicOperations.FixedTimeEquals(actual, expected);
        }
    }

    // Token imza anahtarını veritabanında saklar. Rotate() tüm oturumları kapatır.
    public sealed class SigningKeyStore
    {
        private const string SettingKey = "JwtSigningKey";

        private readonly SettingsRepository _settings;
        private readonly object _lock = new();
        private SymmetricSecurityKey? _current;

        public SigningKeyStore(SettingsRepository settings)
        {
            _settings = settings;
        }

        public SymmetricSecurityKey Current
        {
            get
            {
                lock (_lock)
                {
                    return _current ??= new SymmetricSecurityKey(Convert.FromBase64String(_settings.GetOrAdd(SettingKey, NewKey)));
                }
            }
        }

        public void Rotate()
        {
            lock (_lock)
            {
                var key = NewKey();
                _settings.Set(SettingKey, key);
                _current = new SymmetricSecurityKey(Convert.FromBase64String(key));
            }
        }

        private static string NewKey() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
    }

    public sealed class AuthService
    {
        // Eski sürümde tek yönetici şifresi burada tutuluyordu; ilk açılışta "admin" hesabına taşınır
        private const string LegacyPinSettingKey = "AdminPinHash";
        public const string DefaultUsername = "admin";

        private readonly SettingsRepository _settings;
        private readonly SigningKeyStore _keys;
        private readonly AdminRepository _admins;
        private readonly AuthOptions _options;
        private readonly TimeProvider _time;

        public AuthService(SettingsRepository settings, SigningKeyStore keys, AdminRepository admins, IOptions<AuthOptions> options, TimeProvider time)
        {
            _settings = settings;
            _keys = keys;
            _admins = admins;
            _options = options.Value;
            _time = time;
        }

        // Hiç yönetici yoksa "admin" hesabını oluşturur. Eski tek şifre varsa o kullanılır, yoksa varsayılan (1234).
        public void EnsureInitialized()
        {
            if (_admins.Count() > 0) return;

            var hash = _settings.Get(LegacyPinSettingKey) ?? PinHasher.Hash(_options.InitialPin);
            _admins.Create(DefaultUsername, "Yönetici", AdminRoles.Admin, hash, _time.GetUtcNow());
        }

        // Kullanıcı adı boşsa "admin" kabul edilir (eski panel ve testlerle uyumluluk)
        public AdminAccount? Authenticate(string? username, string? pin)
        {
            if (string.IsNullOrEmpty(pin)) return null;

            var admin = _admins.FindByUsername(string.IsNullOrWhiteSpace(username) ? DefaultUsername : username);
            return admin is { IsActive: true } && PinHasher.Verify(pin, admin.PinHash) ? admin : null;
        }

        public bool VerifyPin(long adminId, string? pin)
        {
            var admin = _admins.Find(adminId);
            return admin is { IsActive: true } && !string.IsNullOrEmpty(pin) && PinHasher.Verify(pin, admin.PinHash);
        }

        // Şifre değişince bu yöneticinin diğer oturumları kapanır (güvenlik damgası yenilenir)
        public void ChangePin(long adminId, string newPin) => _admins.SetPin(adminId, PinHasher.Hash(newPin));

        // Token geçerli mi: yönetici hâlâ aktif ve güvenlik damgası değişmemiş olmalı
        public bool IsSessionValid(long adminId, string? stamp)
        {
            var admin = _admins.Find(adminId);
            return admin is { IsActive: true } && admin.SecurityStamp == stamp;
        }

        public IssuedToken IssueToken(long adminId)
        {
            var admin = _admins.Find(adminId) ?? throw new InvalidOperationException("Yönetici bulunamadı.");

            // Token doğrulaması sistem saatiyle yapıldığı için burada da sistem saati kullanılır
            var now = DateTimeOffset.UtcNow;
            var expiresAt = now.AddHours(_options.TokenLifetimeHours);

            var descriptor = new SecurityTokenDescriptor
            {
                Issuer = AuthModule.Issuer,
                Audience = AuthModule.Audience,
                IssuedAt = now.UtcDateTime,
                NotBefore = now.UtcDateTime,
                Expires = expiresAt.UtcDateTime,
                Subject = new ClaimsIdentity(new[]
                {
                    new Claim(AdminClaims.Id, admin.AdminId.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                    new Claim(AdminClaims.Username, admin.Username),
                    new Claim(AdminClaims.DisplayName, admin.DisplayName),
                    new Claim(AdminClaims.Role, admin.Role),
                    new Claim(AdminClaims.Stamp, admin.SecurityStamp),
                }),
                SigningCredentials = new SigningCredentials(_keys.Current, SecurityAlgorithms.HmacSha256),
            };

            var token = new JsonWebTokenHandler().CreateToken(descriptor);
            return new IssuedToken(token, expiresAt);
        }
    }
}
