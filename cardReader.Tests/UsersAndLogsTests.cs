using System.Net;
using System.Net.Http.Json;
using CardReaderAPI.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace CardReader.Tests
{
    public class UsersAndLogsTests
    {
        [Fact]
        public async Task Users_can_be_added_listed_updated_and_deleted()
        {
            using var app = new CardReaderFactory();
            var admin = await app.CreateAdminClientAsync();

            var add = await admin.AddUserAsync("Ayşe", "Yılmaz", "A1B2C3D4");
            Assert.Equal(HttpStatusCode.OK, add.StatusCode);
            Assert.True((await add.ReadJsonAsync()).GetProperty("success").GetBoolean());

            var list = await admin.GetJsonAsync("/api/users");
            Assert.Equal(1, list.GetArrayLength());
            Assert.Equal("Ayşe", list[0].GetProperty("firstName").GetString());
            Assert.Equal("Yılmaz", list[0].GetProperty("lastName").GetString());
            Assert.Equal("A1B2C3D4", list[0].GetProperty("cardUid").GetString());

            var update = await admin.PutAsJsonAsync("/api/users/A1B2C3D4", new { FirstName = "Ayşe", LastName = "Yıldız", CardUid = "A1B2C3D5" });
            Assert.Equal(HttpStatusCode.OK, update.StatusCode);
            list = await admin.GetJsonAsync("/api/users");
            Assert.Equal("Yıldız", list[0].GetProperty("lastName").GetString());
            Assert.Equal("A1B2C3D5", list[0].GetProperty("cardUid").GetString());

            Assert.Equal(HttpStatusCode.OK, (await admin.DeleteAsync("/api/users/A1B2C3D5")).StatusCode);
            Assert.Equal(0, (await admin.GetJsonAsync("/api/users")).GetArrayLength());
        }

        [Fact]
        public async Task Duplicate_card_is_rejected()
        {
            using var app = new CardReaderFactory();
            var admin = await app.CreateAdminClientAsync();
            (await admin.AddUserAsync("Ali", "Kaya", "11223344")).EnsureSuccessStatusCode();

            var duplicate = await admin.AddUserAsync("Veli", "Kaya", "11223344");

            Assert.Equal(HttpStatusCode.BadRequest, duplicate.StatusCode);
            Assert.False((await duplicate.ReadJsonAsync()).GetProperty("success").GetBoolean());
        }

        [Fact]
        public async Task Empty_card_uid_is_rejected()
        {
            using var app = new CardReaderFactory();
            var admin = await app.CreateAdminClientAsync();

            var response = await admin.AddUserAsync("Ali", "Kaya", "  ");
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        [Fact]
        public async Task Updating_or_deleting_unknown_user_returns_not_found()
        {
            using var app = new CardReaderFactory();
            var admin = await app.CreateAdminClientAsync();

            var update = await admin.PutAsJsonAsync("/api/users/YOK", new { FirstName = "A", LastName = "B", CardUid = "C" });
            Assert.Equal(HttpStatusCode.NotFound, update.StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await admin.DeleteAsync("/api/users/YOK")).StatusCode);
        }

        [Fact]
        public async Task Legacy_delete_endpoint_still_works()
        {
            using var app = new CardReaderFactory();
            var admin = await app.CreateAdminClientAsync();
            (await admin.AddUserAsync("Ali", "Kaya", "11223344")).EnsureSuccessStatusCode();

            var response = await admin.PostAsJsonAsync("/api/users/delete", new { UID = "11223344" });

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal(0, (await admin.GetJsonAsync("/api/users")).GetArrayLength());
        }

        [Fact]
        public async Task Logs_can_be_cleared()
        {
            using var app = new CardReaderFactory();
            var admin = await app.CreateAdminClientAsync();
            await app.CreateClient().ReadCardAsync("11223344");

            Assert.Equal(HttpStatusCode.OK, (await admin.PostAsync("/api/logs/clear", null)).StatusCode);
            Assert.Equal(0, (await admin.GetJsonAsync("/api/logs")).GetArrayLength());
        }

        [Fact]
        public async Task Backup_creates_a_copy_and_keeps_only_the_newest_files()
        {
            using var app = new CardReaderFactory(new Dictionary<string, string?>
            {
                ["Backup:RetentionCount"] = "2",
            });
            await app.CreateClient().ReadCardAsync("11223344");

            Directory.CreateDirectory(app.BackupFolder);
            File.WriteAllText(Path.Combine(app.BackupFolder, "backup_20200101_0300.db"), "eski");
            File.WriteAllText(Path.Combine(app.BackupFolder, "backup_20200102_0300.db"), "eski");

            var backupService = app.Services.GetRequiredService<DatabaseBackupService>();
            var name = backupService.BackupNow();

            Assert.NotNull(name);
            Assert.True(File.Exists(Path.Combine(app.BackupFolder, name)));
            var remaining = Directory.GetFiles(app.BackupFolder, "backup_*.db").Select(f => Path.GetFileName(f)).OrderBy(n => n).ToArray();
            Assert.Equal(2, remaining.Length);
            Assert.DoesNotContain("backup_20200101_0300.db", remaining);
        }
    }
}
