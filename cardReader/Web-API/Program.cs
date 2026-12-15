using CardReaderAPI.Features.Access;
using CardReaderAPI.Features.Admins;
using CardReaderAPI.Features.Audit;
using CardReaderAPI.Features.Auth;
using CardReaderAPI.Features.Backups;
using CardReaderAPI.Features.Devices;
using CardReaderAPI.Features.Email;
using CardReaderAPI.Features.Groups;
using CardReaderAPI.Features.Holidays;
using CardReaderAPI.Features.Leaves;
using CardReaderAPI.Features.Live;
using CardReaderAPI.Features.Logs;
using CardReaderAPI.Features.Notifications;
using CardReaderAPI.Features.Photos;
using CardReaderAPI.Features.Reports;
using CardReaderAPI.Features.Users;
using CardReaderAPI.Infrastructure;
using CardReaderAPI.AppSettings;

var builder = WebApplication.CreateBuilder(args);

// Ayar dosyaları Web-API klasöründe durduğu için açıkça yükleniyor
// (varsayılan olarak yalnızca proje kökündeki appsettings.json okunur)
// Dosya değişince ayarlar yeniden okunur; testlerde hostBuilder:reloadConfigOnChange=false ile kapatılır
var settingsFolder = Path.Combine(builder.Environment.ContentRootPath, "Web-API");
var reloadOnChange = builder.Configuration.GetValue("hostBuilder:reloadConfigOnChange", true);
builder.Configuration
    .AddJsonFile(Path.Combine(settingsFolder, "appsettings.json"), optional: true, reloadOnChange: reloadOnChange)
    .AddJsonFile(Path.Combine(settingsFolder, $"appsettings.{builder.Environment.EnvironmentName}.json"), optional: true, reloadOnChange: reloadOnChange);

// ESP32 bu adrese istek atıyor; önceki app.Run("http://0.0.0.0:5000") ile aynı
builder.WebHost.UseUrls("http://0.0.0.0:5000");

// Ortak altyapı
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<SqliteConnectionFactory>();
builder.Services.AddSingleton<DatabaseInitializer>();
builder.Services.AddSingleton<SettingsRepository>();
builder.Services.Configure<AccessOptions>(builder.Configuration.GetSection(AccessOptions.SectionName));
builder.Services.Configure<BackupOptions>(builder.Configuration.GetSection(BackupOptions.SectionName));
builder.Services.AddSingleton<DatabaseBackupService>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<DatabaseBackupService>());

// Özellik modülleri
builder.Services.AddAuditFeature();
builder.Services.AddAdminsFeature();
builder.Services.AddUsersFeature();
builder.Services.AddGroupsFeature();
builder.Services.AddDevicesFeature(builder.Configuration);
builder.Services.AddLogsFeature();
builder.Services.AddAccessFeature();
builder.Services.AddAuthFeature(builder.Configuration);
builder.Services.AddHolidaysFeature();
builder.Services.AddNotificationsFeature(builder.Configuration);
builder.Services.AddLiveFeature();
builder.Services.AddPhotosFeature();
builder.Services.AddLeavesFeature();
builder.Services.AddReportsFeature(builder.Configuration);
builder.Services.AddEmailFeature(builder.Configuration);

var app = builder.Build();

// Veritabanı tablolarını ilk açılışta oluşturur / günceller, yönetici şifresini hazırlar
app.Services.GetRequiredService<DatabaseInitializer>().Initialize();
app.Services.GetRequiredService<AuthService>().EnsureInitialized();

app.UseDefaultFiles();
app.UseStaticFiles();

app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

// Cihaz (ESP32) uç noktaları: panel girişi gerektirmez, cihaz anahtarıyla doğrulanır
app.MapAccessEndpoints();

// Panel girişi
app.MapAuthEndpoints();

// Yönetim paneli uç noktaları: geçerli token gerektirir.
// Viewer rolündeki yöneticiler yalnızca okuyabilir (AdminWriteFilter).
// .Audited(...) ile işaretlenen işlemler işlem geçmişine yazılır.
var admin = app.MapGroup("/api")
    .RequireAuthorization()
    .AddEndpointFilter<AdminWriteFilter>()
    .AddEndpointFilter<AuditFilter>();
admin.MapUserEndpoints();
admin.MapPhotoEndpoints();
admin.MapGroupEndpoints();
admin.MapDeviceEndpoints();
admin.MapLogEndpoints();
admin.MapLiveEndpoints();
admin.MapHolidayEndpoints();
admin.MapNotificationEndpoints();
admin.MapLeaveEndpoints();
admin.MapReportEndpoints();
admin.MapEmailEndpoints();
admin.MapAdminEndpoints(builder.Configuration.GetValue("Auth:MinPinLength", 4));
admin.MapBackupEndpoints();
admin.MapAuditEndpoints();

app.Run();

// Test projesinin uygulamayı başlatabilmesi için
public partial class Program { }
