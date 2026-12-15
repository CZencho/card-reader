using CardReaderAPI.Features.Access;
using CardReaderAPI.Features.Auth;
using CardReaderAPI.Features.Holidays;
using CardReaderAPI.Features.Logs;
using CardReaderAPI.Features.Notifications;
using CardReaderAPI.Features.Reports;
using CardReaderAPI.Features.Users;
using CardReaderAPI.Infrastructure;
using CardReaderAPI.AppSettings;

var builder = WebApplication.CreateBuilder(args);

// Ayar dosyaları Web-API klasöründe durduğu için açıkça yükleniyor
// (varsayılan olarak yalnızca proje kökündeki appsettings.json okunur)
var settingsFolder = Path.Combine(builder.Environment.ContentRootPath, "Web-API");
builder.Configuration
    .AddJsonFile(Path.Combine(settingsFolder, "appsettings.json"), optional: true, reloadOnChange: true)
    .AddJsonFile(Path.Combine(settingsFolder, $"appsettings.{builder.Environment.EnvironmentName}.json"), optional: true, reloadOnChange: true);

// ESP32 bu adrese istek atıyor; önceki app.Run("http://0.0.0.0:5000") ile aynı
builder.WebHost.UseUrls("http://0.0.0.0:5000");

// Ortak altyapı
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<SqliteConnectionFactory>();
builder.Services.AddSingleton<DatabaseInitializer>();
builder.Services.AddSingleton<SettingsRepository>();
builder.Services.Configure<AccessOptions>(builder.Configuration.GetSection(AccessOptions.SectionName));
builder.Services.Configure<BackupOptions>(builder.Configuration.GetSection(BackupOptions.SectionName));
builder.Services.AddHostedService<DatabaseBackupService>();

// Özellik modülleri
builder.Services.AddUsersFeature();
builder.Services.AddLogsFeature();
builder.Services.AddAccessFeature();
builder.Services.AddAuthFeature(builder.Configuration);
builder.Services.AddHolidaysFeature();
builder.Services.AddNotificationsFeature(builder.Configuration);
builder.Services.AddReportsFeature(builder.Configuration);

var app = builder.Build();

// Veritabanı tablolarını ilk açılışta oluşturur / günceller, yönetici şifresini hazırlar
app.Services.GetRequiredService<DatabaseInitializer>().Initialize();
app.Services.GetRequiredService<AuthService>().EnsureInitialized();

app.UseDefaultFiles();
app.UseStaticFiles();

app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

// Cihaz (ESP32) uç noktası: girişsiz, sözleşmesi değişmedi
app.MapAccessEndpoints();

// Panel girişi
app.MapAuthEndpoints();

// Yönetim paneli uç noktaları: geçerli token gerektirir
var admin = app.MapGroup("/api").RequireAuthorization();
admin.MapUserEndpoints();
admin.MapLogEndpoints();
admin.MapHolidayEndpoints();
admin.MapNotificationEndpoints();
admin.MapReportEndpoints();

app.Run();

// Test projesinin uygulamayı başlatabilmesi için
public partial class Program { }
