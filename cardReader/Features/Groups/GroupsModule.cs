using System.Globalization;
using CardReaderAPI.Features.Access.Rules;
using CardReaderAPI.Features.Audit;
using CardReaderAPI.Infrastructure;

namespace CardReaderAPI.Features.Groups
{
    // Grup: kendi mesai saatleri, çalışma günleri ve girebileceği kapılar.
    // Days: ISO gün numaraları (1 = Pazartesi ... 7 = Pazar). Doors boşsa tüm kapılar serbest.
    public sealed record AccessGroup(long GroupId, string Name, TimeSpan WorkStart, TimeSpan WorkEnd, int[] Days, string[] Doors)
    {
        public bool AllowsDoor(string? doorName) =>
            string.IsNullOrWhiteSpace(doorName)
            || Doors.Length == 0
            || Doors.Contains(doorName.Trim(), StringComparer.OrdinalIgnoreCase);

        public bool AllowsDay(DayOfWeek day) => Days.Contains(IsoDay(day));

        public static int IsoDay(DayOfWeek day) => day == DayOfWeek.Sunday ? 7 : (int)day;
    }

    public sealed record GroupRequest(string? Name, string? WorkStart, string? WorkEnd, int[]? Days, string[]? Doors);

    public sealed class GroupRepository
    {
        private readonly SqliteConnectionFactory _db;

        public GroupRepository(SqliteConnectionFactory db)
        {
            _db = db;
        }

        public List<AccessGroup> GetAll()
        {
            var groups = new List<AccessGroup>();
            using var connection = _db.Open();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = "SELECT GroupId, Name, WorkStart, WorkEnd, Days, Doors FROM Groups ORDER BY Name";
            using var reader = cmd.ExecuteReader();
            while (reader.Read()) groups.Add(Read(reader));
            return groups;
        }

        public AccessGroup? Find(long groupId)
        {
            using var connection = _db.Open();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = "SELECT GroupId, Name, WorkStart, WorkEnd, Days, Doors FROM Groups WHERE GroupId = @id";
            cmd.Parameters.AddWithValue("@id", groupId);
            using var reader = cmd.ExecuteReader();
            return reader.Read() ? Read(reader) : null;
        }

        public long Create(AccessGroup group)
        {
            using var connection = _db.Open();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = @"
                INSERT INTO Groups (Name, WorkStart, WorkEnd, Days, Doors)
                VALUES (@name, @start, @end, @days, @doors);
                SELECT last_insert_rowid();";
            AddParameters(cmd, group);
            return Convert.ToInt64(cmd.ExecuteScalar());
        }

        public int Update(AccessGroup group)
        {
            using var connection = _db.Open();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = @"
                UPDATE Groups SET Name = @name, WorkStart = @start, WorkEnd = @end, Days = @days, Doors = @doors
                WHERE GroupId = @id";
            AddParameters(cmd, group);
            cmd.Parameters.AddWithValue("@id", group.GroupId);
            return cmd.ExecuteNonQuery();
        }

        // Grubu siler; gruptaki kullanıcılar genel mesai saatlerine döner
        public int Delete(long groupId)
        {
            using var connection = _db.Open();
            using var clear = connection.CreateCommand();
            clear.CommandText = "UPDATE Users SET GroupId = NULL WHERE GroupId = @id";
            clear.Parameters.AddWithValue("@id", groupId);
            clear.ExecuteNonQuery();

            using var cmd = connection.CreateCommand();
            cmd.CommandText = "DELETE FROM Groups WHERE GroupId = @id";
            cmd.Parameters.AddWithValue("@id", groupId);
            return cmd.ExecuteNonQuery();
        }

        private static void AddParameters(Microsoft.Data.Sqlite.SqliteCommand cmd, AccessGroup group)
        {
            cmd.Parameters.AddWithValue("@name", group.Name);
            cmd.Parameters.AddWithValue("@start", DbValues.FromTime(group.WorkStart));
            cmd.Parameters.AddWithValue("@end", DbValues.FromTime(group.WorkEnd));
            cmd.Parameters.AddWithValue("@days", string.Join(",", group.Days));
            cmd.Parameters.AddWithValue("@doors", string.Join("|", group.Doors));
        }

        private static AccessGroup Read(Microsoft.Data.Sqlite.SqliteDataReader reader)
        {
            var days = reader.GetString(4)
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(d => int.Parse(d, CultureInfo.InvariantCulture))
                .ToArray();
            var doors = reader.GetString(5)
                .Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

            return new AccessGroup(reader.GetInt64(0), reader.GetString(1), DbValues.ReadTime(reader, 2), DbValues.ReadTime(reader, 3), days, doors);
        }
    }

    // Kullanıcının grubu, okutulan cihazın kapısına izin vermiyorsa reddeder.
    // Cihaz kapı adı tanımlı değilse ya da grubun kapı listesi boşsa kural devreye girmez.
    public sealed class DoorPermissionRule : IAccessRule
    {
        public const string DenyReason = "Kapı Yetkisi Yok";

        private readonly GroupRepository _groups;

        public DoorPermissionRule(GroupRepository groups)
        {
            _groups = groups;
        }

        public int Order => 170;

        public RuleResult Evaluate(AccessContext context)
        {
            if (context.User?.GroupId is not { } groupId || string.IsNullOrWhiteSpace(context.Device?.DoorName))
            {
                return RuleResult.Pass;
            }

            var group = _groups.Find(groupId);
            return group is null || group.AllowsDoor(context.Device.DoorName)
                ? RuleResult.Pass
                : RuleResult.Deny(DenyReason);
        }
    }

    public static class GroupsModule
    {
        public static IServiceCollection AddGroupsFeature(this IServiceCollection services)
        {
            services.AddSingleton<GroupRepository>();
            services.AddSingleton<IAccessRule, DoorPermissionRule>();
            return services;
        }

        // İstekten grup oluşturur; hata varsa mesajı döndürür
        public static (AccessGroup? Group, string? Error) Parse(GroupRequest request, long groupId = 0)
        {
            if (string.IsNullOrWhiteSpace(request.Name)) return (null, "Grup adı gereklidir.");
            if (!TryParseTime(request.WorkStart, out var start) || !TryParseTime(request.WorkEnd, out var end))
            {
                return (null, "Mesai saatleri SS:DD biçiminde olmalıdır.");
            }

            var days = (request.Days ?? Array.Empty<int>()).Where(d => d is >= 1 and <= 7).Distinct().OrderBy(d => d).ToArray();
            if (days.Length == 0) return (null, "En az bir çalışma günü seçilmelidir.");

            var doors = (request.Doors ?? Array.Empty<string>())
                .Select(d => d.Replace("|", string.Empty).Trim())
                .Where(d => d.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();

            return (new AccessGroup(groupId, request.Name.Trim(), start, end, days, doors), null);
        }

        private static bool TryParseTime(string? text, out TimeSpan value) =>
            TimeSpan.TryParse(text, CultureInfo.InvariantCulture, out value) && value >= TimeSpan.Zero && value < TimeSpan.FromDays(1);

        public static RouteGroupBuilder MapGroupEndpoints(this RouteGroupBuilder api)
        {
            api.MapGet("/groups", (GroupRepository groups) => Results.Ok(groups.GetAll()));

            api.MapPost("/groups", (GroupRequest request, GroupRepository groups) =>
            {
                var (group, error) = Parse(request);
                if (group is null) return Results.BadRequest(new { message = error });

                try
                {
                    var id = groups.Create(group);
                    return Results.Ok(new { success = true, groupId = id });
                }
                catch (Microsoft.Data.Sqlite.SqliteException)
                {
                    return Results.BadRequest(new { message = "Bu isimde bir grup zaten var." });
                }
            }).Audited("Grup eklendi");

            api.MapPut("/groups/{id:long}", (long id, GroupRequest request, GroupRepository groups) =>
            {
                var (group, error) = Parse(request, id);
                if (group is null) return Results.BadRequest(new { message = error });

                try
                {
                    return groups.Update(group) > 0 ? Results.Ok(new { success = true }) : Results.NotFound();
                }
                catch (Microsoft.Data.Sqlite.SqliteException)
                {
                    return Results.BadRequest(new { message = "Bu isimde bir grup zaten var." });
                }
            }).Audited("Grup güncellendi");

            api.MapDelete("/groups/{id:long}", (long id, GroupRepository groups) =>
                groups.Delete(id) > 0 ? Results.Ok() : Results.NotFound())
                .Audited("Grup silindi");

            return api;
        }
    }
}
