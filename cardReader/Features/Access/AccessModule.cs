using CardReaderAPI.Features.Access.Events;
using CardReaderAPI.Features.Access.Rules;
using CardReaderAPI.Models;

namespace CardReaderAPI.Features.Access
{
    public static class AccessModule
    {
        // Geçiş özelliğinin servisleri. Yeni kural eklemek için buraya bir satır eklenir.
        public static IServiceCollection AddAccessFeature(this IServiceCollection services)
        {
            services.AddSingleton<IAccessRule, CardRegisteredRule>();
            services.AddSingleton<IAccessRule, UserActiveRule>();
            services.AddSingleton<IAccessRule, CardExpiryRule>();
            services.AddSingleton<IAccessRule, WorkingHoursRule>();
            services.AddSingleton<AccessService>();

            // Karar olayları arka planda dinleyicilere (bildirim vb.) dağıtılır
            services.AddSingleton<AccessEventQueue>();
            services.AddHostedService<AccessEventDispatcher>();
            return services;
        }

        // ESP32'den gelen donanım isteklerini karşılayan geçiş onaylama API'si.
        // Firmware ile sözleşme: POST /api/access  { "CardUID": "..." }  ->  { "granted": bool, "message": "..." }
        // Bu uç nokta bilerek girişsiz bırakıldı (firmware değişmeden çalışması için).
        public static IEndpointRouteBuilder MapAccessEndpoints(this IEndpointRouteBuilder app)
        {
            app.MapPost("/api/access", (CardRequest request, AccessService access) =>
            {
                if (string.IsNullOrWhiteSpace(request.CardUID))
                {
                    return Results.BadRequest(new { granted = false, message = "Kart UID gerekli" });
                }

                var decision = access.Evaluate(request.CardUID);
                return Results.Ok(new { granted = decision.Granted, message = decision.Message });
            }).AllowAnonymous();

            return app;
        }
    }
}
