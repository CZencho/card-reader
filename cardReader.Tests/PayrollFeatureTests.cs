using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using CardReaderAPI.Features.Email;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace CardReader.Tests
{
    public sealed class FakeEmailSender : IEmailSender
    {
        public List<(string Subject, string Body, IReadOnlyList<EmailAttachment> Attachments)> Sent { get; } = new();

        public Task SendAsync(string subject, string body, IReadOnlyList<EmailAttachment> attachments, CancellationToken cancellationToken)
        {
            Sent.Add((subject, body, attachments));
            return Task.CompletedTask;
        }
    }

    public static class AdminTestExtensions
    {
        public static async Task<HttpClient> LoginAsAsync(this CardReaderFactory app, string username, string pin)
        {
            var client = app.CreateClient();
            var response = await client.PostAsJsonAsync("/api/auth/login", new { username, pin });
            response.EnsureSuccessStatusCode();
            var token = (await response.ReadJsonAsync()).GetProperty("token").GetString();
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
            return client;
        }

        public static Task<HttpResponseMessage> CreateAdminAccountAsync(this HttpClient admin, string username, string pin, string role = "Viewer") =>
            admin.PostAsJsonAsync("/api/admins", new { username, displayName = username.ToUpperInvariant(), role, pin });
    }

    public class AdminAccountTests
    {
        [Fact]
        public async Task Viewer_can_read_but_not_change_anything()
        {
            using var app = new CardReaderFactory();
            var admin = await app.CreateAdminClientAsync();
            (await admin.CreateAdminAccountAsync("muhasebe", "4321")).EnsureSuccessStatusCode();

            var viewer = await app.LoginAsAsync("muhasebe", "4321");
            Assert.Equal(HttpStatusCode.OK, (await viewer.GetAsync("/api/users")).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await viewer.GetAsync("/api/reports/attendance")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await viewer.AddUserAsync("Ali", "Kaya", "11223344")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsync("/api/logs/clear", null)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await viewer.GetAsync("/api/admins")).StatusCode);

            var me = await viewer.GetJsonAsync("/api/auth/me");
            Assert.Equal("muhasebe", me.GetProperty("username").GetString());
            Assert.Equal("Viewer", me.GetProperty("role").GetString());

            // Viewer kendi şifresini değiştirebilir
            var change = await viewer.PostAsJsonAsync("/api/auth/change-pin", new { currentPin = "4321", newPin = "8765" });
            Assert.Equal(HttpStatusCode.OK, change.StatusCode);
            await app.LoginAsAsync("muhasebe", "8765");
        }

        [Fact]
        public async Task Each_admin_has_own_pin_and_sessions()
        {
            using var app = new CardReaderFactory();
            var admin = await app.CreateAdminClientAsync();
            (await admin.CreateAdminAccountAsync("ayse", "5555", "Admin")).EnsureSuccessStatusCode();
            var ayse = await app.LoginAsAsync("ayse", "5555");

            // admin şifresini değiştirince yalnızca kendi oturumları kapanır
            var change = await admin.PostAsJsonAsync("/api/auth/change-pin", new { currentPin = "1234", newPin = "9999" });
            Assert.Equal(HttpStatusCode.OK, change.StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await ayse.GetAsync("/api/users")).StatusCode);

            var wrong = await app.CreateClient().PostAsJsonAsync("/api/auth/login", new { username = "ayse", pin = "9999" });
            Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
            var unknown = await app.CreateClient().PostAsJsonAsync("/api/auth/login", new { username = "yok", pin = "5555" });
            Assert.Equal(HttpStatusCode.Unauthorized, unknown.StatusCode);
        }

        [Fact]
        public async Task Deactivating_an_admin_ends_their_sessions_and_last_admin_is_protected()
        {
            using var app = new CardReaderFactory();
            var admin = await app.CreateAdminClientAsync();
            var created = await admin.CreateAdminAccountAsync("ayse", "5555", "Admin");
            var ayseId = (await created.ReadJsonAsync()).GetProperty("adminId").GetInt64();
            var ayse = await app.LoginAsAsync("ayse", "5555");

            (await admin.PutAsJsonAsync($"/api/admins/{ayseId}", new { isActive = false })).EnsureSuccessStatusCode();
            Assert.Equal(HttpStatusCode.Unauthorized, (await ayse.GetAsync("/api/users")).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await app.CreateClient().PostAsJsonAsync("/api/auth/login", new { username = "ayse", pin = "5555" })).StatusCode);

            var list = await admin.GetJsonAsync("/api/admins");
            var adminId = list.EnumerateArray().Single(a => a.GetProperty("username").GetString() == "admin").GetProperty("adminId").GetInt64();
            Assert.DoesNotContain("pinHash", list.GetRawText(), StringComparison.OrdinalIgnoreCase);

            Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync($"/api/admins/{adminId}", new { role = "Viewer" })).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await admin.DeleteAsync($"/api/admins/{adminId}")).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await admin.CreateAdminAccountAsync("ADMIN", "1111")).StatusCode);
        }

        [Fact]
        public async Task Audit_records_who_did_what()
        {
            using var app = new CardReaderFactory();
            var admin = await app.CreateAdminClientAsync();
            (await admin.CreateAdminAccountAsync("ayse", "5555", "Admin")).EnsureSuccessStatusCode();
            var ayse = await app.LoginAsAsync("ayse", "5555");
            (await ayse.AddUserAsync("Ali", "Kaya", "11223344")).EnsureSuccessStatusCode();

            var items = (await admin.GetJsonAsync("/api/audit?pageSize=50")).GetProperty("items").EnumerateArray().ToList();
            var added = items.Single(a => a.GetProperty("action").GetString() == "Kullanıcı eklendi");
            Assert.Equal("ayse", added.GetProperty("adminName").GetString());
            Assert.DoesNotContain(items, a => (a.GetProperty("details").GetString() ?? string.Empty).Contains("5555"));
        }
    }

    public class ManualRecordTests
    {
        [Fact]
        public async Task Admin_can_add_edit_and_delete_records()
        {
            using var app = new CardReaderFactory();
            var admin = await app.CreateAdminClientAsync();
            (await admin.AddUserAsync("Ali", "Kaya", "11223344")).EnsureSuccessStatusCode();

            var add = await admin.PostAsJsonAsync("/api/logs/manual", new { cardUid = "11223344", time = "2026-01-15T09:30", direction = "Out", note = "Kartını unuttu" });
            Assert.Equal(HttpStatusCode.OK, add.StatusCode);
            var logId = (await add.ReadJsonAsync()).GetProperty("logId").GetInt64();

            var log = (await admin.GetJsonAsync("/api/logs/query")).GetProperty("items")[0];
            Assert.Equal(logId, log.GetProperty("logId").GetInt64());
            Assert.Equal("Elle Eklendi", log.GetProperty("reason").GetString());
            Assert.True(log.GetProperty("isManual").GetBoolean());
            Assert.True(log.GetProperty("isGranted").GetBoolean());
            Assert.Equal("Kartını unuttu", log.GetProperty("note").GetString());
            Assert.Equal("Out", log.GetProperty("direction").GetString());
            Assert.Equal("2026-01-15T09:30:00Z", log.GetProperty("accessTime").GetString());

            var edit = await admin.PutAsJsonAsync($"/api/logs/{logId}", new { time = "2026-01-15T09:45", direction = "", note = "Düzeltildi" });
            Assert.Equal(HttpStatusCode.OK, edit.StatusCode);
            log = (await admin.GetJsonAsync("/api/logs/query")).GetProperty("items")[0];
            Assert.Equal("2026-01-15T09:45:00Z", log.GetProperty("accessTime").GetString());
            Assert.Equal(JsonValueKind.Null, log.GetProperty("direction").ValueKind);

            // Cihazdan gelen bir kayıt da düzeltilebilir ve işaretlenir
            await app.CreateClient().ReadCardAsync("11223344");
            var deviceLogId = (await admin.GetJsonAsync("/api/logs/query")).GetProperty("items")[0].GetProperty("logId").GetInt64();
            (await admin.PutAsJsonAsync($"/api/logs/{deviceLogId}", new { time = "2026-01-15T11:00" })).EnsureSuccessStatusCode();
            var edited = (await admin.GetJsonAsync($"/api/logs/query?all=true")).GetProperty("items").EnumerateArray()
                .Single(l => l.GetProperty("logId").GetInt64() == deviceLogId);
            Assert.True(edited.GetProperty("isManual").GetBoolean());
            Assert.Equal("Onay", edited.GetProperty("reason").GetString());

            Assert.Equal(HttpStatusCode.OK, (await admin.DeleteAsync($"/api/logs/{logId}")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await admin.DeleteAsync($"/api/logs/{logId}")).StatusCode);
            Assert.Equal(1, (await admin.GetJsonAsync("/api/logs/query")).GetProperty("total").GetInt32());
        }

        [Fact]
        public async Task Manual_records_are_validated_and_count_in_attendance()
        {
            using var app = new CardReaderFactory();
            var admin = await app.CreateAdminClientAsync();
            (await admin.AddUserAsync("Ali", "Kaya", "11223344")).EnsureSuccessStatusCode();

            Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/logs/manual", new { cardUid = "99999999", time = "2026-01-15T09:00" })).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/logs/manual", new { cardUid = "11223344", time = "2026-01-20T09:00" })).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/logs/manual", new { cardUid = "11223344", time = "2026-01-15T09:00", direction = "Yan" })).StatusCode);

            (await admin.PostAsJsonAsync("/api/logs/manual", new { cardUid = "11223344", time = "2026-01-15T10:00" })).EnsureSuccessStatusCode();
            (await admin.PostAsJsonAsync("/api/logs/manual", new { cardUid = "11223344", time = "2026-01-15T11:30" })).EnsureSuccessStatusCode();

            var row = (await admin.GetJsonAsync("/api/reports/attendance?from=2026-01-15&to=2026-01-15")).GetProperty("rows")[0];
            Assert.Equal(90, row.GetProperty("durationMinutes").GetInt32());
        }
    }

    public class LeaveAndAbsenceTests
    {
        // 2026-01-05 Pazartesi. Kullanıcı o gün eklenir; devamsızlık ertesi günden itibaren sayılır.
        private static async Task<HttpClient> SetupAsync(CardReaderFactory app)
        {
            app.Time.Set(2026, 1, 5, 12, 0);
            var admin = await app.CreateAdminClientAsync();
            (await admin.AddUserAsync("Ali", "Kaya", "11223344")).EnsureSuccessStatusCode();
            return admin;
        }

        [Fact]
        public async Task Report_shows_absences_leaves_holidays_and_missing_exits()
        {
            using var app = new CardReaderFactory();
            var admin = await SetupAsync(app);
            var device = app.CreateClient();

            app.Time.Set(2026, 1, 12, 10, 5); await device.ReadCardAsync("11223344");   // Pzt: geldi
            app.Time.Set(2026, 1, 12, 18, 0); await device.ReadCardAsync("11223344");
            //                                                                           Sal 13: gelmedi
            (await admin.PostAsJsonAsync("/api/leaves", new { cardUid = "11223344", startDate = "2026-01-14", endDate = "2026-01-14", type = "Yıllık İzin" })).EnsureSuccessStatusCode();
            (await admin.PostAsJsonAsync("/api/holidays", new { date = "2026-01-15", name = "Test Tatili" })).EnsureSuccessStatusCode();
            app.Time.Set(2026, 1, 16, 10, 0); await device.ReadCardAsync("11223344");   // Cum: tek okutma, çıkış yok
            app.Time.Set(2026, 1, 17, 12, 0);                                            // Cmt: çalışma günü değil

            var report = await admin.GetJsonAsync("/api/reports/attendance?from=2026-01-12&to=2026-01-17");
            var rows = report.GetProperty("rows").EnumerateArray().ToList();
            Assert.Equal(new[] { "2026-01-12", "2026-01-13", "2026-01-14", "2026-01-16" }, rows.Select(r => r.GetProperty("date").GetString()).ToArray());
            Assert.Equal(new[] { "Geldi", "Gelmedi", "İzinli", "Geldi" }, rows.Select(r => r.GetProperty("status").GetString()).ToArray());
            Assert.Equal("Yıllık İzin", rows[2].GetProperty("leaveType").GetString());
            Assert.False(rows[0].GetProperty("missingExit").GetBoolean());
            Assert.True(rows[3].GetProperty("missingExit").GetBoolean());
            Assert.Equal(JsonValueKind.Null, rows[1].GetProperty("firstAccess").ValueKind);

            var summary = report.GetProperty("summary")[0];
            Assert.Equal(2, summary.GetProperty("daysPresent").GetInt32());
            Assert.Equal(1, summary.GetProperty("absentDays").GetInt32());
            Assert.Equal(1, summary.GetProperty("leaveDays").GetInt32());
            Assert.Equal(1, summary.GetProperty("missingExitDays").GetInt32());
        }

        [Fact]
        public async Task Today_overview_waits_for_the_late_tolerance()
        {
            using var app = new CardReaderFactory();
            var admin = await SetupAsync(app);
            (await admin.AddUserAsync("Veli", "Demir", "55667788")).EnsureSuccessStatusCode();
            (await admin.PostAsJsonAsync("/api/leaves", new { cardUid = "55667788", startDate = "2026-01-12", endDate = "2026-01-16", type = "Rapor" })).EnsureSuccessStatusCode();

            app.Time.Set(2026, 1, 12, 10, 0); await app.CreateClient().ReadCardAsync("11223344");   // Pzt: tek okutma

            app.Time.Set(2026, 1, 13, 10, 10);
            var early = await admin.GetJsonAsync("/api/reports/today");
            Assert.Equal(0, early.GetProperty("absent").GetArrayLength());
            Assert.Equal("Rapor", early.GetProperty("onLeave")[0].GetProperty("leaveType").GetString());
            Assert.Equal("2026-01-12", early.GetProperty("missingExit")[0].GetProperty("date").GetString());

            app.Time.Set(2026, 1, 13, 10, 20);
            var late = await admin.GetJsonAsync("/api/reports/today");
            Assert.Equal("Ali Kaya", late.GetProperty("absent")[0].GetProperty("name").GetString());
        }

        [Fact]
        public async Task Leaves_can_be_managed_and_are_validated()
        {
            using var app = new CardReaderFactory();
            var admin = await SetupAsync(app);

            Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/leaves", new { cardUid = "11223344", startDate = "2026-01-14", endDate = "2026-01-13", type = "Rapor" })).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/leaves", new { cardUid = "11223344", startDate = "2026-01-14", endDate = "2026-01-14", type = "Tatil" })).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/leaves", new { cardUid = "99999999", startDate = "2026-01-14", endDate = "2026-01-14", type = "Rapor" })).StatusCode);

            var created = await admin.PostAsJsonAsync("/api/leaves", new { cardUid = "11223344", startDate = "2026-01-14", endDate = "2026-01-16", type = "Rapor", note = "Grip" });
            var id = (await created.ReadJsonAsync()).GetProperty("leaveId").GetInt64();

            var list = await admin.GetJsonAsync("/api/leaves?from=2026-01-01&to=2026-01-31");
            Assert.Equal("Ali Kaya", list[0].GetProperty("name").GetString());
            Assert.Equal("Grip", list[0].GetProperty("note").GetString());
            Assert.Equal(0, (await admin.GetJsonAsync("/api/leaves?from=2026-02-01&to=2026-02-28")).GetArrayLength());

            (await admin.PutAsJsonAsync($"/api/leaves/{id}", new { startDate = "2026-01-14", endDate = "2026-01-14", type = "Mazeret İzni" })).EnsureSuccessStatusCode();
            Assert.Equal("Mazeret İzni", (await admin.GetJsonAsync("/api/leaves?cardUid=11223344&from=2026-01-01&to=2026-01-31"))[0].GetProperty("type").GetString());

            Assert.Equal(HttpStatusCode.OK, (await admin.DeleteAsync($"/api/leaves/{id}")).StatusCode);
            Assert.Contains("Yıllık İzin", (await admin.GetJsonAsync("/api/leaves/types")).GetRawText().Replace("\\u0131", "ı").Replace("\\u0130", "İ"));
        }
    }

    public class ExcelAndEmailTests
    {
        private static CardReaderFactory CreateApp(FakeEmailSender sender, bool configured = true) =>
            new(new Dictionary<string, string?>
            {
                ["Email:Enabled"] = configured ? "true" : "false",
                ["Email:Host"] = "smtp.test",
                ["Email:From"] = "puantaj@test",
                ["Email:To"] = "muhasebe@test, ik@test",
            })
            {
                ExtraServices = services =>
                {
                    services.RemoveAll<IEmailSender>();
                    services.AddSingleton<IEmailSender>(sender);
                },
            };

        [Fact]
        public async Task Attendance_can_be_downloaded_as_excel()
        {
            using var app = new CardReaderFactory();
            var admin = await app.CreateAdminClientAsync();
            (await admin.AddUserAsync("Ali", "Kaya", "11223344")).EnsureSuccessStatusCode();
            await app.CreateClient().ReadCardAsync("11223344");

            var response = await admin.GetAsync("/api/reports/attendance.xlsx?from=2026-01-01&to=2026-01-31");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", response.Content.Headers.ContentType?.MediaType);
            Assert.Equal("Puantaj_2026-01-01_2026-01-31.xlsx", response.Content.Headers.ContentDisposition?.FileNameStar ?? response.Content.Headers.ContentDisposition?.FileName?.Trim('"'));

            var bytes = await response.Content.ReadAsByteArrayAsync();
            Assert.Equal((byte)'P', bytes[0]);
            Assert.Equal((byte)'K', bytes[1]);
        }

        [Fact]
        public async Task Report_can_be_emailed_on_demand()
        {
            var sender = new FakeEmailSender();
            using var app = CreateApp(sender);
            var admin = await app.CreateAdminClientAsync();

            var status = await admin.GetJsonAsync("/api/reports/email/status");
            Assert.True(status.GetProperty("enabled").GetBoolean());
            Assert.Equal(2, status.GetProperty("recipients").GetArrayLength());

            var response = await admin.PostAsJsonAsync("/api/reports/email", new { from = "2026-01-01", to = "2026-01-15" });
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var mail = Assert.Single(sender.Sent);
            Assert.Contains("01.01.2026", mail.Subject);
            Assert.Equal("Puantaj_2026-01-01_2026-01-15.xlsx", Assert.Single(mail.Attachments).FileName);
        }

        [Fact]
        public async Task Email_requires_configuration()
        {
            var sender = new FakeEmailSender();
            using var app = CreateApp(sender, configured: false);
            var admin = await app.CreateAdminClientAsync();

            Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/reports/email", new { })).StatusCode);
            Assert.Empty(sender.Sent);
        }

        [Fact]
        public async Task Monthly_report_is_sent_once_for_the_previous_month()
        {
            var sender = new FakeEmailSender();
            using var app = CreateApp(sender);
            await app.CreateAdminClientAsync();
            var service = app.Services.GetRequiredService<MonthlyReportService>();

            app.Time.Set(2026, 2, 1, 7, 0);
            Assert.False(await service.TrySendMonthlyAsync(CancellationToken.None));   // saat 08:00 olmadı

            app.Time.Set(2026, 2, 1, 8, 30);
            Assert.True(await service.TrySendMonthlyAsync(CancellationToken.None));
            Assert.False(await service.TrySendMonthlyAsync(CancellationToken.None));  // aynı ay tekrar gönderilmez

            var mail = Assert.Single(sender.Sent);
            Assert.Equal("Puantaj_2026-01-01_2026-01-31.xlsx", mail.Attachments[0].FileName);

            app.Time.Set(2026, 3, 2, 9, 0);
            Assert.True(await service.TrySendMonthlyAsync(CancellationToken.None));
            Assert.Equal("Puantaj_2026-02-01_2026-02-28.xlsx", sender.Sent[1].Attachments[0].FileName);
        }
    }

    public class OfflineTimeTests
    {
        [Fact]
        public async Task Offline_records_accept_timestamps_and_unknown_times()
        {
            using var app = new CardReaderFactory();
            var admin = await app.CreateAdminClientAsync();
            (await admin.AddUserAsync("Ali", "Kaya", "11223344")).EnsureSuccessStatusCode();
            var (_, key) = await admin.CreateDeviceAsync("Kapı");

            app.Time.SetTime(12, 0);
            var whitelist = await app.CreateClient().SendWithKeyAsync(HttpMethod.Get, "/api/device/whitelist", key);
            Assert.Equal(new DateTimeOffset(2026, 1, 15, 12, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds().ToString(),
                whitelist.Headers.GetValues("X-Server-Time").Single());

            var ts = new DateTimeOffset(2026, 1, 15, 8, 30, 0, TimeSpan.Zero).ToUnixTimeSeconds();
            var body = JsonContent.Create(new object[]
            {
                new { cardUid = "11223344", granted = true, timestamp = ts },
                new { cardUid = "11223344", granted = false, timeUnknown = true },
                new { cardUid = "11223344", granted = true },   // zaman yok: atlanır
            });
            var response = await app.CreateClient().SendWithKeyAsync(HttpMethod.Post, "/api/device/offline-logs", key, body);
            Assert.Equal(2, (await response.ReadJsonAsync()).GetProperty("accepted").GetInt32());

            var logs = await admin.GetJsonAsync("/api/logs");
            Assert.Equal("Çevrimdışı Ret (saat belirsiz)", logs[0].GetProperty("reason").GetString());
            Assert.Equal("2026-01-15T12:00:00Z", logs[0].GetProperty("accessTime").GetString());
            Assert.Equal("2026-01-15T08:30:00Z", logs[1].GetProperty("accessTime").GetString());
        }
    }
}
