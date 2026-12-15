namespace CardReaderAPI.Infrastructure
{
    // Yerel takvim günlerini veritabanındaki UTC zamanlara çevirir
    public static class LocalDays
    {
        public static DateOnly Today(TimeProvider time) => DateOnly.FromDateTime(time.GetLocalNow().DateTime);

        // Günün yerel 00:00'ının UTC karşılığı
        public static DateTimeOffset StartUtc(DateOnly day, TimeZoneInfo zone) =>
            new(TimeZoneInfo.ConvertTimeToUtc(day.ToDateTime(TimeOnly.MinValue), zone), TimeSpan.Zero);
    }
}
