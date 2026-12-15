using System.Text.Encodings.Web;
using System.Text.Json;
using CardReaderAPI.Infrastructure;

namespace CardReaderAPI.Features.Audit
{
    public sealed record AuditEntry(DateTime TimeUtc, string Action, string? Details, string? Ip, string? AdminName);

    public sealed class AuditRepository
    {
        private readonly SqliteConnectionFactory _db;

        public AuditRepository(SqliteConnectionFactory db)
        {
            _db = db;
        }

        public void Add(DateTimeOffset timeUtc, string action, string? details, string? ip, string? adminName = null)
        {
            using var connection = _db.Open();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = "INSERT INTO AuditLogs (TimeUtc, Action, Details, Ip, AdminName) VALUES (@time, @action, @details, @ip, @admin)";
            cmd.Parameters.AddWithValue("@admin", DbValues.OrNull(adminName));
            cmd.Parameters.AddWithValue("@time", DbValues.FromUtc(timeUtc));
            cmd.Parameters.AddWithValue("@action", action);
            cmd.Parameters.AddWithValue("@details", DbValues.OrNull(details));
            cmd.Parameters.AddWithValue("@ip", DbValues.OrNull(ip));
            cmd.ExecuteNonQuery();
        }

        public (List<AuditEntry> Items, int Total) Query(int page, int pageSize)
        {
            var items = new List<AuditEntry>();
            using var connection = _db.Open();

            using var count = connection.CreateCommand();
            count.CommandText = "SELECT COUNT(1) FROM AuditLogs";
            var total = Convert.ToInt32(count.ExecuteScalar());

            using var cmd = connection.CreateCommand();
            cmd.CommandText = "SELECT TimeUtc, Action, Details, Ip, AdminName FROM AuditLogs ORDER BY AuditId DESC LIMIT @limit OFFSET @offset";
            cmd.Parameters.AddWithValue("@limit", pageSize);
            cmd.Parameters.AddWithValue("@offset", (page - 1) * pageSize);

            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                items.Add(new AuditEntry(
                    DbValues.ReadUtc(reader, 0),
                    reader.GetString(1),
                    DbValues.ReadNullableString(reader, 2),
                    DbValues.ReadNullableString(reader, 3),
                    DbValues.ReadNullableString(reader, 4)));
            }
            return (items, total);
        }
    }

    // Yönetici işlemlerini kaydetmek için tek giriş noktası
    public sealed class AuditLog
    {
        private readonly AuditRepository _repository;
        private readonly TimeProvider _time;
        private readonly ILogger<AuditLog> _logger;

        public AuditLog(AuditRepository repository, TimeProvider time, ILogger<AuditLog> logger)
        {
            _repository = repository;
            _time = time;
            _logger = logger;
        }

        // adminName verilmezse giriş yapmış yöneticinin kullanıcı adı yazılır
        public void Record(HttpContext? http, string action, string? details = null, string? adminName = null)
        {
            try
            {
                var ip = http?.Connection.RemoteIpAddress?.ToString();
                var who = adminName ?? http?.User.FindFirst("name")?.Value;
                _repository.Add(_time.GetUtcNow(), action, string.IsNullOrWhiteSpace(details) ? null : details, ip, who);
            }
            catch (Exception ex)
            {
                // İşlem geçmişine yazılamaması asıl işlemi bozmamalı
                _logger.LogError(ex, "İşlem geçmişine yazılamadı: {Action}", action);
            }
        }
    }

    // Uç noktaya eklenince başarılı her çağrı işlem geçmişine yazılır
    public sealed class AuditAttribute
    {
        public AuditAttribute(string action, bool includeBody)
        {
            Action = action;
            IncludeBody = includeBody;
        }

        public string Action { get; }

        // false ise istek gövdesi (ör. şifreler) kaydedilmez
        public bool IncludeBody { get; }
    }

    public sealed class AuditFilter : IEndpointFilter
    {
        private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
        {
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        };

        private readonly AuditLog _audit;

        public AuditFilter(AuditLog audit)
        {
            _audit = audit;
        }

        public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
        {
            var result = await next(context);

            var attribute = context.HttpContext.GetEndpoint()?.Metadata.GetMetadata<AuditAttribute>();
            if (attribute is null) return result;

            // Yalnızca başarılı işlemler kaydedilir
            if (result is IStatusCodeHttpResult { StatusCode: int code } && (code < 200 || code >= 300))
            {
                return result;
            }

            var parts = new List<string>();
            foreach (var pair in context.HttpContext.Request.RouteValues)
            {
                parts.Add($"{pair.Key}={pair.Value}");
            }

            if (attribute.IncludeBody)
            {
                foreach (var argument in context.Arguments)
                {
                    if (argument is not null && IsRequestModel(argument.GetType()))
                    {
                        parts.Add(JsonSerializer.Serialize(argument, argument.GetType(), JsonOptions));
                    }
                }
            }

            _audit.Record(context.HttpContext, attribute.Action, string.Join(" ", parts));
            return result;
        }

        private static bool IsRequestModel(Type type) =>
            type.Namespace?.StartsWith("CardReaderAPI", StringComparison.Ordinal) == true
            && type.Name.EndsWith("Request", StringComparison.Ordinal);
    }

    public static class AuditModule
    {
        public static IServiceCollection AddAuditFeature(this IServiceCollection services)
        {
            services.AddSingleton<AuditRepository>();
            services.AddSingleton<AuditLog>();
            return services;
        }

        // Kullanım: api.MapPost(...).Audited("Kullanıcı eklendi");
        public static TBuilder Audited<TBuilder>(this TBuilder builder, string action, bool includeBody = true)
            where TBuilder : IEndpointConventionBuilder =>
            builder.WithMetadata(new AuditAttribute(action, includeBody));

        public static RouteGroupBuilder MapAuditEndpoints(this RouteGroupBuilder api)
        {
            api.MapGet("/audit", (int? page, int? pageSize, AuditRepository audit) =>
            {
                var p = Math.Max(1, page ?? 1);
                var size = Math.Clamp(pageSize ?? 50, 1, 500);
                var (items, total) = audit.Query(p, size);
                return Results.Ok(new { items, total, page = p, pageSize = size });
            });

            return api;
        }
    }
}
