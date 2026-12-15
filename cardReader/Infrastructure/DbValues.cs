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
            date is null ? (object)DBNull.Value : date.Value.ToString(DateFormat, CultureInfo.InvariantCulture);

        public static string FromUtc(DateTimeOffset value) =>
            value.UtcDateTime.ToString(DateTimeFormat, CultureInfo.InvariantCulture);

        public static DateOnly? ReadDate(SqliteDataReader reader, int ordinal) =>
            reader.IsDBNull(ordinal)
                ? (DateOnly?)null
                : DateOnly.ParseExact(reader.GetString(ordinal), DateFormat, CultureInfo.InvariantCulture);

        public static DateTime ReadUtc(SqliteDataReader reader, int ordinal) =>
            DateTime.SpecifyKind(reader.GetDateTime(ordinal), DateTimeKind.Utc);

        public static DateTime? ReadNullableUtc(SqliteDataReader reader, int ordinal) =>
            reader.IsDBNull(ordinal) ? (DateTime?)null : ReadUtc(reader, ordinal);

        public static string? ReadNullableString(SqliteDataReader reader, int ordinal) =>
            reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);

        public static long? ReadNullableLong(SqliteDataReader reader, int ordinal) =>
            reader.IsDBNull(ordinal) ? (long?)null : reader.GetInt64(ordinal);

        public static object OrNull(object? value) => value ?? DBNull.Value;

        // "HH:mm" veya "HH:mm:ss"
        public static string FromTime(TimeSpan value) => value.ToString(@"hh\:mm", CultureInfo.InvariantCulture);

        public static TimeSpan ReadTime(SqliteDataReader reader, int ordinal) =>
            TimeSpan.Parse(reader.GetString(ordinal), CultureInfo.InvariantCulture);
    }
}
