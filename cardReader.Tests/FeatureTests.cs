using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CardReaderAPI.Features.Notifications;
using Microsoft.Extensions.DependencyInjection;

namespace CardReader.Tests
{
    // Pasif kart, geçerlilik tarihi ve tatil kuralları
    public class RuleTests
    {
        private static async Task<string> ReadMessageAsync(CardReaderFactory app, string uid)
        {
            var body = await (await app.CreateClient().ReadCardAsync(uid)).ReadJsonAsync();
            return body.GetProperty("message").GetString()!;
        }

        [Fact]
        public async Task Inactive_card_is_denied()
        {
            using var app = new CardReaderFactory();
            var admin = await app.CreateAdminClientAsync();
            (await admin.PostAsJsonAsync("/api/users", new { FirstName = "Ali", LastName = "Kaya", CardUid = "11223344", IsActive = false }))
                .EnsureSuccessStatusCode();

            Assert.Equal("Pasif Kart", await ReadMessageAsync(app, "11223344"));
        }

        [Fact]
        public async Task Updating_without_active_flag_keeps_card_inactive()
        {
            using var app = new CardReaderFactory();
            var admin = await app.CreateAdminClientAsync();
            (await admin.PostAsJsonAsync("/api/users", new { FirstName = "Ali", LastName = "Kaya", CardUid = "11223344", IsActive = false }))
                .EnsureSuccessStatusCode();

            (await admin.PutAsJsonAsync("/api/users/11223344", new { FirstName = "Ali", LastName = "Kaya", CardUid = "11223344" }))
                .EnsureSuccessStatusCode();

            Assert.Equal("Pasif Kart", await ReadMessageAsync(app, "11223344"));
            var user = (await admin.GetJsonAsync("/api/users"))[0];
            Assert.False(user.GetProperty("isActive").GetBoolean());
        }

        [Fact]
        public async Task Reactivated_card_is_granted_again()
        {
            using var app = new CardReaderFactory();
            var admin = await app.CreateAdminClientAsync();
            (await admin.PostAsJsonAsync("/api/users", new { FirstName = "Ali", LastName = "Kaya", CardUid = "11223344", IsActive = false }))
                .EnsureSuccessStatusCode();
            (await admin.PutAsJsonAsync("/api/users/11223344", new { FirstName = "Ali", LastName = "Kaya", CardUid = "11223344", IsActive = true }))
                .EnsureSuccessStatusCode();

            Assert.Equal("Onay", await ReadMessageAsync(app, "11223344"));
        }

        [Theory]
        [InlineData("2026-01-14", "Süresi Dolmuş")]
        [InlineData("2026-01-15", "Onay")]
        [InlineData("2026-02-01", "Onay")]
        public async Task Card_is_valid_until_end_of_its_last_day(string validUntil, string expected)
        {
            using var app = new CardReaderFactory();
            var admin = await app.CreateAdminClientAsync();
            (await admin.PostAsJsonAsync("/api/users", new { FirstName = "Misafir", LastName = "Kart", CardUid = "AABBCCDD", ValidUntil = validUntil }))
                .EnsureSuccessStatusCode();

            app.Time.SetTime(12, 0);
            Assert.Equal(expected, await ReadMessageAsync(app, "AABBCCDD"));
        }

        [Fact]
        public async Task User_list_includes_status_fields()
        {
            using var app = new CardReaderFactory();
            var admin = await app.CreateAdminClientAsync();
            (await admin.PostAsJsonAsync("/api/users", new { FirstName = "Misafir", LastName = "Kart", CardUid = "AABBCCDD", ValidUntil = "2026-03-01" }))
                .EnsureSuccessStatusCode();

            var user = (await admin.GetJsonAsync("/api/users"))[0];
            Assert.True(user.GetProperty("isActive").GetBoolean());
            Assert.Equal("2026-03-01", user.GetProperty("validUntil").GetString());
        }

        [Fact]
        public async Task Registered_cards_are_denied_on_holidays()
        {
            using var app = new CardReaderFactory();
            var admin = await app.CreateAdminClientAsync();
            (await admin.AddUserAsync("Ali", "Kaya", "11223344")).EnsureSuccessStatusCode();
            (await admin.PostAsJsonAsync("/api/holidays", new { date = "2026-01-15", name = "Test Tatili" })).EnsureSuccessStatusCode();

            app.Time.SetTime(12, 0);
            Assert.Equal("Tatil Günü", await ReadMessageAsync(app, "11223344"));
            Assert.Equal("Yetkisiz Kart", await ReadMessageAsync(app, "99999999"));

            app.Time.Set(2026, 1, 16, 12);
            Assert.Equal("Onay", await ReadMessageAsync(app, "11223344"));
        }

        [Fact]
        public async Task Holidays_can_be_listed_updated_and_deleted()
        {
            using var app = new CardReaderFactory();
            var admin = await app.CreateAdminClientAsync();

            (await admin.PostAsJsonAsync("/api/holidays", new { date = "2026-10-29", name = "Bayram" })).EnsureSuccessStatusCode();
            (await admin.PostAsJsonAsync("/api/holidays", new { date = "2026-10-29", name = "Cumhuriyet Bayramı" })).EnsureSuccessStatusCode();

            var list = await admin.GetJsonAsync("/api/holidays");
            Assert.Equal(1, list.GetArrayLength());
            Assert.Equal("2026-10-29", list[0].GetProperty("date").GetString());
            Assert.Equal("Cumhuriyet Bayramı", list[0].GetProperty("name").GetString());

            Assert.Equal(HttpStatusCode.OK, (await admin.DeleteAsync("/api/holidays/2026-10-29")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await admin.DeleteAsync("/api/holidays/2026-10-29")).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/holidays", new { date = "2026-10-29" })).StatusCode);
        }
    }

    // Puantaj raporu
    public class AttendanceTests
    {
        [Fact]
        public async Task Report_groups_reads_by_shift_day_including_overnight()
        {
            using var app = new CardReaderFactory();
            var admin = await app.CreateAdminClientAsync();
            (await admin.AddUserAsync("Ali", "Kaya", "11223344")).EnsureSuccessStatusCode();
            var device = app.CreateClient();

            // 15 Ocak vardiyası: 10:05 giriş, 18:00, gece 02:00 (hâlâ 15 Ocak vardiyası)
            app.Time.Set(2026, 1, 15, 10, 5); await device.ReadCardAsync("11223344");
            app.Time.Set(2026, 1, 15, 18, 0); await device.ReadCardAsync("11223344");
            app.Time.Set(2026, 1, 16, 2, 0); await device.ReadCardAsync("11223344");
            // 16 Ocak vardiyası: 10:30 geç giriş
            app.Time.Set(2026, 1, 16, 10, 30); await device.ReadCardAsync("11223344");
            // Reddedilen okutmalar sayılmaz
            app.Time.Set(2026, 1, 16, 7, 0); await device.ReadCardAsync("11223344");
            await device.ReadCardAsync("99999999");

            var report = await admin.GetJsonAsync("/api/reports/attendance?from=2026-01-15&to=2026-01-16");
            var rows = report.GetProperty("rows");
            Assert.Equal(2, rows.GetArrayLength());

            var first = rows[0];
            Assert.Equal("2026-01-15", first.GetProperty("date").GetString());
            Assert.Equal("Ali Kaya", first.GetProperty("name").GetString());
            Assert.Equal("2026-01-15T10:05:00Z", first.GetProperty("firstAccess").GetString());
            Assert.Equal("2026-01-16T02:00:00Z", first.GetProperty("lastAccess").GetString());
            Assert.Equal(955, first.GetProperty("durationMinutes").GetInt32());
            Assert.Equal(3, first.GetProperty("readCount").GetInt32());
            Assert.Equal(5, first.GetProperty("lateMinutes").GetInt32());
            Assert.False(first.GetProperty("isLate").GetBoolean());

            var second = rows[1];
            Assert.Equal("2026-01-16", second.GetProperty("date").GetString());
            Assert.Equal(1, second.GetProperty("readCount").GetInt32());
            Assert.Equal(30, second.GetProperty("lateMinutes").GetInt32());
            Assert.True(second.GetProperty("isLate").GetBoolean());

            var summary = report.GetProperty("summary");
            Assert.Equal(1, summary.GetArrayLength());
            Assert.Equal(2, summary[0].GetProperty("daysPresent").GetInt32());
            Assert.Equal(955, summary[0].GetProperty("totalMinutes").GetInt32());
            Assert.Equal(1, summary[0].GetProperty("lateDays").GetInt32());
        }

        [Fact]
        public async Task Report_range_is_validated()
        {
            using var app = new CardReaderFactory();
            var admin = await app.CreateAdminClientAsync();

            var reversed = await admin.GetAsync("/api/reports/attendance?from=2026-02-01&to=2026-01-01");
            Assert.Equal(HttpStatusCode.BadRequest, reversed.StatusCode);

            var tooLong = await admin.GetAsync("/api/reports/attendance?from=2024-01-01&to=2026-01-01");
            Assert.Equal(HttpStatusCode.BadRequest, tooLong.StatusCode);
        }

        [Fact]
        public async Task Report_requires_login()
        {
            using var app = new CardReaderFactory();
            var response = await app.CreateClient().GetAsync("/api/reports/attendance");
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }
    }

    // Telegram bildirimleri
    public class NotificationTests
    {
        private static CardReaderFactory CreateApp(CapturingHttpHandler handler, bool enabled = true) =>
            new(new Dictionary<string, string?>
            {
                ["Telegram:Enabled"] = enabled ? "true" : "false",
                ["Telegram:BotToken"] = "TEST-TOKEN",
                ["Telegram:ChatId"] = "12345",
                ["Telegram:ApiBaseUrl"] = "https://telegram.test",
            })
            {
                ExtraServices = services => services
                    .AddHttpClient(TelegramClient.HttpClientName)
                    .ConfigurePrimaryHttpMessageHandler(() => handler),
            };

        private static string TextOf((string Url, string Body) request) =>
            JsonDocument.Parse(request.Body).RootElement.GetProperty("text").GetString()!;

        [Fact]
        public async Task Denied_read_sends_a_telegram_message()
        {
            var handler = new CapturingHttpHandler();
            using var app = CreateApp(handler);

            await app.CreateClient().ReadCardAsync("FFFF0000");

            Assert.True(await handler.WaitForCountAsync(1));
            var request = handler.Requests.Single();
            Assert.Equal("https://telegram.test/botTEST-TOKEN/sendMessage", request.Url);
            Assert.Equal("12345", JsonDocument.Parse(request.Body).RootElement.GetProperty("chat_id").GetString());
            var text = TextOf(request);
            Assert.Contains("Kayıtsız kart (FFFF0000)", text);
            Assert.Contains("Yetkisiz Kart", text);
        }

        [Fact]
        public async Task Repeated_reads_of_same_card_are_throttled()
        {
            var handler = new CapturingHttpHandler();
            using var app = CreateApp(handler);
            var device = app.CreateClient();

            await device.ReadCardAsync("FFFF0000");
            await device.ReadCardAsync("FFFF0000");
            app.Time.SetTime(12, 10);
            await device.ReadCardAsync("FFFF0000");

            Assert.True(await handler.WaitForCountAsync(2));
            await Task.Delay(300);
            Assert.Equal(2, handler.Requests.Count);
        }

        [Fact]
        public async Task Granted_reads_do_not_notify_by_default()
        {
            var handler = new CapturingHttpHandler();
            using var app = CreateApp(handler);
            var admin = await app.CreateAdminClientAsync();
            (await admin.AddUserAsync("Ali", "Kaya", "11223344")).EnsureSuccessStatusCode();

            await app.CreateClient().ReadCardAsync("11223344");
            await Task.Delay(500);

            Assert.Empty(handler.Requests);
        }

        [Fact]
        public async Task Disabled_telegram_sends_nothing()
        {
            var handler = new CapturingHttpHandler();
            using var app = CreateApp(handler, enabled: false);

            await app.CreateClient().ReadCardAsync("FFFF0000");
            await Task.Delay(500);

            Assert.Empty(handler.Requests);
            var admin = await app.CreateAdminClientAsync();
            Assert.False((await admin.GetJsonAsync("/api/notifications/status")).GetProperty("telegramEnabled").GetBoolean());
            Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync("/api/notifications/test", null)).StatusCode);
        }

        [Fact]
        public async Task Telegram_failure_does_not_affect_the_device()
        {
            var handler = new CapturingHttpHandler { Status = HttpStatusCode.InternalServerError };
            using var app = CreateApp(handler);

            var response = await app.CreateClient().ReadCardAsync("FFFF0000");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var admin = await app.CreateAdminClientAsync();
            Assert.Equal(HttpStatusCode.BadGateway, (await admin.PostAsync("/api/notifications/test", null)).StatusCode);
        }

        [Fact]
        public async Task Test_endpoint_sends_a_message()
        {
            var handler = new CapturingHttpHandler();
            using var app = CreateApp(handler);
            var admin = await app.CreateAdminClientAsync();

            Assert.Equal(HttpStatusCode.OK, (await admin.PostAsync("/api/notifications/test", null)).StatusCode);
            Assert.Contains("deneme", TextOf(handler.Requests.Single()));
        }
    }
}
