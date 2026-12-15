using System.Security.Claims;
using System.Security.Cryptography;
using CardReaderAPI.Infrastructure;
using CardReaderAPI.AppSettings;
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

    // Token imza anahtarını veritabanında saklar. Şifre değişince anahtar yenilenir
    // ve diğer tarayıcılardaki eski oturumlar geçersiz olur.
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
        private const string PinSettingKey = "AdminPinHash";

        private readonly SettingsRepository _settings;
        private readonly SigningKeyStore _keys;
        private readonly AuthOptions _options;

        public AuthService(SettingsRepository settings, SigningKeyStore keys, IOptions<AuthOptions> options)
        {
            _settings = settings;
            _keys = keys;
            _options = options.Value;
        }

        // Veritabanında şifre yoksa varsayılan şifreyi (1234) yazar
        public void EnsureInitialized()
        {
            _settings.GetOrAdd(PinSettingKey, () => PinHasher.Hash(_options.InitialPin));
        }

        public bool VerifyPin(string? pin)
        {
            if (string.IsNullOrEmpty(pin)) return false;

            var stored = _settings.Get(PinSettingKey);
            return stored is not null && PinHasher.Verify(pin, stored);
        }

        public void ChangePin(string newPin)
        {
            _settings.Set(PinSettingKey, PinHasher.Hash(newPin));
            _keys.Rotate();
        }

        public IssuedToken IssueToken()
        {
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
                    new Claim("sub", "admin"),
                    new Claim("role", "admin"),
                }),
                SigningCredentials = new SigningCredentials(_keys.Current, SecurityAlgorithms.HmacSha256),
            };

            var token = new JsonWebTokenHandler().CreateToken(descriptor);
            return new IssuedToken(token, expiresAt);
        }
    }
}
