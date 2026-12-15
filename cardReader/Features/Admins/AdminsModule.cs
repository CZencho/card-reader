using System.Security.Claims;
using CardReaderAPI.Features.Audit;
using CardReaderAPI.Features.Auth;
using CardReaderAPI.Infrastructure;
using Microsoft.Data.Sqlite;

namespace CardReaderAPI.Features.Admins
{
    public static class AdminRoles
    {
        // Her şeyi yapabilir
        public const string Admin = "Admin";

        // Yalnızca görüntüleyebilir (GET istekleri)
        public const string Viewer = "Viewer";

        public static bool IsValid(string? role) => role is Admin or Viewer;
    }

    public static class AdminClaims
    {
        public const string Id = "sub";
        public const string Username = "name";
        public const string DisplayName = "display_name";
        public const string Role = "role";
        public const string Stamp = "stamp";

        public static long? AdminId(ClaimsPrincipal user) =>
            long.TryParse(user.FindFirst(Id)?.Value, out var id) ? id : null;

        public static string? UsernameOf(ClaimsPrincipal? user) => user?.FindFirst(Username)?.Value;

        public static bool IsAdmin(ClaimsPrincipal user) => user.FindFirst(Role)?.Value == AdminRoles.Admin;
    }

    public sealed record AdminAccount(
        long AdminId,
        string Username,
        string DisplayName,
        string Role,
        bool IsActive,
        string PinHash,
        string SecurityStamp);

    // Panele gönderilen yönetici bilgisi (PIN özeti yok)
    public sealed record AdminListItem(long AdminId, string Username, string DisplayName, string Role, bool IsActive);

    public sealed record AdminRequest(string? Username, string? DisplayName, string? Role, bool? IsActive, string? Pin);

    public sealed class AdminRepository
    {
        private const string Columns = "AdminId, Username, DisplayName, Role, IsActive, PinHash, SecurityStamp";
        private readonly SqliteConnectionFactory _db;

        public AdminRepository(SqliteConnectionFactory db)
        {
            _db = db;
        }

        public static string NewStamp() => Guid.NewGuid().ToString("N");

        public int Count()
        {
            using var connection = _db.Open();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = "SELECT COUNT(1) FROM Admins";
            return Convert.ToInt32(cmd.ExecuteScalar());
        }

        public int CountActiveAdmins()
        {
            using var connection = _db.Open();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = "SELECT COUNT(1) FROM Admins WHERE IsActive = 1 AND Role = @role";
            cmd.Parameters.AddWithValue("@role", AdminRoles.Admin);
            return Convert.ToInt32(cmd.ExecuteScalar());
        }

        public AdminAccount? Find(long adminId) => FindBy("AdminId = @value", adminId);

        public AdminAccount? FindByUsername(string username) => FindBy("Username = @value", username.Trim());

        private AdminAccount? FindBy(string condition, object value)
        {
            using var connection = _db.Open();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = $"SELECT {Columns} FROM Admins WHERE {condition}";
            cmd.Parameters.AddWithValue("@value", value);
            using var reader = cmd.ExecuteReader();
            return reader.Read() ? Read(reader) : null;
        }

        public List<AdminListItem> GetAll()
        {
            var admins = new List<AdminListItem>();
            using var connection = _db.Open();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = $"SELECT {Columns} FROM Admins ORDER BY Username";
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                var a = Read(reader);
                admins.Add(new AdminListItem(a.AdminId, a.Username, a.DisplayName, a.Role, a.IsActive));
            }
            return admins;
        }

        public long Create(string username, string displayName, string role, string pinHash, DateTimeOffset nowUtc)
        {
            using var connection = _db.Open();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = @"
                INSERT INTO Admins (Username, DisplayName, Role, IsActive, PinHash, SecurityStamp, CreatedUtc)
                VALUES (@username, @display, @role, 1, @hash, @stamp, @created);
                SELECT last_insert_rowid();";
            cmd.Parameters.AddWithValue("@username", username.Trim());
            cmd.Parameters.AddWithValue("@display", displayName.Trim());
            cmd.Parameters.AddWithValue("@role", role);
            cmd.Parameters.AddWithValue("@hash", pinHash);
            cmd.Parameters.AddWithValue("@stamp", NewStamp());
            cmd.Parameters.AddWithValue("@created", DbValues.FromUtc(nowUtc));
            return Convert.ToInt64(cmd.ExecuteScalar());
        }

        // Rol veya aktiflik değişirse açık oturumlar kapanır (güvenlik damgası yenilenir)
        public int Update(long adminId, string displayName, string role, bool isActive, bool resetSessions)
        {
            using var connection = _db.Open();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = @"
                UPDATE Admins SET DisplayName = @display, Role = @role, IsActive = @active,
                    SecurityStamp = CASE WHEN @reset = 1 THEN @stamp ELSE SecurityStamp END
                WHERE AdminId = @id";
            cmd.Parameters.AddWithValue("@display", displayName.Trim());
            cmd.Parameters.AddWithValue("@role", role);
            cmd.Parameters.AddWithValue("@active", isActive ? 1 : 0);
            cmd.Parameters.AddWithValue("@reset", resetSessions ? 1 : 0);
            cmd.Parameters.AddWithValue("@stamp", NewStamp());
            cmd.Parameters.AddWithValue("@id", adminId);
            return cmd.ExecuteNonQuery();
        }

        // PIN değişince bu yöneticinin diğer oturumları kapanır
        public void SetPin(long adminId, string pinHash)
        {
            using var connection = _db.Open();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = "UPDATE Admins SET PinHash = @hash, SecurityStamp = @stamp WHERE AdminId = @id";
            cmd.Parameters.AddWithValue("@hash", pinHash);
            cmd.Parameters.AddWithValue("@stamp", NewStamp());
            cmd.Parameters.AddWithValue("@id", adminId);
            cmd.ExecuteNonQuery();
        }

        public int Delete(long adminId)
        {
            using var connection = _db.Open();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = "DELETE FROM Admins WHERE AdminId = @id";
            cmd.Parameters.AddWithValue("@id", adminId);
            return cmd.ExecuteNonQuery();
        }

        private static AdminAccount Read(SqliteDataReader reader) => new(
            reader.GetInt64(0),
            reader.GetString(1),
            reader.GetString(2),
            reader.GetString(3),
            reader.GetInt64(4) == 1,
            reader.GetString(5),
            reader.GetString(6));
    }

    // "Viewer" rolündeki yöneticilerin değişiklik yapmasını engeller (GET dışındaki istekler)
    public sealed class AdminWriteFilter : IEndpointFilter
    {
        public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
        {
            var http = context.HttpContext;
            if (!HttpMethods.IsGet(http.Request.Method) && !HttpMethods.IsHead(http.Request.Method) && !AdminClaims.IsAdmin(http.User))
            {
                return Results.Json(new { message = "Bu işlem için yönetici yetkisi gerekir." }, statusCode: StatusCodes.Status403Forbidden);
            }
            return await next(context);
        }
    }

    public static class AdminsModule
    {
        public const string AdminOnlyPolicy = "AdminOnly";

        public static IServiceCollection AddAdminsFeature(this IServiceCollection services)
        {
            services.AddSingleton<AdminRepository>();
            services.AddAuthorizationBuilder()
                .AddPolicy(AdminOnlyPolicy, policy => policy.RequireClaim(AdminClaims.Role, AdminRoles.Admin));
            return services;
        }

        private static string? Validate(AdminRequest request, bool creating, int minPinLength)
        {
            if (creating && string.IsNullOrWhiteSpace(request.Username)) return "Kullanıcı adı gereklidir.";
            if (creating && request.Username!.Trim().Length > 40) return "Kullanıcı adı en fazla 40 karakter olabilir.";
            if (request.Role is not null && !AdminRoles.IsValid(request.Role)) return "Rol Admin veya Viewer olmalıdır.";
            if (creating && string.IsNullOrWhiteSpace(request.Pin)) return "Şifre gereklidir.";
            if (!string.IsNullOrEmpty(request.Pin) && request.Pin.Trim().Length < minPinLength) return $"Şifre en az {minPinLength} karakter olmalıdır.";
            return null;
        }

        public static RouteGroupBuilder MapAdminEndpoints(this RouteGroupBuilder api, int minPinLength)
        {
            var admins = api.MapGroup("/admins").RequireAuthorization(AdminOnlyPolicy);

            admins.MapGet("", (AdminRepository repository) => Results.Ok(repository.GetAll()));

            admins.MapPost("", (AdminRequest request, AdminRepository repository, TimeProvider time) =>
            {
                var error = Validate(request, creating: true, minPinLength);
                if (error is not null) return Results.BadRequest(new { message = error });

                var username = request.Username!.Trim();
                if (repository.FindByUsername(username) is not null)
                {
                    return Results.BadRequest(new { message = "Bu kullanıcı adı zaten var." });
                }

                var id = repository.Create(
                    username,
                    string.IsNullOrWhiteSpace(request.DisplayName) ? username : request.DisplayName,
                    request.Role ?? AdminRoles.Viewer,
                    PinHasher.Hash(request.Pin!.Trim()),
                    time.GetUtcNow());
                return Results.Ok(new { adminId = id });
            }).Audited("Yönetici eklendi", includeBody: false);

            admins.MapPut("/{id:long}", (long id, AdminRequest request, AdminRepository repository) =>
            {
                var error = Validate(request, creating: false, minPinLength);
                if (error is not null) return Results.BadRequest(new { message = error });

                var current = repository.Find(id);
                if (current is null) return Results.NotFound();

                var role = request.Role ?? current.Role;
                var isActive = request.IsActive ?? current.IsActive;
                var losesAdmin = current.Role == AdminRoles.Admin && current.IsActive && (role != AdminRoles.Admin || !isActive);
                if (losesAdmin && repository.CountActiveAdmins() <= 1)
                {
                    return Results.BadRequest(new { message = "En az bir aktif Admin kalmalıdır." });
                }

                var displayName = string.IsNullOrWhiteSpace(request.DisplayName) ? current.DisplayName : request.DisplayName;
                repository.Update(id, displayName, role, isActive, resetSessions: role != current.Role || isActive != current.IsActive);

                if (!string.IsNullOrWhiteSpace(request.Pin))
                {
                    repository.SetPin(id, PinHasher.Hash(request.Pin.Trim()));
                }
                return Results.Ok(new { success = true });
            }).Audited("Yönetici güncellendi", includeBody: false);

            admins.MapDelete("/{id:long}", (long id, AdminRepository repository) =>
            {
                var current = repository.Find(id);
                if (current is null) return Results.NotFound();
                if (current.Role == AdminRoles.Admin && current.IsActive && repository.CountActiveAdmins() <= 1)
                {
                    return Results.BadRequest(new { message = "Son aktif Admin silinemez." });
                }

                repository.Delete(id);
                return Results.Ok();
            }).Audited("Yönetici silindi");

            return api;
        }
    }
}
