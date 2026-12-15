using CardReaderAPI.Features.Audit;
using CardReaderAPI.Features.Users;
using CardReaderAPI.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace CardReaderAPI.Features.Leaves
{
    public static class LeaveTypes
    {
        public static readonly string[] All = { "Yıllık İzin", "Rapor", "Mazeret İzni", "Ücretsiz İzin", "Görevli", "Diğer" };

        public static bool IsValid(string? type) => type is not null && All.Contains(type);
    }

    // İzin kaydı (başlangıç ve bitiş günleri dahil)
    public sealed record LeaveItem(
        long LeaveId,
        long UserId,
        string Name,
        string CardUid,
        DateOnly StartDate,
        DateOnly EndDate,
        string Type,
        string? Note);

    public sealed record LeaveRequest(string? CardUid, DateOnly? StartDate, DateOnly? EndDate, string? Type, string? Note);

    public sealed class LeaveRepository
    {
        private const string Select = @"
            SELECT L.LeaveId, L.UserId, U.FirstName || ' ' || U.LastName, U.CardUid, L.StartDate, L.EndDate, L.Type, L.Note
            FROM Leaves L JOIN Users U ON U.UserId = L.UserId";

        private readonly SqliteConnectionFactory _db;

        public LeaveRepository(SqliteConnectionFactory db)
        {
            _db = db;
        }

        // Aralıkla kesişen izinler. userId verilirse yalnızca o kişinin
        public List<LeaveItem> Query(DateOnly from, DateOnly to, long? userId = null)
        {
            var leaves = new List<LeaveItem>();
            using var connection = _db.Open();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = Select + " WHERE L.StartDate <= @to AND L.EndDate >= @from"
                + (userId is null ? string.Empty : " AND L.UserId = @userId")
                + " ORDER BY L.StartDate, U.FirstName";
            cmd.Parameters.AddWithValue("@from", DbValues.FromDate(from));
            cmd.Parameters.AddWithValue("@to", DbValues.FromDate(to));
            if (userId is not null) cmd.Parameters.AddWithValue("@userId", userId.Value);

            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                leaves.Add(new LeaveItem(
                    reader.GetInt64(0),
                    reader.GetInt64(1),
                    reader.GetString(2),
                    reader.GetString(3),
                    DbValues.ReadDate(reader, 4)!.Value,
                    DbValues.ReadDate(reader, 5)!.Value,
                    reader.GetString(6),
                    DbValues.ReadNullableString(reader, 7)));
            }
            return leaves;
        }

        public long Create(long userId, DateOnly start, DateOnly end, string type, string? note, DateTimeOffset nowUtc)
        {
            using var connection = _db.Open();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = @"
                INSERT INTO Leaves (UserId, StartDate, EndDate, Type, Note, CreatedUtc)
                VALUES (@userId, @start, @end, @type, @note, @created);
                SELECT last_insert_rowid();";
            cmd.Parameters.AddWithValue("@userId", userId);
            cmd.Parameters.AddWithValue("@start", DbValues.FromDate(start));
            cmd.Parameters.AddWithValue("@end", DbValues.FromDate(end));
            cmd.Parameters.AddWithValue("@type", type);
            cmd.Parameters.AddWithValue("@note", DbValues.OrNull(note));
            cmd.Parameters.AddWithValue("@created", DbValues.FromUtc(nowUtc));
            return Convert.ToInt64(cmd.ExecuteScalar());
        }

        public int Update(long leaveId, DateOnly start, DateOnly end, string type, string? note)
        {
            using var connection = _db.Open();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = "UPDATE Leaves SET StartDate = @start, EndDate = @end, Type = @type, Note = @note WHERE LeaveId = @id";
            cmd.Parameters.AddWithValue("@start", DbValues.FromDate(start));
            cmd.Parameters.AddWithValue("@end", DbValues.FromDate(end));
            cmd.Parameters.AddWithValue("@type", type);
            cmd.Parameters.AddWithValue("@note", DbValues.OrNull(note));
            cmd.Parameters.AddWithValue("@id", leaveId);
            return cmd.ExecuteNonQuery();
        }

        public int Delete(long leaveId)
        {
            using var connection = _db.Open();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = "DELETE FROM Leaves WHERE LeaveId = @id";
            cmd.Parameters.AddWithValue("@id", leaveId);
            return cmd.ExecuteNonQuery();
        }
    }

    public static class LeavesModule
    {
        public const int MaxLeaveDays = 366;

        public static IServiceCollection AddLeavesFeature(this IServiceCollection services)
        {
            services.AddSingleton<LeaveRepository>();
            return services;
        }

        private static string? Validate(LeaveRequest request)
        {
            if (request.StartDate is null || request.EndDate is null) return "Başlangıç ve bitiş tarihi gereklidir.";
            if (request.EndDate < request.StartDate) return "Bitiş tarihi başlangıçtan önce olamaz.";
            if (request.EndDate.Value.DayNumber - request.StartDate.Value.DayNumber >= MaxLeaveDays) return "İzin en fazla bir yıl olabilir.";
            if (!LeaveTypes.IsValid(request.Type)) return "Geçersiz izin türü.";
            return null;
        }

        private static string? Clean(string? note) => string.IsNullOrWhiteSpace(note) ? null : note.Trim();

        public static RouteGroupBuilder MapLeaveEndpoints(this RouteGroupBuilder api)
        {
            api.MapGet("/leaves/types", () => Results.Ok(LeaveTypes.All));

            // Örn: /api/leaves?from=2026-12-01&to=2026-12-31&cardUid=A1B2C3D4 (tarih boşsa bu yıl)
            api.MapGet("/leaves", (
                [FromQuery(Name = "from")] DateOnly? fromDate,
                [FromQuery(Name = "to")] DateOnly? toDate,
                string? cardUid,
                LeaveRepository leaves,
                UserRepository users,
                TimeProvider time) =>
            {
                var today = LocalDays.Today(time);
                long? userId = null;
                if (!string.IsNullOrWhiteSpace(cardUid))
                {
                    var user = users.FindByCardUid(cardUid.Trim());
                    if (user is null) return Results.Ok(new List<LeaveItem>());
                    userId = user.UserId;
                }

                return Results.Ok(leaves.Query(
                    fromDate ?? new DateOnly(today.Year, 1, 1),
                    toDate ?? new DateOnly(today.Year, 12, 31),
                    userId));
            });

            api.MapPost("/leaves", (LeaveRequest request, LeaveRepository leaves, UserRepository users, TimeProvider time) =>
            {
                var error = Validate(request);
                if (error is not null) return Results.BadRequest(new { message = error });

                var user = string.IsNullOrWhiteSpace(request.CardUid) ? null : users.FindByCardUid(request.CardUid.Trim());
                if (user is null) return Results.BadRequest(new { message = "Kişi bulunamadı." });

                var id = leaves.Create(user.UserId, request.StartDate!.Value, request.EndDate!.Value, request.Type!, Clean(request.Note), time.GetUtcNow());
                return Results.Ok(new { leaveId = id });
            }).Audited("İzin eklendi");

            api.MapPut("/leaves/{id:long}", (long id, LeaveRequest request, LeaveRepository leaves) =>
            {
                var error = Validate(request);
                if (error is not null) return Results.BadRequest(new { message = error });

                return leaves.Update(id, request.StartDate!.Value, request.EndDate!.Value, request.Type!, Clean(request.Note)) > 0
                    ? Results.Ok(new { success = true })
                    : Results.NotFound();
            }).Audited("İzin güncellendi");

            api.MapDelete("/leaves/{id:long}", (long id, LeaveRepository leaves) =>
                leaves.Delete(id) > 0 ? Results.Ok() : Results.NotFound())
                .Audited("İzin silindi");

            return api;
        }
    }
}
