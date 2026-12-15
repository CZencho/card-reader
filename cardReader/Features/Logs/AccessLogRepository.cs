using System.Globalization;
using CardReaderAPI.Infrastructure;

namespace CardReaderAPI.Features.Logs
{
    // Panele gönderilen log satırı (JSON: cardUid, accessTime, isGranted, reason, userName — önceki yanıtla aynı)
    // accessTime artık UTC olarak işaretli gönderilir (sonu "Z"), tarayıcı kendi saat dilimine çevirir.
    public sealed record AccessLogItem(string CardUid, DateTime AccessTime, bool IsGranted, string Reason, string UserName);

    // Puantaj hesabı için onaylanmış geçiş (kullanıcı yoksa ad alanları null)
    public sealed record GrantedAccess(string CardUid, DateTime AccessTimeUtc, long? UserId, string? FirstName, string? LastName);

    public sealed class AccessLogRepository
    {
        public const string UnknownUserName = "Tanımsız";

        private readonly SqliteConnectionFactory _db;

        public AccessLogRepository(SqliteConnectionFactory db)
        {
            _db = db;
        }

        // Karar anındaki neden ve kullanıcı da kaydedilir; sonradan kullanıcı silinse bile geçmiş değişmez.
        public void Add(string cardUid, long? userId, bool isGranted, string reason, DateTimeOffset accessTimeUtc)
        {
            using var connection = _db.Open();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = @"
                INSERT INTO AccessLogs (CardUid, AccessTime, IsGranted, Reason, UserId)
                VALUES (@uid, @time, @granted, @reason, @userId)";
            cmd.Parameters.AddWithValue("@uid", cardUid);
            // CURRENT_TIMESTAMP ile aynı biçim (UTC, "yyyy-MM-dd HH:mm:ss")
            cmd.Parameters.AddWithValue("@time", accessTimeUtc.UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
            cmd.Parameters.AddWithValue("@granted", isGranted ? 1 : 0);
            cmd.Parameters.AddWithValue("@reason", reason);
            cmd.Parameters.AddWithValue("@userId", (object?)userId ?? DBNull.Value);
            cmd.ExecuteNonQuery();
        }

        // Logları kullanıcı tablosuyla birleştirerek döndürür (en yeni en üstte)
        public List<AccessLogItem> GetAll()
        {
            var logs = new List<AccessLogItem>();
            using var connection = _db.Open();
            using var cmd = connection.CreateCommand();

            // Yeni kayıtlarda kullanıcı UserId ile bulunur (kart başkasına verilse bile isim doğru kalır).
            // UserId'si olmayan kayıtlarda önceki gibi kart UID'si ile eşleştirilir.
            cmd.CommandText = @"
                SELECT L.CardUid, L.AccessTime, L.IsGranted, L.Reason, U.FirstName, U.LastName
                FROM AccessLogs L
                LEFT JOIN Users U
                    ON U.UserId = COALESCE(L.UserId, (SELECT U2.UserId FROM Users U2 WHERE U2.CardUid = L.CardUid))
                ORDER BY L.AccessTime DESC, L.LogId DESC";

            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                var uid = reader.GetString(0);
                var accessTime = DateTime.SpecifyKind(reader.GetDateTime(1), DateTimeKind.Utc);
                var granted = reader.GetInt32(2) == 1;
                var storedReason = reader.IsDBNull(3) ? null : reader.GetString(3);
                var hasUser = !reader.IsDBNull(4);
                var fullName = hasUser ? reader.GetString(4) + " " + reader.GetString(5) : UnknownUserName;

                // Neden kaydı olmayan eski satırlar için önceki hesaplama korunur
                var reason = storedReason ?? (granted ? "Onay" : (hasUser ? "Mesai Dışı" : "Yetkisiz Kart"));

                logs.Add(new AccessLogItem(uid, accessTime, granted, reason, fullName));
            }
            return logs;
        }

        // [fromUtc, toUtc) aralığındaki onaylanmış geçişler, eskiden yeniye
        public List<GrantedAccess> GetGrantedBetween(DateTimeOffset fromUtc, DateTimeOffset toUtc)
        {
            var result = new List<GrantedAccess>();
            using var connection = _db.Open();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = @"
                SELECT L.CardUid, L.AccessTime, U.UserId, U.FirstName, U.LastName
                FROM AccessLogs L
                LEFT JOIN Users U
                    ON U.UserId = COALESCE(L.UserId, (SELECT U2.UserId FROM Users U2 WHERE U2.CardUid = L.CardUid))
                WHERE L.IsGranted = 1 AND L.AccessTime >= @from AND L.AccessTime < @to
                ORDER BY L.AccessTime, L.LogId";
            cmd.Parameters.AddWithValue("@from", DbValues.FromUtc(fromUtc));
            cmd.Parameters.AddWithValue("@to", DbValues.FromUtc(toUtc));

            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                result.Add(new GrantedAccess(
                    reader.GetString(0),
                    DbValues.ReadUtc(reader, 1),
                    reader.IsDBNull(2) ? (long?)null : reader.GetInt64(2),
                    reader.IsDBNull(3) ? null : reader.GetString(3),
                    reader.IsDBNull(4) ? null : reader.GetString(4)));
            }
            return result;
        }

        public void Clear()
        {
            using var connection = _db.Open();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = "DELETE FROM AccessLogs";
            cmd.ExecuteNonQuery();
        }
    }
}
