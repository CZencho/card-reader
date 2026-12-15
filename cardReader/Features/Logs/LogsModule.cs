namespace CardReaderAPI.Features.Logs
{
    public static class LogsModule
    {
        public static IServiceCollection AddLogsFeature(this IServiceCollection services)
        {
            services.AddSingleton<AccessLogRepository>();
            return services;
        }

        // Geçiş logları uç noktaları (yalnızca yönetici girişi ile)
        public static RouteGroupBuilder MapLogEndpoints(this RouteGroupBuilder api)
        {
            api.MapGet("/logs", (AccessLogRepository logs) => Results.Ok(logs.GetAll()));

            // Sistemdeki tüm geçiş loglarını sıfırlar
            api.MapPost("/logs/clear", (AccessLogRepository logs) =>
            {
                logs.Clear();
                return Results.Ok();
            });

            return api;
        }
    }
}
