using CardReaderAPI.Features.Audit;
using CardReaderAPI.Infrastructure;

namespace CardReaderAPI.Features.Backups
{
    // Panelden yedek listeleme, alma, indirme ve geri yükleme
    public static class BackupsModule
    {
        public static RouteGroupBuilder MapBackupEndpoints(this RouteGroupBuilder api)
        {
            api.MapGet("/backups", (DatabaseBackupService backups) => Results.Ok(backups.List()));

            api.MapPost("/backups", (DatabaseBackupService backups) =>
            {
                var name = backups.BackupNow("elle");
                return name is null
                    ? Results.Json(new { message = "Yedek alınamadı: veritabanı dosyası bulunamadı." }, statusCode: StatusCodes.Status500InternalServerError)
                    : Results.Ok(new { name });
            }).Audited("Elle yedek alındı");

            api.MapGet("/backups/{name}", (string name, DatabaseBackupService backups) =>
            {
                var path = backups.ResolvePath(name);
                return path is null ? Results.NotFound() : Results.File(path, "application/octet-stream", name);
            });

            // Seçilen yedeği geri yükler. Mevcut durum önce yedeklenir; yönetici şifresi değişmez.
            api.MapPost("/backups/{name}/restore", (string name, DatabaseBackupService backups) =>
            {
                var safetyBackup = backups.Restore(name);
                return safetyBackup is null ? Results.NotFound() : Results.Ok(new { success = true, safetyBackup });
            }).Audited("Yedek geri yüklendi");

            return api;
        }
    }
}
