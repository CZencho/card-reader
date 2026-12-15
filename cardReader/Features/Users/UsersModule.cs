using CardReaderAPI.Models;

namespace CardReaderAPI.Features.Users
{
    // Eski panelin gönderdiği silme isteği: { "UID": "..." }
    public sealed record LegacyDeleteRequest(string? UID);

    public static class UsersModule
    {
        public static IServiceCollection AddUsersFeature(this IServiceCollection services)
        {
            services.AddSingleton<UserRepository>();
            return services;
        }

        // Kullanıcı yönetimi uç noktaları (yalnızca yönetici girişi ile)
        public static RouteGroupBuilder MapUserEndpoints(this RouteGroupBuilder api)
        {
            // Sisteme kayıtlı tüm kullanıcıları listeler
            api.MapGet("/users", (UserRepository users) => Results.Ok(users.GetAll()));

            // Yeni kullanıcı kaydı
            api.MapPost("/users", (UserRequest newUser, UserRepository users) =>
            {
                if (string.IsNullOrWhiteSpace(newUser.CardUid))
                {
                    return Results.BadRequest(new { success = false, message = "Kayit Hatasi: Kart UID bos olamaz." });
                }

                try
                {
                    users.Add(newUser);
                    return Results.Ok(new { success = true, message = "Kullanici basariyla kaydedildi." });
                }
                catch (Exception ex)
                {
                    return Results.BadRequest(new { success = false, message = "Kayit Hatasi: " + ex.Message });
                }
            });

            // Belirtilen UID'ye sahip kullanıcının bilgilerini günceller
            api.MapPut("/users/{oldUid}", (string oldUid, UserRequest updatedUser, UserRepository users) =>
            {
                if (string.IsNullOrWhiteSpace(updatedUser.CardUid)) return Results.BadRequest();

                try
                {
                    var rows = users.Update(oldUid, updatedUser);
                    return rows > 0 ? Results.Ok(new { success = true }) : Results.NotFound();
                }
                catch
                {
                    return Results.BadRequest();
                }
            });

            // Kullanıcıyı siler (yeni, REST uyumlu yol)
            api.MapDelete("/users/{uid}", (string uid, UserRepository users) =>
                users.DeleteByCardUid(uid) > 0 ? Results.Ok() : Results.NotFound());

            // Eski silme yolu: geriye dönük uyumluluk için korunuyor
            api.MapPost("/users/delete", (LegacyDeleteRequest request, UserRepository users, ILogger<LegacyDeleteRequest> logger) =>
            {
                if (string.IsNullOrEmpty(request.UID)) return Results.BadRequest("UID gereklidir.");

                try
                {
                    return users.DeleteByCardUid(request.UID) > 0 ? Results.Ok() : Results.NotFound();
                }
                catch (Exception ex)
                {
                    logger.LogError(ex, "Hata: {Message}", ex.Message);
                    return Results.BadRequest();
                }
            });

            return api;
        }
    }
}
