using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using CardReaderAPI.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace CardReader.Tests
{
    public static class DeviceTestExtensions
    {
        public static async Task<(long Id, string Key)> CreateDeviceAsync(this HttpClient admin, string name, string? door = null, string direction = "Both")
        {
            var response = await admin.PostAsJsonAsync("/api/devices", new { name, doorName = door, direction });
            response.EnsureSuccessStatusCode();
            var body = await response.ReadJsonAsync();
            return (body.GetProperty("deviceId").GetInt64(), body.GetProperty("key").GetString()!);
        }

        public static Task<HttpResponseMessage> ReadCardWithKeyAsync(this HttpClient client, string uid, string key)
        {
            var request = new HttpRequestMessage(HttpMethod.Post, "/api/access")
            {
                Content = new StringContent($"{{\"CardUID\":\"{uid}\"}}", Encoding.UTF8, "application/json"),
            };
            request.Headers.Add("X-Device-Key", key);
            return client.SendAsync(request);
        }

        public static async Task<string> MessageAsync(this Task<HttpResponseMessage> response) =>
            (await (await response).ReadJsonAsync()).GetProperty("message").GetString()!;

        public static Task<HttpResponseMessage> SendWithKeyAsync(this HttpClient client, HttpMethod method, string url, string key, HttpContent? content = null)
        {
            var request = new HttpRequestMessage(method, url) { Content = content };
            request.Headers.Add("X-Device-Key", key);
            return client.SendAsync(request);
        }

        public static async Task<long> CreateGroupAsync(this HttpClient admin, string name, string start, string end, int[] days, string[]? doors = null)
        {
            var response = await admin.PostAsJsonAsync("/api/groups", new { name, workStart = start, workEnd = end, days, doors = doors ?? Array.Empty<string>() });
            response.EnsureSuccessStatusCode();
            return (await response.ReadJsonAsync()).GetProperty("groupId").GetInt64();
        }

        public static Task<HttpResponseMessage> AddUserToGroupAsync(this HttpClient admin, string first, string last, string uid, long groupId) =>
            admin.PostAsJsonAsync("/api/users", new { FirstName = first, LastName = last, CardUid = uid, GroupId = groupId });
    }

    public class DeviceTests
    {
        [Fact]
        public async Task Device_with_valid_key_is_identified_in_logs()
        {
            using var app = new CardReaderFactory();
            var admin = await app.CreateAdminClientAsync();
            (await admin.AddUserAsync("Ali", "Kaya", "11223344")).EnsureSuccessStatusCode();
            var (_, key) = await admin.CreateDeviceAsync("Ana Kapı Giriş", "Ana Kapı", "In");

            Assert.Equal("Onay", await app.CreateClient().ReadCardWithKeyAsync("11223344", key).MessageAsync());

            var log = (await admin.GetJsonAsync("/api/logs/query"))
                .GetProperty("items")[0];
            Assert.Equal("Ana Kapı Giriş", log.GetProperty("deviceName").GetString());
            Assert.Equal("In", log.GetProperty("direction").GetString());

            var device = (await admin.GetJsonAsync("/api/devices")).GetProperty("devices")[0];
            Assert.NotEqual(JsonValueKind.Null, device.GetProperty("lastSeenUtc").ValueKind);
        }

        [Fact]
        public async Task Invalid_key_is_rejected_and_not_logged()
        {
            using var app = new CardReaderFactory();
            var response = await app.CreateClient().ReadCardWithKeyAsync("11223344", "yanlis-anahtar");

            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            var admin = await app.CreateAdminClientAsync();
            Assert.Equal(0, (await admin.GetJsonAsync("/api/logs")).GetArrayLength());
        }

        [Fact]
        public async Task Keyless_requests_are_rejected_when_key_is_required()
        {
            using var app = new CardReaderFactory(new Dictionary<string, string?> { ["Devices:RequireKey"] = "true" });

            var response = await app.CreateClient().ReadCardAsync("11223344");
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);

            var admin = await app.CreateAdminClientAsync();
            var (_, key) = await admin.CreateDeviceAsync("Kapı");
            Assert.Equal(HttpStatusCode.OK, (await app.CreateClient().ReadCardWithKeyAsync("11223344", key)).StatusCode);
        }

        [Fact]
        public async Task Regenerated_key_replaces_the_old_one()
        {
            using var app = new CardReaderFactory();
            var admin = await app.CreateAdminClientAsync();
            var (id, oldKey) = await admin.CreateDeviceAsync("Kapı");

            var response = await admin.PostAsync($"/api/devices/{id}/regenerate-key", null);
            var newKey = (await response.ReadJsonAsync()).GetProperty("key").GetString()!;

            Assert.Equal(HttpStatusCode.Unauthorized, (await app.CreateClient().ReadCardWithKeyAsync("11223344", oldKey)).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await app.CreateClient().ReadCardWithKeyAsync("11223344", newKey)).StatusCode);
        }

        [Fact]
        public async Task Whitelist_contains_only_cards_allowed_at_this_door()
        {
            using var app = new CardReaderFactory();
            var admin = await app.CreateAdminClientAsync();
            var depoGroup = await admin.CreateGroupAsync("Depo Ekibi", "08:00", "17:00", new[] { 1, 2, 3, 4, 5 }, new[] { "Depo" });

            (await admin.AddUserAsync("Ali", "Kaya", "AAAA0001")).EnsureSuccessStatusCode();
            (await admin.PostAsJsonAsync("/api/users", new { FirstName = "Pasif", LastName = "Kart", CardUid = "AAAA0002", IsActive = false })).EnsureSuccessStatusCode();
            (await admin.PostAsJsonAsync("/api/users", new { FirstName = "Eski", LastName = "Misafir", CardUid = "AAAA0003", ValidUntil = "2026-01-01" })).EnsureSuccessStatusCode();
            (await admin.AddUserToGroupAsync("Depo", "Çalışanı", "AAAA0004", depoGroup)).EnsureSuccessStatusCode();

            var (_, mainKey) = await admin.CreateDeviceAsync("Ana Kapı", "Ana Kapı");
            var (_, depoKey) = await admin.CreateDeviceAsync("Depo", "Depo");

            async Task<string[]> WhitelistAsync(string key)
            {
                var response = await app.CreateClient().SendWithKeyAsync(HttpMethod.Get, "/api/device/whitelist", key);
                response.EnsureSuccessStatusCode();
                return (await response.Content.ReadAsStringAsync()).Split('\n', StringSplitOptions.RemoveEmptyEntries);
            }

            Assert.Equal(new[] { "AAAA0001" }, await WhitelistAsync(mainKey));
            Assert.Equal(new[] { "AAAA0001", "AAAA0004" }, await WhitelistAsync(depoKey));

            var withoutKey = await app.CreateClient().GetAsync("/api/device/whitelist");
            Assert.Equal(HttpStatusCode.Unauthorized, withoutKey.StatusCode);
        }

        [Fact]
        public async Task Offline_decisions_are_logged_with_their_original_time()
        {
            using var app = new CardReaderFactory();
            var admin = await app.CreateAdminClientAsync();
            (await admin.AddUserAsync("Ali", "Kaya", "11223344")).EnsureSuccessStatusCode();
            var (_, key) = await admin.CreateDeviceAsync("Kapı");

            app.Time.SetTime(12, 0);
            var body = JsonContent.Create(new[]
            {
                new { cardUid = "11223344", granted = true, ageSeconds = 600 },
                new { cardUid = "99999999", granted = false, ageSeconds = 60 },
                new { cardUid = "88888888", granted = true, ageSeconds = 999999 },   // çok eski: reddedilir
            });
            var response = await app.CreateClient().SendWithKeyAsync(HttpMethod.Post, "/api/device/offline-logs", key, body);

            Assert.Equal(2, (await response.ReadJsonAsync()).GetProperty("accepted").GetInt32());
            var logs = await admin.GetJsonAsync("/api/logs");
            Assert.Equal(2, logs.GetArrayLength());
            Assert.Equal("Çevrimdışı Ret", logs[0].GetProperty("reason").GetString());
            Assert.Equal("2026-01-15T11:59:00Z", logs[0].GetProperty("accessTime").GetString());
            Assert.Equal("Çevrimdışı Onay", logs[1].GetProperty("reason").GetString());
            Assert.Equal("Ali Kaya", logs[1].GetProperty("userName").GetString());
            Assert.Equal("2026-01-15T11:50:00Z", logs[1].GetProperty("accessTime").GetString());
        }
    }

    public class GroupTests
    {
        [Fact]
        public async Task Group_hours_and_days_replace_the_global_schedule()
        {
            using var app = new CardReaderFactory();
            var admin = await app.CreateAdminClientAsync();
            // 2026-01-15 Perşembe. Grup: hafta içi 06:00 - 10:00
            var groupId = await admin.CreateGroupAsync("Temizlik", "06:00", "10:00", new[] { 1, 2, 3, 4, 5 });
            (await admin.AddUserToGroupAsync("Ayşe", "Temiz", "C1C1C1C1", groupId)).EnsureSuccessStatusCode();
            var device = app.CreateClient();

            app.Time.Set(2026, 1, 15, 7, 0);
            Assert.Equal("Onay", await device.ReadCardAsync("C1C1C1C1").MessageAsync());

            app.Time.Set(2026, 1, 15, 12, 0);   // genel mesai içinde ama grup saatleri dışında
            Assert.Equal("Mesai Dışı", await device.ReadCardAsync("C1C1C1C1").MessageAsync());

            app.Time.Set(2026, 1, 17, 7, 0);    // Cumartesi
            Assert.Equal("Mesai Dışı", await device.ReadCardAsync("C1C1C1C1").MessageAsync());
        }

        [Fact]
        public async Task Overnight_group_shift_counts_night_hours_for_the_starting_day()
        {
            using var app = new CardReaderFactory();
            var admin = await app.CreateAdminClientAsync();
            // Yalnızca Cuma gecesi: 22:00 - 06:00
            var groupId = await admin.CreateGroupAsync("Gece", "22:00", "06:00", new[] { 5 });
            (await admin.AddUserToGroupAsync("Gece", "Bekçisi", "D1D1D1D1", groupId)).EnsureSuccessStatusCode();
            var device = app.CreateClient();

            app.Time.Set(2026, 1, 17, 2, 0);    // Cumartesi 02:00 = Cuma vardiyası
            Assert.Equal("Onay", await device.ReadCardAsync("D1D1D1D1").MessageAsync());

            app.Time.Set(2026, 1, 17, 23, 0);   // Cumartesi 23:00 = Cumartesi vardiyası
            Assert.Equal("Mesai Dışı", await device.ReadCardAsync("D1D1D1D1").MessageAsync());
        }

        [Fact]
        public async Task Group_door_permissions_are_enforced()
        {
            using var app = new CardReaderFactory();
            var admin = await app.CreateAdminClientAsync();
            var groupId = await admin.CreateGroupAsync("Depo Ekibi", "00:00", "23:59", new[] { 1, 2, 3, 4, 5, 6, 7 }, new[] { "Depo" });
            (await admin.AddUserToGroupAsync("Depo", "Çalışanı", "E1E1E1E1", groupId)).EnsureSuccessStatusCode();
            (await admin.AddUserAsync("Genel", "Çalışan", "E2E2E2E2")).EnsureSuccessStatusCode();

            var (_, mainKey) = await admin.CreateDeviceAsync("Ana Kapı", "Ana Kapı");
            var (_, depoKey) = await admin.CreateDeviceAsync("Depo Kapısı", "depo");
            var device = app.CreateClient();

            Assert.Equal("Kapı Yetkisi Yok", await device.ReadCardWithKeyAsync("E1E1E1E1", mainKey).MessageAsync());
            Assert.Equal("Onay", await device.ReadCardWithKeyAsync("E1E1E1E1", depoKey).MessageAsync());
            Assert.Equal("Onay", await device.ReadCardWithKeyAsync("E2E2E2E2", depoKey).MessageAsync());
            // Anahtarsız (kapısı bilinmeyen) eski cihaz kapı kuralına takılmaz
            Assert.Equal("Onay", await device.ReadCardAsync("E1E1E1E1").MessageAsync());
        }

        [Fact]
        public async Task Groups_are_validated_and_deleting_a_group_frees_its_users()
        {
            using var app = new CardReaderFactory();
            var admin = await app.CreateAdminClientAsync();

            Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/groups", new { name = "X", workStart = "25:00", workEnd = "10:00", days = new[] { 1 } })).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/groups", new { name = "X", workStart = "09:00", workEnd = "10:00", days = Array.Empty<int>() })).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await admin.AddUserToGroupAsync("A", "B", "F1F1F1F1", 999)).StatusCode);

            var groupId = await admin.CreateGroupAsync("Sabah", "06:00", "07:00", new[] { 4 });
            Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/groups", new { name = "Sabah", workStart = "06:00", workEnd = "07:00", days = new[] { 4 } })).StatusCode);
            (await admin.AddUserToGroupAsync("A", "B", "F1F1F1F1", groupId)).EnsureSuccessStatusCode();

            app.Time.SetTime(12, 0);
            Assert.Equal("Mesai Dışı", await app.CreateClient().ReadCardAsync("F1F1F1F1").MessageAsync());

            (await admin.DeleteAsync($"/api/groups/{groupId}")).EnsureSuccessStatusCode();
            Assert.Equal(JsonValueKind.Null, (await admin.GetJsonAsync("/api/users"))[0].GetProperty("groupId").ValueKind);
            Assert.Equal("Onay", await app.CreateClient().ReadCardAsync("F1F1F1F1").MessageAsync());
        }
    }

    public class AntiPassbackTests
    {
        [Fact]
        public async Task Same_direction_twice_is_denied_when_enabled()
        {
            using var app = new CardReaderFactory(new Dictionary<string, string?> { ["Access:AntiPassback"] = "true" });
            var admin = await app.CreateAdminClientAsync();
            (await admin.AddUserAsync("Ali", "Kaya", "11223344")).EnsureSuccessStatusCode();
            var (_, inKey) = await admin.CreateDeviceAsync("Giriş", "Ana Kapı", "In");
            var (_, outKey) = await admin.CreateDeviceAsync("Çıkış", "Ana Kapı", "Out");
            var device = app.CreateClient();

            app.Time.SetTime(12, 0);
            Assert.Equal("Onay", await device.ReadCardWithKeyAsync("11223344", inKey).MessageAsync());
            app.Time.SetTime(12, 1);
            Assert.Equal("Zaten İçeride", await device.ReadCardWithKeyAsync("11223344", inKey).MessageAsync());
            app.Time.SetTime(13, 0);
            Assert.Equal("Onay", await device.ReadCardWithKeyAsync("11223344", outKey).MessageAsync());
            app.Time.SetTime(13, 5);
            Assert.Equal("Zaten Dışarıda", await device.ReadCardWithKeyAsync("11223344", outKey).MessageAsync());
            app.Time.SetTime(14, 0);
            Assert.Equal("Onay", await device.ReadCardWithKeyAsync("11223344", inKey).MessageAsync());
        }

        [Fact]
        public async Task Anti_passback_resets_after_configured_hours_and_is_off_by_default()
        {
            using var app = new CardReaderFactory(new Dictionary<string, string?>
            {
                ["Access:AntiPassback"] = "true",
                ["Access:AntiPassbackResetHours"] = "2",
            });
            var admin = await app.CreateAdminClientAsync();
            (await admin.AddUserAsync("Ali", "Kaya", "11223344")).EnsureSuccessStatusCode();
            var (_, inKey) = await admin.CreateDeviceAsync("Giriş", "Ana Kapı", "In");

            app.Time.SetTime(12, 0);
            await app.CreateClient().ReadCardWithKeyAsync("11223344", inKey);
            app.Time.SetTime(14, 30);
            Assert.Equal("Onay", await app.CreateClient().ReadCardWithKeyAsync("11223344", inKey).MessageAsync());

            using var defaults = new CardReaderFactory();
            var admin2 = await defaults.CreateAdminClientAsync();
            (await admin2.AddUserAsync("Ali", "Kaya", "11223344")).EnsureSuccessStatusCode();
            var (_, key2) = await admin2.CreateDeviceAsync("Giriş", "Ana Kapı", "In");
            await defaults.CreateClient().ReadCardWithKeyAsync("11223344", key2);
            Assert.Equal("Onay", await defaults.CreateClient().ReadCardWithKeyAsync("11223344", key2).MessageAsync());
        }

        [Fact]
        public async Task Present_report_and_attendance_use_directions()
        {
            using var app = new CardReaderFactory();
            var admin = await app.CreateAdminClientAsync();
            (await admin.AddUserAsync("Ali", "Kaya", "11223344")).EnsureSuccessStatusCode();
            (await admin.AddUserAsync("Veli", "Demir", "55667788")).EnsureSuccessStatusCode();
            var (_, inKey) = await admin.CreateDeviceAsync("Giriş", "Ana Kapı", "In");
            var (_, outKey) = await admin.CreateDeviceAsync("Çıkış", "Ana Kapı", "Out");
            var device = app.CreateClient();

            app.Time.SetTime(10, 0); await device.ReadCardWithKeyAsync("11223344", inKey);
            app.Time.SetTime(10, 10); await device.ReadCardWithKeyAsync("55667788", inKey);
            app.Time.SetTime(12, 0); await device.ReadCardWithKeyAsync("11223344", outKey);   // öğle arası
            app.Time.SetTime(13, 0); await device.ReadCardWithKeyAsync("11223344", inKey);
            app.Time.SetTime(17, 0); await device.ReadCardWithKeyAsync("55667788", outKey);
            app.Time.SetTime(18, 0);

            var present = await admin.GetJsonAsync("/api/reports/present");
            Assert.Equal(1, present.GetArrayLength());
            Assert.Equal("Ali Kaya", present[0].GetProperty("name").GetString());
            Assert.Equal("2026-01-15T13:00:00Z", present[0].GetProperty("sinceUtc").GetString());

            var rows = (await admin.GetJsonAsync("/api/reports/attendance?from=2026-01-15&to=2026-01-15")).GetProperty("rows");
            var ali = rows.EnumerateArray().Single(r => r.GetProperty("name").GetString() == "Ali Kaya");
            // Giriş: ilk giriş okutması (10:00), çıkış: son çıkış okutması (12:00)
            Assert.Equal("2026-01-15T10:00:00Z", ali.GetProperty("firstAccess").GetString());
            Assert.Equal("2026-01-15T12:00:00Z", ali.GetProperty("lastAccess").GetString());
        }
    }

    public class LogQueryAndLiveTests
    {
        [Fact]
        public async Task Logs_can_be_paged_and_filtered_on_the_server()
        {
            using var app = new CardReaderFactory();
            var admin = await app.CreateAdminClientAsync();
            (await admin.AddUserAsync("Ayşe", "Yılmaz", "A1B2C3D4")).EnsureSuccessStatusCode();
            var device = app.CreateClient();

            for (var i = 0; i < 20; i++)
            {
                app.Time.Set(2026, 1, 10 + (i % 3), 12, i);
                await device.ReadCardAsync(i % 4 == 0 ? "99999999" : "A1B2C3D4");
            }

            var page2 = await admin.GetJsonAsync("/api/logs/query?page=2&pageSize=15");
            Assert.Equal(20, page2.GetProperty("total").GetInt32());
            Assert.Equal(5, page2.GetProperty("items").GetArrayLength());

            var denied = await admin.GetJsonAsync("/api/logs/query?status=denied");
            Assert.Equal(5, denied.GetProperty("total").GetInt32());

            var search = await admin.GetJsonAsync("/api/logs/query?search=ayşe");
            Assert.Equal(15, search.GetProperty("total").GetInt32());

            var oneDay = await admin.GetJsonAsync("/api/logs/query?from=2026-01-11&to=2026-01-11&all=true");
            Assert.Equal(7, oneDay.GetProperty("total").GetInt32());
            Assert.Equal(7, oneDay.GetProperty("items").GetArrayLength());

            var byCard = await admin.GetJsonAsync("/api/logs/query?cardUid=99999999&all=true");
            Assert.Equal(5, byCard.GetProperty("items").GetArrayLength());
        }

        [Fact]
        public async Task Stats_count_today_in_local_time()
        {
            using var app = new CardReaderFactory();
            var device = app.CreateClient();
            app.Time.Set(2026, 1, 14, 12, 0); await device.ReadCardAsync("99999999");
            app.Time.Set(2026, 1, 15, 9, 0); await device.ReadCardAsync("99999999");

            var admin = await app.CreateAdminClientAsync();
            var stats = await admin.GetJsonAsync("/api/logs/stats");
            Assert.Equal(2, stats.GetProperty("total").GetInt32());
            Assert.Equal(0, stats.GetProperty("todayGranted").GetInt32());
            Assert.Equal(1, stats.GetProperty("todayDenied").GetInt32());
        }

        [Fact]
        public async Task Live_stream_pushes_each_decision()
        {
            using var app = new CardReaderFactory();
            var admin = await app.CreateAdminClientAsync();

            using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            using var response = await admin.GetAsync("/api/live", HttpCompletionOption.ResponseHeadersRead, cancel.Token);
            Assert.Equal("text/event-stream", response.Content.Headers.ContentType?.MediaType);
            using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(cancel.Token));

            await app.CreateClient().ReadCardAsync("FFFF0000");

            string? data = null;
            while (data is null)
            {
                var line = await reader.ReadLineAsync(cancel.Token);
                if (line is not null && line.StartsWith("data:", StringComparison.Ordinal)) data = line[5..].Trim();
            }

            var message = JsonDocument.Parse(data).RootElement;
            Assert.Equal("FFFF0000", message.GetProperty("cardUid").GetString());
            Assert.False(message.GetProperty("granted").GetBoolean());
            Assert.Equal("Yetkisiz Kart", message.GetProperty("reason").GetString());
        }
    }

    public class PhotoAuditBackupTests
    {
        private static readonly byte[] TinyJpeg = { 0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46, 0x00, 0xFF, 0xD9 };

        private static ByteArrayContent Image(byte[] data, string type = "image/jpeg")
        {
            var content = new ByteArrayContent(data);
            content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(type);
            return content;
        }

        [Fact]
        public async Task Photos_are_stored_on_the_server()
        {
            using var app = new CardReaderFactory();
            var admin = await app.CreateAdminClientAsync();
            (await admin.AddUserAsync("Ali", "Kaya", "11223344")).EnsureSuccessStatusCode();

            Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync("/api/users/11223344/photo")).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await admin.PutAsync("/api/users/11223344/photo", Image(TinyJpeg))).StatusCode);

            var photo = await admin.GetAsync("/api/users/11223344/photo");
            Assert.Equal("image/jpeg", photo.Content.Headers.ContentType?.MediaType);
            Assert.Equal(TinyJpeg, await photo.Content.ReadAsByteArrayAsync());
            Assert.True((await admin.GetJsonAsync("/api/users"))[0].GetProperty("hasPhoto").GetBoolean());

            // Kart değişse de fotoğraf kullanıcıyla kalır
            (await admin.PutAsJsonAsync("/api/users/11223344", new { FirstName = "Ali", LastName = "Kaya", CardUid = "99887766" })).EnsureSuccessStatusCode();
            Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync("/api/users/99887766/photo")).StatusCode);

            Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsync("/api/users/99887766/photo", Image(TinyJpeg, "text/plain"))).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsync("/api/users/99887766/photo", Image(new byte[3 * 1024 * 1024]))).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await app.CreateClient().GetAsync("/api/users/99887766/photo")).StatusCode);

            (await admin.DeleteAsync("/api/users/99887766")).EnsureSuccessStatusCode();
            (await admin.AddUserAsync("Yeni", "Kişi", "99887766")).EnsureSuccessStatusCode();
            Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync("/api/users/99887766/photo")).StatusCode);
        }

        [Fact]
        public async Task Admin_actions_are_recorded_without_secrets()
        {
            using var app = new CardReaderFactory();
            var admin = await app.CreateAdminClientAsync();
            await app.CreateClient().PostAsJsonAsync("/api/auth/login", new { pin = "0000" });
            (await admin.AddUserAsync("Ali", "Kaya", "11223344")).EnsureSuccessStatusCode();
            await admin.AddUserAsync("Ali", "Kaya", "11223344");   // başarısız: kaydedilmez
            (await admin.DeleteAsync("/api/users/11223344")).EnsureSuccessStatusCode();
            (await admin.PostAsJsonAsync("/api/auth/change-pin", new { currentPin = "1234", newPin = "98765" })).EnsureSuccessStatusCode();

            admin.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", await app.CreateClient().LoginAsync("98765"));
            var audit = await admin.GetJsonAsync("/api/audit?pageSize=100");
            var actions = audit.GetProperty("items").EnumerateArray().Select(a => a.GetProperty("action").GetString()).ToList();

            Assert.Contains("Panel girişi", actions);
            Assert.Contains("Hatalı şifre denemesi", actions);
            Assert.Single(actions, a => a == "Kullanıcı eklendi");
            Assert.Contains("Kullanıcı silindi", actions);
            Assert.Contains("Yönetici şifresi değiştirildi", actions);

            var raw = audit.GetRawText();
            Assert.Contains("11223344", raw);
            Assert.DoesNotContain("98765", raw);
        }

        [Fact]
        public async Task Backup_can_be_restored_from_the_panel_keeping_the_current_pin()
        {
            using var app = new CardReaderFactory();
            var admin = await app.CreateAdminClientAsync();
            (await admin.AddUserAsync("Eski", "Kullanıcı", "11111111")).EnsureSuccessStatusCode();

            var backup = await admin.PostAsync("/api/backups", null);
            var name = (await backup.ReadJsonAsync()).GetProperty("name").GetString()!;

            (await admin.AddUserAsync("Yeni", "Kullanıcı", "22222222")).EnsureSuccessStatusCode();
            var changed = await admin.PostAsJsonAsync("/api/auth/change-pin", new { currentPin = "1234", newPin = "5555" });
            admin.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue(
                "Bearer", (await changed.ReadJsonAsync()).GetProperty("token").GetString());

            var list = await admin.GetJsonAsync("/api/backups");
            Assert.Contains(list.EnumerateArray(), b => b.GetProperty("name").GetString() == name);

            var download = await admin.GetAsync($"/api/backups/{name}");
            Assert.Equal(HttpStatusCode.OK, download.StatusCode);
            Assert.StartsWith("SQLite format 3", Encoding.ASCII.GetString(await download.Content.ReadAsByteArrayAsync(), 0, 15));

            Assert.Equal(HttpStatusCode.OK, (await admin.PostAsync($"/api/backups/{name}/restore", null)).StatusCode);

            var users = await admin.GetJsonAsync("/api/users");
            Assert.Equal(1, users.GetArrayLength());
            Assert.Equal("11111111", users[0].GetProperty("cardUid").GetString());

            // Şifre geri yüklemeden etkilenmez
            await app.CreateClient().LoginAsync("5555");

            Assert.Equal(HttpStatusCode.NotFound, (await admin.PostAsync("/api/backups/..%2Fsecret.db/restore", null)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync("/api/backups/olmayan.db")).StatusCode);
        }
    }
}
