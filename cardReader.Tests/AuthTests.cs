using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;

namespace CardReader.Tests
{
    public class AuthTests
    {
        [Theory]
        [InlineData("GET", "/api/logs")]
        [InlineData("GET", "/api/users")]
        [InlineData("POST", "/api/logs/clear")]
        [InlineData("POST", "/api/users")]
        [InlineData("PUT", "/api/users/A1B2C3D4")]
        [InlineData("DELETE", "/api/users/A1B2C3D4")]
        [InlineData("POST", "/api/users/delete")]
        public async Task Admin_endpoints_require_login(string method, string url)
        {
            using var app = new CardReaderFactory();
            var request = new HttpRequestMessage(new HttpMethod(method), url)
            {
                Content = method is "GET" or "DELETE" ? null : JsonContent.Create(new { }),
            };

            var response = await app.CreateClient().SendAsync(request);

            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }

        [Fact]
        public async Task Default_pin_is_1234()
        {
            using var app = new CardReaderFactory();
            var token = await app.CreateClient().LoginAsync("1234");
            Assert.False(string.IsNullOrWhiteSpace(token));
        }

        [Fact]
        public async Task Wrong_pin_is_rejected()
        {
            using var app = new CardReaderFactory();
            var response = await app.CreateClient().PostAsJsonAsync("/api/auth/login", new { pin = "0000" });
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }

        [Fact]
        public async Task Invalid_token_is_rejected()
        {
            using var app = new CardReaderFactory();
            var client = app.CreateClient();
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "bozuk-token");

            var response = await client.GetAsync("/api/logs");
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }

        [Fact]
        public async Task Changing_pin_replaces_old_pin_and_old_sessions()
        {
            using var app = new CardReaderFactory();
            var otherBrowser = await app.CreateAdminClientAsync();
            var admin = await app.CreateAdminClientAsync();

            var response = await admin.PostAsJsonAsync("/api/auth/change-pin", new { currentPin = "1234", newPin = "5678" });
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var newToken = (await response.ReadJsonAsync()).GetProperty("token").GetString();

            // Eski şifre artık çalışmaz, yenisi çalışır
            var oldLogin = await app.CreateClient().PostAsJsonAsync("/api/auth/login", new { pin = "1234" });
            Assert.Equal(HttpStatusCode.Unauthorized, oldLogin.StatusCode);
            await app.CreateClient().LoginAsync("5678");

            // Diğer tarayıcının oturumu düşer, şifreyi değiştirenin yeni token'ı çalışır
            Assert.Equal(HttpStatusCode.Unauthorized, (await otherBrowser.GetAsync("/api/logs")).StatusCode);
            admin.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", newToken);
            Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync("/api/logs")).StatusCode);
        }

        [Fact]
        public async Task Change_pin_validates_current_and_new_pin()
        {
            using var app = new CardReaderFactory();
            var admin = await app.CreateAdminClientAsync();

            var wrongCurrent = await admin.PostAsJsonAsync("/api/auth/change-pin", new { currentPin = "0000", newPin = "5678" });
            Assert.Equal(HttpStatusCode.BadRequest, wrongCurrent.StatusCode);

            var tooShort = await admin.PostAsJsonAsync("/api/auth/change-pin", new { currentPin = "1234", newPin = "12 " });
            Assert.Equal(HttpStatusCode.BadRequest, tooShort.StatusCode);

            await app.CreateClient().LoginAsync("1234");
        }

        [Fact]
        public async Task Login_attempts_are_rate_limited()
        {
            using var app = new CardReaderFactory(new Dictionary<string, string?>
            {
                ["Auth:LoginAttemptsPerMinute"] = "3",
            });
            var client = app.CreateClient();

            for (var i = 0; i < 3; i++)
            {
                await client.PostAsJsonAsync("/api/auth/login", new { pin = "0000" });
            }
            var blocked = await client.PostAsJsonAsync("/api/auth/login", new { pin = "1234" });

            Assert.Equal(HttpStatusCode.TooManyRequests, blocked.StatusCode);
        }

        [Fact]
        public async Task Panel_pages_are_served_without_login()
        {
            using var app = new CardReaderFactory();
            var client = app.CreateClient();

            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/")).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/users.html")).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/js/api.js")).StatusCode);
        }
    }
}
