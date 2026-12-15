using System.Globalization;
using System.Net;
using System.Net.Mail;
using System.Text;
using CardReaderAPI.AppSettings;
using CardReaderAPI.Features.Audit;
using CardReaderAPI.Features.Reports;
using CardReaderAPI.Infrastructure;
using Microsoft.Extensions.Options;

namespace CardReaderAPI.Features.Email
{
    public sealed record EmailAttachment(string FileName, byte[] Content, string ContentType);

    // E-posta gönderimi soyutlaması (testlerde sahte gönderici kullanılır)
    public interface IEmailSender
    {
        Task SendAsync(string subject, string body, IReadOnlyList<EmailAttachment> attachments, CancellationToken cancellationToken);
    }

    public sealed class SmtpEmailSender : IEmailSender
    {
        private readonly IOptionsMonitor<EmailOptions> _options;

        public SmtpEmailSender(IOptionsMonitor<EmailOptions> options)
        {
            _options = options;
        }

        public async Task SendAsync(string subject, string body, IReadOnlyList<EmailAttachment> attachments, CancellationToken cancellationToken)
        {
            var o = _options.CurrentValue;
            using var message = new MailMessage
            {
                From = new MailAddress(o.From),
                Subject = subject,
                Body = body,
                BodyEncoding = Encoding.UTF8,
                SubjectEncoding = Encoding.UTF8,
            };
            foreach (var to in o.Recipients) message.To.Add(to);

            var streams = new List<MemoryStream>();
            try
            {
                foreach (var attachment in attachments)
                {
                    var stream = new MemoryStream(attachment.Content);
                    streams.Add(stream);
                    message.Attachments.Add(new Attachment(stream, attachment.FileName, attachment.ContentType));
                }

                using var client = new SmtpClient(o.Host, o.Port) { EnableSsl = o.UseSsl };
                if (!string.IsNullOrEmpty(o.Username))
                {
                    client.Credentials = new NetworkCredential(o.Username, o.Password);
                }
                await client.SendMailAsync(message, cancellationToken);
            }
            finally
            {
                foreach (var stream in streams) stream.Dispose();
            }
        }
    }

    // Puantaj raporunu Excel eki olarak e-postalar
    public sealed class ReportMailer
    {
        private readonly AttendanceService _attendance;
        private readonly IEmailSender _sender;
        private readonly TimeProvider _time;

        public ReportMailer(AttendanceService attendance, IEmailSender sender, TimeProvider time)
        {
            _attendance = attendance;
            _sender = sender;
            _time = time;
        }

        public async Task SendAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken)
        {
            var report = _attendance.GetReport(from, to);
            var excel = AttendanceExcel.Build(report, _time.LocalTimeZone);

            var body = new StringBuilder();
            body.AppendLine($"{from:dd.MM.yyyy} - {to:dd.MM.yyyy} tarihleri arasındaki puantaj raporu ektedir.");
            body.AppendLine();
            foreach (var s in report.Summary)
            {
                body.AppendLine(string.Format(CultureInfo.InvariantCulture,
                    "{0}: {1} gün, {2:0.#} saat, {3} geç, {4} izinli, {5} gelmedi, {6} eksik çıkış",
                    s.Name, s.DaysPresent, s.TotalMinutes / 60.0, s.LateDays, s.LeaveDays, s.AbsentDays, s.MissingExitDays));
            }

            await _sender.SendAsync(
                $"Puantaj Raporu {from:dd.MM.yyyy} - {to:dd.MM.yyyy}",
                body.ToString(),
                new[] { new EmailAttachment(AttendanceExcel.FileName(report), excel, AttendanceExcel.ContentType) },
                cancellationToken);
        }
    }

    // Her ayın belirlenen gününde bir önceki ayın raporunu gönderir (aynı ay iki kez gönderilmez)
    public sealed class MonthlyReportService : BackgroundService
    {
        private const string LastSentKey = "LastMonthlyReport";
        private static readonly TimeSpan CheckInterval = TimeSpan.FromMinutes(15);

        private readonly IOptionsMonitor<EmailOptions> _options;
        private readonly ReportMailer _mailer;
        private readonly SettingsRepository _settings;
        private readonly TimeProvider _time;
        private readonly ILogger<MonthlyReportService> _logger;

        public MonthlyReportService(
            IOptionsMonitor<EmailOptions> options,
            ReportMailer mailer,
            SettingsRepository settings,
            TimeProvider time,
            ILogger<MonthlyReportService> logger)
        {
            _options = options;
            _mailer = mailer;
            _settings = settings;
            _time = time;
            _logger = logger;
        }

        public async Task<bool> TrySendMonthlyAsync(CancellationToken cancellationToken)
        {
            var o = _options.CurrentValue;
            if (!o.IsConfigured || !o.MonthlyReport) return false;

            var now = _time.GetLocalNow();
            if (now.Day < o.MonthlyReportDay || (now.Day == o.MonthlyReportDay && now.TimeOfDay < o.SendAt)) return false;

            var previousMonth = new DateOnly(now.Year, now.Month, 1).AddMonths(-1);
            var key = previousMonth.ToString("yyyy-MM", CultureInfo.InvariantCulture);
            if (_settings.Get(LastSentKey) == key) return false;

            await _mailer.SendAsync(previousMonth, previousMonth.AddMonths(1).AddDays(-1), cancellationToken);
            _settings.Set(LastSentKey, key);
            _logger.LogInformation("Aylık puantaj raporu gönderildi: {Month}", key);
            return true;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            try
            {
                await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken);
                while (!stoppingToken.IsCancellationRequested)
                {
                    try
                    {
                        await TrySendMonthlyAsync(stoppingToken);
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        _logger.LogError(ex, "Aylık puantaj raporu gönderilemedi: {Message}", ex.Message);
                    }
                    await Task.Delay(CheckInterval, stoppingToken);
                }
            }
            catch (OperationCanceledException)
            {
                // Uygulama kapanıyor
            }
        }
    }

    public sealed record ReportEmailRequest(DateOnly? From, DateOnly? To);

    public static class EmailModule
    {
        public static IServiceCollection AddEmailFeature(this IServiceCollection services, IConfiguration configuration)
        {
            services.Configure<EmailOptions>(configuration.GetSection(EmailOptions.SectionName));
            services.AddSingleton<IEmailSender, SmtpEmailSender>();
            services.AddSingleton<ReportMailer>();
            services.AddSingleton<MonthlyReportService>();
            services.AddHostedService(sp => sp.GetRequiredService<MonthlyReportService>());
            return services;
        }

        public static RouteGroupBuilder MapEmailEndpoints(this RouteGroupBuilder api)
        {
            api.MapGet("/reports/email/status", (IOptionsMonitor<EmailOptions> options) =>
            {
                var o = options.CurrentValue;
                return Results.Ok(new
                {
                    enabled = o.IsConfigured,
                    monthlyReport = o.IsConfigured && o.MonthlyReport,
                    monthlyReportDay = o.MonthlyReportDay,
                    recipients = o.Recipients,
                });
            });

            // Raporu hemen gönderir (tarih yoksa geçen ay)
            api.MapPost("/reports/email", async (ReportEmailRequest? request, ReportMailer mailer, IOptionsMonitor<EmailOptions> options, TimeProvider time, CancellationToken cancellationToken) =>
            {
                if (!options.CurrentValue.IsConfigured)
                {
                    return Results.BadRequest(new { message = "E-posta ayarları eksik veya kapalı (appsettings.json -> Email)." });
                }

                var thisMonth = new DateOnly(LocalDays.Today(time).Year, LocalDays.Today(time).Month, 1);
                var from = request?.From ?? thisMonth.AddMonths(-1);
                var to = request?.To ?? thisMonth.AddDays(-1);
                if (to < from) return Results.BadRequest(new { message = "Bitiş tarihi başlangıçtan önce olamaz." });

                try
                {
                    await mailer.SendAsync(from, to, cancellationToken);
                    return Results.Ok(new { success = true, from, to });
                }
                catch (Exception ex)
                {
                    return Results.Json(new { message = "E-posta gönderilemedi: " + ex.Message }, statusCode: StatusCodes.Status502BadGateway);
                }
            }).Audited("Puantaj raporu e-postalandı");

            return api;
        }
    }
}
