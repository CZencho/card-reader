using CardReaderAPI.Features.Audit;
using CardReaderAPI.Features.Users;
using CardReaderAPI.Infrastructure;

namespace CardReaderAPI.Features.Photos
{
    public sealed record UserPhoto(string ContentType, byte[] Data);

    // Kullanıcı fotoğrafları veritabanında saklanır; böylece yedeklere de girer.
    // Fotoğraf kullanıcıya (UserId) bağlıdır, kart değişse de korunur.
    public sealed class PhotoRepository
    {
        private readonly SqliteConnectionFactory _db;

        public PhotoRepository(SqliteConnectionFactory db)
        {
            _db = db;
        }

        public UserPhoto? Get(long userId)
        {
            using var connection = _db.Open();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = "SELECT ContentType, Data FROM UserPhotos WHERE UserId = @id";
            cmd.Parameters.AddWithValue("@id", userId);
            using var reader = cmd.ExecuteReader();
            return reader.Read() ? new UserPhoto(reader.GetString(0), (byte[])reader.GetValue(1)) : null;
        }

        public void Save(long userId, UserPhoto photo, DateTimeOffset nowUtc)
        {
            using var connection = _db.Open();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = @"
                INSERT INTO UserPhotos (UserId, ContentType, Data, UpdatedUtc) VALUES (@id, @type, @data, @now)
                ON CONFLICT(UserId) DO UPDATE SET ContentType = excluded.ContentType, Data = excluded.Data, UpdatedUtc = excluded.UpdatedUtc";
            cmd.Parameters.AddWithValue("@id", userId);
            cmd.Parameters.AddWithValue("@type", photo.ContentType);
            cmd.Parameters.AddWithValue("@data", photo.Data);
            cmd.Parameters.AddWithValue("@now", DbValues.FromUtc(nowUtc));
            cmd.ExecuteNonQuery();
        }

        public int Delete(long userId)
        {
            using var connection = _db.Open();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = "DELETE FROM UserPhotos WHERE UserId = @id";
            cmd.Parameters.AddWithValue("@id", userId);
            return cmd.ExecuteNonQuery();
        }
    }

    public static class PhotosModule
    {
        public const int MaxPhotoBytes = 2 * 1024 * 1024;
        private static readonly string[] AllowedTypes = { "image/jpeg", "image/png", "image/webp" };

        public static IServiceCollection AddPhotosFeature(this IServiceCollection services)
        {
            services.AddSingleton<PhotoRepository>();
            return services;
        }

        public static RouteGroupBuilder MapPhotoEndpoints(this RouteGroupBuilder api)
        {
            api.MapGet("/users/{uid}/photo", (string uid, UserRepository users, PhotoRepository photos) =>
            {
                var user = users.FindByCardUid(uid);
                var photo = user is null ? null : photos.Get(user.UserId);
                return photo is null ? Results.NotFound() : Results.File(photo.Data, photo.ContentType);
            });

            // Gövde: ham resim (Content-Type: image/jpeg, image/png veya image/webp), en fazla 2 MB
            api.MapPut("/users/{uid}/photo", async (string uid, HttpRequest request, UserRepository users, PhotoRepository photos, TimeProvider time) =>
            {
                var user = users.FindByCardUid(uid);
                if (user is null) return Results.NotFound();

                var contentType = request.ContentType?.Split(';')[0].Trim().ToLowerInvariant() ?? string.Empty;
                if (!AllowedTypes.Contains(contentType))
                {
                    return Results.BadRequest(new { message = "Yalnızca JPEG, PNG veya WEBP yüklenebilir." });
                }
                if (request.ContentLength is > MaxPhotoBytes)
                {
                    return Results.BadRequest(new { message = "Fotoğraf en fazla 2 MB olabilir." });
                }

                using var buffer = new MemoryStream();
                await request.Body.CopyToAsync(buffer);
                if (buffer.Length == 0 || buffer.Length > MaxPhotoBytes)
                {
                    return Results.BadRequest(new { message = "Fotoğraf boş veya 2 MB'tan büyük." });
                }

                photos.Save(user.UserId, new UserPhoto(contentType, buffer.ToArray()), time.GetUtcNow());
                return Results.Ok(new { success = true });
            }).Audited("Fotoğraf güncellendi");

            api.MapDelete("/users/{uid}/photo", (string uid, UserRepository users, PhotoRepository photos) =>
            {
                var user = users.FindByCardUid(uid);
                return user is not null && photos.Delete(user.UserId) > 0 ? Results.Ok() : Results.NotFound();
            }).Audited("Fotoğraf silindi");

            return api;
        }
    }
}
