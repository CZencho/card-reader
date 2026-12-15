using System.Globalization;
using Microsoft.Data.Sqlite;

namespace CardReaderAPI.Infrastructure
{
    // Veritabanında tarihlerin tek tip saklanması için yardımcılar
    public static class DbValues
    {
        public const string DateFormat = "yyyy-MM-dd";
        public const string DateTimeFormat = "yyyy-MM-dd HH:mm:ss";

        public static object FromDate(DateOnly? date) =>
            date is null ? DBNull.Value : date.Value.ToString(DateFormat, CultureInfo.InvariantCulture);

        public static string FromUtc(DateTimeOffset value) =>
            value.UtcDateTime.ToString(DateTimeFormat, CultureInfo.InvariantCulture);

        public static DateOnly? ReadDate(SqliteDataReader reader, int ordinal) =>
            reader.IsDBNull(ordinal)
                ? null
                : DateOnly.ParseExact(reader.GetString(ordinal), DateFormat, CultureInfo.InvariantCulture);

        public static DateTime ReadUtc(SqliteDataReader reader, int ordinal) =>
            DateTime.SpecifyKind(reader.GetDateTime(ordinal), DateTimeKind.Utc);
    }
}
