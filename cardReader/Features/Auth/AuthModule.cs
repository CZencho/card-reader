using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using CardReaderAPI.AppSettings;
using CardReaderAPI.Features.Admins;
using CardReaderAPI.Features.Audit;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace CardReaderAPI.Features.Auth
{
    // Username boşsa "admin" kabul edilir
    public sealed record LoginRequest(string? Username, string? Pin);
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

                    // Yönetici pasife alındıysa ya da şifresi değiştiyse eski token'lar reddedilir
                    options.Events = new JwtBearerEvents
                    {
                        OnTokenValidated = context =>
                        {
                            var auth = context.HttpContext.RequestServices.GetRequiredService<AuthService>();
                            var principal = context.Principal;
                            var adminId = principal is null ? null : AdminClaims.AdminId(principal);
                            var stamp = principal?.FindFirst(AdminClaims.Stamp)?.Value;
                            if (adminId is null || !auth.IsSessionValid(adminId.Value, stamp))
                            {
                                context.Fail("Oturum geçersiz.");
                            }
                            return Task.CompletedTask;
                        },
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
                var username = string.IsNullOrWhiteSpace(request.Username) ? AuthService.DefaultUsername : request.Username.Trim();
                var admin = authService.Authenticate(username, request.Pin);
                if (admin is null)
                {
                    audit.Record(http, "Hatalı şifre denemesi", $"kullanıcı={username}", adminName: username);
                    return Results.Json(new { message = "Hatalı kullanıcı adı veya şifre!" }, statusCode: StatusCodes.Status401Unauthorized);
                }

                audit.Record(http, "Panel girişi", adminName: admin.Username);
                var issued = authService.IssueToken(admin.AdminId);
                return Results.Ok(new { token = issued.Token, expiresAt = issued.ExpiresAt, username = admin.Username, displayName = admin.DisplayName, role = admin.Role });
            })
            .AllowAnonymous()
            .RequireRateLimiting(LoginRateLimitPolicy);

            // Giriş yapmış yöneticinin bilgileri
            auth.MapGet("/me", (HttpContext http) => Results.Ok(new
            {
                username = http.User.FindFirst(AdminClaims.Username)?.Value,
                displayName = http.User.FindFirst(AdminClaims.DisplayName)?.Value,
                role = http.User.FindFirst(AdminClaims.Role)?.Value,
            })).RequireAuthorization();

            // Her yönetici kendi şifresini değiştirir (Viewer dahil)
            auth.MapPost("/change-pin", (ChangePinRequest request, AuthService authService, IOptions<AuthOptions> options, HttpContext http) =>
            {
                var adminId = AdminClaims.AdminId(http.User);
                if (adminId is null) return Results.Unauthorized();

                if (!authService.VerifyPin(adminId.Value, request.CurrentPin))
                {
                    return Results.BadRequest(new { message = "Hata: Mevcut şifrenizi yanlış girdiniz!" });
                }

                var newPin = (request.NewPin ?? string.Empty).Trim();
                var minLength = options.Value.MinPinLength;
                if (newPin.Length < minLength)
                {
                    return Results.BadRequest(new { message = $"Hata: Yeni şifre en az {minLength} karakter olmalıdır!" });
                }

                authService.ChangePin(adminId.Value, newPin);

                // Bu yöneticinin diğer oturumları kapandı; şifreyi değiştiren tarayıcıya yeni token verilir
                var issued = authService.IssueToken(adminId.Value);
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
