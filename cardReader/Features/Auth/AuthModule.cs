using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using CardReaderAPI.AppSettings;
using CardReaderAPI.Features.Audit;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace CardReaderAPI.Features.Auth
{
    public sealed record LoginRequest(string? Pin);
    public sealed record ChangePinRequest(string? CurrentPin, string? NewPin);

    // Yönetim paneli girişi: şifre sunucuda doğrulanır, panel her istekte token gönderir.
    public static class AuthModule
    {
        public const string Issuer = "cardReader";
        public const string Audience = "cardReader-panel";
        public const string LoginRateLimitPolicy = "login";

        public static IServiceCollection AddAuthFeature(this IServiceCollection services, IConfiguration configuration)
        {
            services.Configure<AuthOptions>(configuration.GetSection(AuthOptions.SectionName));
            services.AddSingleton<SigningKeyStore>();
            services.AddSingleton<AuthService>();

            services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();
            services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
                .Configure<SigningKeyStore>((options, keys) =>
                {
                    options.MapInboundClaims = false;
                    options.TokenValidationParameters = new TokenValidationParameters
                    {
                        ValidateIssuer = true,
                        ValidIssuer = Issuer,
                        ValidateAudience = true,
                        ValidAudience = Audience,
                        ValidateLifetime = true,
                        ValidateIssuerSigningKey = true,
                        ClockSkew = TimeSpan.FromMinutes(1),
                        // Anahtar her doğrulamada okunur; şifre değişince eski tokenlar hemen geçersizleşir
                        IssuerSigningKeyResolver = (token, securityToken, kid, parameters) => new[] { keys.Current },
                    };
                });

            services.AddAuthorization();

            // Şifre deneme sınırı: IP başına dakikada N deneme
            services.AddRateLimiter(options =>
            {
                options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
                options.AddPolicy(LoginRateLimitPolicy, http =>
                {
                    var limit = http.RequestServices.GetRequiredService<IOptions<AuthOptions>>().Value.LoginAttemptsPerMinute;
                    var partitionKey = http.Connection.RemoteIpAddress?.ToString() ?? "unknown";
                    return RateLimitPartition.GetFixedWindowLimiter(partitionKey, _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = Math.Max(1, limit),
                        Window = TimeSpan.FromMinutes(1),
                        QueueLimit = 0,
                    });
                });
            });

            return services;
        }

        public static IEndpointRouteBuilder MapAuthEndpoints(this IEndpointRouteBuilder app)
        {
            var auth = app.MapGroup("/api/auth");

            auth.MapPost("/login", (LoginRequest request, AuthService authService, AuditLog audit, HttpContext http) =>
            {
                if (!authService.VerifyPin(request.Pin))
                {
                    audit.Record(http, "Hatalı şifre denemesi");
                    return Results.Json(new { message = "Hatalı şifre!" }, statusCode: StatusCodes.Status401Unauthorized);
                }

                audit.Record(http, "Panel girişi");
                var issued = authService.IssueToken();
                return Results.Ok(new { token = issued.Token, expiresAt = issued.ExpiresAt });
            })
            .AllowAnonymous()
            .RequireRateLimiting(LoginRateLimitPolicy);

            auth.MapPost("/change-pin", (ChangePinRequest request, AuthService authService, IOptions<AuthOptions> options) =>
            {
                if (!authService.VerifyPin(request.CurrentPin))
                {
                    return Results.BadRequest(new { message = "Hata: Mevcut şifrenizi yanlış girdiniz!" });
                }

                var newPin = (request.NewPin ?? string.Empty).Trim();
                var minLength = options.Value.MinPinLength;
                if (newPin.Length < minLength)
                {
                    return Results.BadRequest(new { message = $"Hata: Yeni şifre en az {minLength} karakter olmalıdır!" });
                }

                authService.ChangePin(newPin);

                // Anahtar yenilendiği için şifreyi değiştiren tarayıcıya yeni token verilir
                var issued = authService.IssueToken();
                return Results.Ok(new { token = issued.Token, expiresAt = issued.ExpiresAt });
            })
            .RequireAuthorization()
            .RequireRateLimiting(LoginRateLimitPolicy)
            .AddEndpointFilter<AuditFilter>()
            .Audited("Yönetici şifresi değiştirildi", includeBody: false);

            return app;
        }
    }
}
