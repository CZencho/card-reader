using System.Net;
using System.Text.Json;

namespace CardReader.Tests
{
    // ESP32 ile sözleşmeyi ve geçiş kurallarını sabitleyen testler
    public class AccessTests
    {
        [Fact]
        public async Task Registered_card_within_working_hours_is_granted()
        {
            using var app = new CardReaderFactory();
            var admin = await app.CreateAdminClientAsync();
            (await admin.AddUserAsync("Ayşe", "Yılmaz", "A1B2C3D4")).EnsureSuccessStatusCode();

            app.Time.SetTime(12, 0);
            var response = await app.CreateClient().ReadCardAsync("A1B2C3D4");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var body = await response.ReadJsonAsync();
            Assert.True(body.GetProperty("granted").GetBoolean());
            Assert.Equal("Onay", body.GetProperty("message").GetString());
        }

        [Fact]
        public async Task Response_has_the_fields_the_firmware_reads()
        {
            using var app = new CardReaderFactory();
            var admin = await app.CreateAdminClientAsync();
            (await admin.AddUserAsync("Ayşe", "Yılmaz", "A1B2C3D4")).EnsureSuccessStatusCode();

            var body = await (await app.CreateClient().ReadCardAsync("A1B2C3D4")).ReadJsonAsync();
            var names = body.EnumerateObject().Select(p => p.Name).OrderBy(n => n).ToArray();
            Assert.Equal(new[] { "granted", "message", "serverTime", "userName" }, names);
            Assert.Equal(new DateTimeOffset(2026, 1, 15, 12, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds(), body.GetProperty("serverTime").GetInt64());
            Assert.Equal("Ayşe Yılmaz", body.GetProperty("userName").GetString());
        }

        [Fact]
        public async Task Unknown_card_is_denied_as_unauthorized()
        {
            using var app = new CardReaderFactory();
            var body = await (await app.CreateClient().ReadCardAsync("FFFFFFFF")).ReadJsonAsync();

            Assert.False(body.GetProperty("granted").GetBoolean());
            Assert.Equal("Yetkisiz Kart", body.GetProperty("message").GetString());
        }

        [Theory]
        [InlineData(7, 0, false)]
        [InlineData(9, 59, false)]
        [InlineData(10, 0, true)]
        [InlineData(23, 30, true)]
        [InlineData(0, 30, true)]
        [InlineData(4, 0, true)]
        [InlineData(4, 1, false)]
        public async Task Working_hours_default_to_10_until_04(int hour, int minute, bool expectedGranted)
        {
            using var app = new CardReaderFactory();
            var admin = await app.CreateAdminClientAsync();
            (await admin.AddUserAsync("Ali", "Kaya", "11223344")).EnsureSuccessStatusCode();

            app.Time.SetTime(hour, minute);
            var body = await (await app.CreateClient().ReadCardAsync("11223344")).ReadJsonAsync();

            Assert.Equal(expectedGranted, body.GetProperty("granted").GetBoolean());
            Assert.Equal(expectedGranted ? "Onay" : "Mesai Dışı", body.GetProperty("message").GetString());
        }

        [Fact]
        public async Task Working_hours_can_be_changed_from_settings()
        {
            using var app = new CardReaderFactory(new Dictionary<string, string?>
            {
                ["Access:WorkStart"] = "08:00:00",
                ["Access:WorkEnd"] = "17:00:00",
            });
            var admin = await app.CreateAdminClientAsync();
            (await admin.AddUserAsync("Ali", "Kaya", "11223344")).EnsureSuccessStatusCode();

            app.Time.SetTime(9, 0);
            var morning = await (await app.CreateClient().ReadCardAsync("11223344")).ReadJsonAsync();
            app.Time.SetTime(18, 0);
            var evening = await (await app.CreateClient().ReadCardAsync("11223344")).ReadJsonAsync();

            Assert.True(morning.GetProperty("granted").GetBoolean());
            Assert.False(evening.GetProperty("granted").GetBoolean());
        }

        [Fact]
        public async Task Every_read_is_logged_with_reason_and_utc_time()
        {
            using var app = new CardReaderFactory();
            var admin = await app.CreateAdminClientAsync();
            (await admin.AddUserAsync("Ayşe", "Yılmaz", "A1B2C3D4")).EnsureSuccessStatusCode();

            app.Time.SetTime(12, 0, 5);
            await app.CreateClient().ReadCardAsync("A1B2C3D4");
            app.Time.SetTime(12, 0, 10);
            await app.CreateClient().ReadCardAsync("99999999");

            var logs = await admin.GetJsonAsync("/api/logs");
            Assert.Equal(2, logs.GetArrayLength());

            var newest = logs[0];
            Assert.Equal("99999999", newest.GetProperty("cardUid").GetString());
            Assert.False(newest.GetProperty("isGranted").GetBoolean());
            Assert.Equal("Yetkisiz Kart", newest.GetProperty("reason").GetString());
            Assert.Equal("Tanımsız", newest.GetProperty("userName").GetString());
            Assert.Equal("2026-01-15T12:00:10Z", newest.GetProperty("accessTime").GetString());

            var older = logs[1];
            Assert.Equal("Ayşe Yılmaz", older.GetProperty("userName").GetString());
            Assert.Equal("Onay", older.GetProperty("reason").GetString());
        }

        [Fact]
        public async Task Log_reason_does_not_change_when_user_is_deleted_later()
        {
            using var app = new CardReaderFactory();
            var admin = await app.CreateAdminClientAsync();
            (await admin.AddUserAsync("Ali", "Kaya", "11223344")).EnsureSuccessStatusCode();

            app.Time.SetTime(7, 0);
            await app.CreateClient().ReadCardAsync("11223344");
            (await admin.DeleteAsync("/api/users/11223344")).EnsureSuccessStatusCode();

            var log = (await admin.GetJsonAsync("/api/logs"))[0];
            Assert.Equal("Mesai Dışı", log.GetProperty("reason").GetString());
            Assert.Equal("Tanımsız", log.GetProperty("userName").GetString());
        }

        [Fact]
        public async Task Old_logs_keep_their_owner_when_card_is_given_to_someone_else()
        {
            using var app = new CardReaderFactory();
            var admin = await app.CreateAdminClientAsync();
            (await admin.AddUserAsync("Ali", "Kaya", "11223344")).EnsureSuccessStatusCode();
            await app.CreateClient().ReadCardAsync("11223344");

            (await admin.DeleteAsync("/api/users/11223344")).EnsureSuccessStatusCode();
            (await admin.AddUserAsync("Zeynep", "Demir", "11223344")).EnsureSuccessStatusCode();

            var log = (await admin.GetJsonAsync("/api/logs"))[0];
            Assert.NotEqual("Zeynep Demir", log.GetProperty("userName").GetString());
        }

        [Fact]
        public async Task Device_endpoint_needs_no_login()
        {
            using var app = new CardReaderFactory();
            var response = await app.CreateClient().ReadCardAsync("12345678");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        [Fact]
        public async Task Empty_uid_is_rejected_and_not_logged()
        {
            using var app = new CardReaderFactory();
            var response = await app.CreateClient().ReadCardAsync("");
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

            var admin = await app.CreateAdminClientAsync();
            Assert.Equal(0, (await admin.GetJsonAsync("/api/logs")).GetArrayLength());
        }
    }
}
