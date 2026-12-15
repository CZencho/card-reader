using CardReaderAPI.Features.Access.Rules;
using CardReaderAPI.Features.Audit;
using CardReaderAPI.Infrastructure;

namespace CardReaderAPI.Features.Holidays
{
    public sealed record Holiday(DateOnly Date, string Name);
    public sealed record HolidayRequest(DateOnly? Date, string? Name);

    public sealed class HolidayRepository
    {
        private readonly SqliteConnectionFactory _db;

        public HolidayRepository(SqliteConnectionFactory db)
        {
            _db = db;
        }

        public List<Holiday> GetAll()
        {
            var holidays = new List<Holiday>();
            using var connection = _db.Open();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = "SELECT Date, Name FROM Holidays ORDER BY Date";

            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                holidays.Add(new Holiday(DbValues.ReadDate(reader, 0)!.Value, reader.GetString(1)));
            }
            return holidays;
        }

        public Holiday? Find(DateOnly date)
        {
            using var connection = _db.Open();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = "SELECT Name FROM Holidays WHERE Date = @date";
            cmd.Parameters.AddWithValue("@date", DbValues.FromDate(date));
            return cmd.ExecuteScalar() is string name ? new Holiday(date, name) : null;
        }

        // Aynı gün tekrar eklenirse adı güncellenir
        public void Save(Holiday holiday)
        {
            using var connection = _db.Open();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = @"
                INSERT INTO Holidays (Date, Name) VALUES (@date, @name)
                ON CONFLICT(Date) DO UPDATE SET Name = excluded.Name";
            cmd.Parameters.AddWithValue("@date", DbValues.FromDate(holiday.Date));
            cmd.Parameters.AddWithValue("@name", holiday.Name);
            cmd.ExecuteNonQuery();
        }

        public int Delete(DateOnly date)
        {
            using var connection = _db.Open();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = "DELETE FROM Holidays WHERE Date = @date";
            cmd.Parameters.AddWithValue("@date", DbValues.FromDate(date));
            return cmd.ExecuteNonQuery();
        }
    }

    // Tatil günlerinde girişi kapatır. Bu kural Holidays modülüyle birlikte gelir:
    // modül kaydedilmezse kural da devreye girmez.
    public sealed class HolidayRule : IAccessRule
    {
        public const string DenyReason = "Tatil Günü";

        private readonly HolidayRepository _holidays;

        public HolidayRule(HolidayRepository holidays)
        {
            _holidays = holidays;
        }

        public int Order => 190;

        public RuleResult Evaluate(AccessContext context) =>
            context.User is not null && _holidays.Find(context.Today) is not null
                ? RuleResult.Deny(DenyReason)
                : RuleResult.Pass;
    }

    public static class HolidaysModule
    {
        public static IServiceCollection AddHolidaysFeature(this IServiceCollection services)
        {
            services.AddSingleton<HolidayRepository>();
            services.AddSingleton<IAccessRule, HolidayRule>();
            return services;
        }

        public static RouteGroupBuilder MapHolidayEndpoints(this RouteGroupBuilder api)
        {
            api.MapGet("/holidays", (HolidayRepository holidays) => Results.Ok(holidays.GetAll()));

            api.MapPost("/holidays", (HolidayRequest request, HolidayRepository holidays) =>
            {
                if (request.Date is null || string.IsNullOrWhiteSpace(request.Name))
                {
                    return Results.BadRequest(new { message = "Tarih ve açıklama gereklidir." });
                }

                holidays.Save(new Holiday(request.Date.Value, request.Name.Trim()));
                return Results.Ok(new { success = true });
            }).Audited("Tatil günü eklendi");

            api.MapDelete("/holidays/{date}", (DateOnly date, HolidayRepository holidays) =>
                holidays.Delete(date) > 0 ? Results.Ok() : Results.NotFound())
                .Audited("Tatil günü silindi");

            return api;
        }
    }
}
