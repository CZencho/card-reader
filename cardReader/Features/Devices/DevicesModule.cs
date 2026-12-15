using System.Security.Cryptography;
using System.Text;
using CardReaderAPI.AppSettings;
using CardReaderAPI.Features.Audit;
using CardReaderAPI.Infrastructure;
using Microsoft.Extensions.Options;

namespace CardReaderAPI.Features.Devices
{
    public static class DeviceDirections
    {
        public const string Both = "Both";
        public const string In = "In";
        public const string Out = "Out";

        public static bool IsValid(string? value) => value is Both or In or Out;
    }

    // Kart okuyucu cihaz. Kapı adı aynı olan cihazlar aynı kapıyı temsil eder (ör. giriş ve çıkış okuyucusu).
    public sealed record AccessDevice(long DeviceId, string Name, string? DoorName, string Direction);

    public sealed record DeviceListItem(long DeviceId, string Name, string? DoorName, string Direction, DateTime CreatedUtc, DateTime? LastSeenUtc);

    public sealed record DeviceRequest(string? Name, string? DoorName, string? Direction);

    public static class DeviceKeys
    {
        // Cihaza girilecek anahtar: 24 rastgele bayt, URL uyumlu base64 (32 karakter)
        public static string Generate() =>
            Convert.ToBase64String(RandomNumberGenerator.GetBytes(24)).Replace('+', '-').Replace('/', '_');

        // Anahtar veritabanında yalnızca özet olarak tutulur
        public static string Hash(string key) =>
            Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key.Trim())));
    }

    public sealed class DeviceRepository
    {
        private readonly SqliteConnectionFactory _db;

        public DeviceRepository(SqliteConnectionFactory db)
        {
            _db = db;
        }

        public List<DeviceListItem> GetAll()
        {
            var devices = new List<DeviceListItem>();
            using var connection = _db.Open();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = "SELECT DeviceId, Name, DoorName, Direction, CreatedUtc, LastSeenUtc FROM Devices ORDER BY Name";
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                devices.Add(new DeviceListItem(
                    reader.GetInt64(0),
                    reader.GetString(1),
                    DbValues.ReadNullableString(reader, 2),
                    reader.GetString(3),
                    DbValues.ReadUtc(reader, 4),
                    DbValues.ReadNullableUtc(reader, 5)));
            }
            return devices;
        }

        public AccessDevice? FindByKey(string key)
        {
            using var connection = _db.Open();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = "SELECT DeviceId, Name, DoorName, Direction FROM Devices WHERE KeyHash = @hash";
            cmd.Parameters.AddWithValue("@hash", DeviceKeys.Hash(key));
            using var reader = cmd.ExecuteReader();
            return reader.Read()
                ? new AccessDevice(reader.GetInt64(0), reader.GetString(1), DbValues.ReadNullableString(reader, 2), reader.GetString(3))
                : null;
        }

        // Yeni cihaz ekler ve anahtarı döndürür (anahtar yalnızca bu anda görülebilir)
        public (long DeviceId, string Key) Create(string name, string? doorName, string direction, DateTimeOffset nowUtc)
        {
            var key = DeviceKeys.Generate();
            using var connection = _db.Open();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = @"
                INSERT INTO Devices (Name, DoorName, Direction, KeyHash, CreatedUtc)
                VALUES (@name, @door, @direction, @hash, @created);
                SELECT last_insert_rowid();";
            cmd.Parameters.AddWithValue("@name", name);
            cmd.Parameters.AddWithValue("@door", DbValues.OrNull(doorName));
            cmd.Parameters.AddWithValue("@direction", direction);
            cmd.Parameters.AddWithValue("@hash", DeviceKeys.Hash(key));
            cmd.Parameters.AddWithValue("@created", DbValues.FromUtc(nowUtc));
            return (Convert.ToInt64(cmd.ExecuteScalar()), key);
        }

        public int Update(long deviceId, string name, string? doorName, string direction)
        {
            using var connection = _db.Open();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = "UPDATE Devices SET Name = @name, DoorName = @door, Direction = @direction WHERE DeviceId = @id";
            cmd.Parameters.AddWithValue("@name", name);
            cmd.Parameters.AddWithValue("@door", DbValues.OrNull(doorName));
            cmd.Parameters.AddWithValue("@direction", direction);
            cmd.Parameters.AddWithValue("@id", deviceId);
            return cmd.ExecuteNonQuery();
        }

        // Yeni anahtar üretir; eski anahtar hemen geçersiz olur
        public string? RegenerateKey(long deviceId)
        {
            var key = DeviceKeys.Generate();
            using var connection = _db.Open();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = "UPDATE Devices SET KeyHash = @hash WHERE DeviceId = @id";
            cmd.Parameters.AddWithValue("@hash", DeviceKeys.Hash(key));
            cmd.Parameters.AddWithValue("@id", deviceId);
            return cmd.ExecuteNonQuery() > 0 ? key : null;
        }

        public int Delete(long deviceId)
        {
            using var connection = _db.Open();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = "DELETE FROM Devices WHERE DeviceId = @id";
            cmd.Parameters.AddWithValue("@id", deviceId);
            return cmd.ExecuteNonQuery();
        }

        public void Touch(long deviceId, DateTimeOffset nowUtc)
        {
            using var connection = _db.Open();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = "UPDATE Devices SET LastSeenUtc = @now WHERE DeviceId = @id";
            cmd.Parameters.AddWithValue("@now", DbValues.FromUtc(nowUtc));
            cmd.Parameters.AddWithValue("@id", deviceId);
            cmd.ExecuteNonQuery();
        }

        public List<string> GetDoorNames()
        {
            var doors = new List<string>();
            using var connection = _db.Open();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = "SELECT DISTINCT DoorName FROM Devices WHERE DoorName IS NOT NULL AND TRIM(DoorName) <> '' ORDER BY DoorName";
            using var reader = cmd.ExecuteReader();
            while (reader.Read()) doors.Add(reader.GetString(0));
            return doors;
        }
    }

    public enum DeviceAuthStatus
    {
        // Anahtar gönderilmedi ve anahtarsız cihazlara izin veriliyor (eski firmware)
        Anonymous,
        Authenticated,
        Rejected,
    }

    public sealed record DeviceAuthResult(DeviceAuthStatus Status, AccessDevice? Device);

    // ESP32 isteklerindeki X-Device-Key başlığını doğrular
    public sealed class DeviceAuthenticator
    {
        public const string HeaderName = "X-Device-Key";

        private readonly DeviceRepository _devices;
        private readonly IOptionsMonitor<DevicesOptions> _options;
        private readonly TimeProvider _time;

        public DeviceAuthenticator(DeviceRepository devices, IOptionsMonitor<DevicesOptions> options, TimeProvider time)
        {
            _devices = devices;
            _options = options;
            _time = time;
        }

        public DeviceAuthResult Authenticate(HttpContext http, bool allowAnonymous)
        {
            var key = http.Request.Headers[HeaderName].ToString();
            if (string.IsNullOrWhiteSpace(key))
            {
                return allowAnonymous && !_options.CurrentValue.RequireKey
                    ? new DeviceAuthResult(DeviceAuthStatus.Anonymous, null)
                    : new DeviceAuthResult(DeviceAuthStatus.Rejected, null);
            }

            var device = _devices.FindByKey(key);
            if (device is null) return new DeviceAuthResult(DeviceAuthStatus.Rejected, null);

            _devices.Touch(device.DeviceId, _time.GetUtcNow());
            return new DeviceAuthResult(DeviceAuthStatus.Authenticated, device);
        }
    }

    public static class DevicesModule
    {
        public static IServiceCollection AddDevicesFeature(this IServiceCollection services, IConfiguration configuration)
        {
            services.Configure<DevicesOptions>(configuration.GetSection(DevicesOptions.SectionName));
            services.AddSingleton<DeviceRepository>();
            services.AddSingleton<DeviceAuthenticator>();
            return services;
        }

        private static (string? Name, string? Door, string? Direction, string? Error) Validate(DeviceRequest request)
        {
            var name = request.Name?.Trim();
            if (string.IsNullOrEmpty(name)) return (null, null, null, "Cihaz adı gereklidir.");

            var direction = string.IsNullOrWhiteSpace(request.Direction) ? DeviceDirections.Both : request.Direction;
            if (!DeviceDirections.IsValid(direction)) return (null, null, null, "Yön Both, In veya Out olmalıdır.");

            var door = string.IsNullOrWhiteSpace(request.DoorName) ? null : request.DoorName.Replace("|", string.Empty).Trim();
            return (name, door, direction, null);
        }

        // Yönetim paneli uç noktaları
        public static RouteGroupBuilder MapDeviceEndpoints(this RouteGroupBuilder api)
        {
            api.MapGet("/devices", (DeviceRepository devices, IOptionsMonitor<DevicesOptions> options) =>
                Results.Ok(new
                {
                    devices = devices.GetAll(),
                    doors = devices.GetDoorNames(),
                    requireKey = options.CurrentValue.RequireKey,
                    offlineWhitelist = options.CurrentValue.OfflineWhitelist,
                }));

            api.MapPost("/devices", (DeviceRequest request, DeviceRepository devices, TimeProvider time) =>
            {
                var (name, door, direction, error) = Validate(request);
                if (error is not null) return Results.BadRequest(new { message = error });

                var (id, key) = devices.Create(name!, door, direction!, time.GetUtcNow());
                return Results.Ok(new { deviceId = id, key });
            }).Audited("Cihaz eklendi");

            api.MapPut("/devices/{id:long}", (long id, DeviceRequest request, DeviceRepository devices) =>
            {
                var (name, door, direction, error) = Validate(request);
                if (error is not null) return Results.BadRequest(new { message = error });

                return devices.Update(id, name!, door, direction!) > 0 ? Results.Ok(new { success = true }) : Results.NotFound();
            }).Audited("Cihaz güncellendi");

            api.MapPost("/devices/{id:long}/regenerate-key", (long id, DeviceRepository devices) =>
            {
                var key = devices.RegenerateKey(id);
                return key is null ? Results.NotFound() : Results.Ok(new { key });
            }).Audited("Cihaz anahtarı yenilendi", includeBody: false);

            api.MapDelete("/devices/{id:long}", (long id, DeviceRepository devices) =>
                devices.Delete(id) > 0 ? Results.Ok() : Results.NotFound())
                .Audited("Cihaz silindi");

            return api;
        }
    }
}
