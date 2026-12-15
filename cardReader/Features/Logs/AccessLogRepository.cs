using System.Text;
using CardReaderAPI.Infrastructure;
using Microsoft.Data.Sqlite;

namespace CardReaderAPI.Features.Logs
{
    // Panele gönderilen log satırı (JSON: logId, cardUid, accessTime, isGranted, reason, userName, deviceName,
    // direction, isManual, note). accessTime UTC olarak işaretli gönderilir (sonu "Z").
    public sealed record AccessLogItem(
        string CardUid,
        DateTime AccessTime,
        bool IsGranted,
        string Reason,
        string UserName,
        string? DeviceName = null,
        string? Direction = null,
        long LogId = 0,
        bool IsManual = false,
        string? Note = null);

    public sealed record LogRecord(long LogId, string CardUid, long? UserId, DateTime AccessTimeUtc, bool IsGranted, string? Direction, bool IsManual);

    // Puantaj hesabı için onaylanmış geçiş (kullanıcı yoksa ad alanları null)
    public sealed record GrantedAccess(
        string CardUid,
        DateTime AccessTimeUtc,
        long? UserId,
        string? FirstName,
        string? LastName,
        string? Direction = null,
        long? GroupId = null);

    // Şu an içeride olan kişi
    public sealed record PresentPerson(string Name, string CardUid, DateTime SinceUtc, string? DeviceName);

    // Sayfalı log sorgusu. FromUtc/ToUtc: [başlangıç, bitiş) aralığı
    public sealed record LogQuery(
        string? Search = null,
        bool? Granted = null,
        DateTimeOffset? FromUtc = null,
        DateTimeOffset? ToUtc = null,
        string? CardUid = null,
        int Page = 1,
        int PageSize = 15,
        bool All = false);

    public sealed record LogStats(int Total, int TodayGranted, int TodayDenied);

    public sealed class AccessLogRepository
    {
        public const string UnknownUserName = "Tanımsız";

        // Log ile kullanıcıyı ve cihazı birleştiren ortak sorgu parçası.
        // Yeni kayıtlarda kullanıcı UserId ile bulunur (kart başkasına verilse bile isim doğru kalır);
        // UserId'si olmayan eski kayıtlarda kart UID'si ile eşleştirilir.
        private const string FromWithJoins = @"
            FROM AccessLogs L
            LEFT JOIN Users U
                ON U.UserId = COALESCE(L.UserId, (SELECT U2.UserId FROM Users U2 WHERE U2.CardUid = L.CardUid))
            LEFT JOIN Devices D ON D.DeviceId = L.DeviceId";

        private const string ItemColumns =
            "L.CardUid, L.AccessTime, L.IsGranted, L.Reason, U.FirstName, U.LastName, D.Name, L.Direction, L.LogId, L.IsManual, L.Note";

        private readonly SqliteConnectionFactory _db;

        public AccessLogRepository(SqliteConnectionFactory db)
        {
            _db = db;
        }

        // Karar anındaki neden, kullanıcı, cihaz ve yön de kaydedilir; sonradan kullanıcı silinse bile geçmiş değişmez.
        public long Add(
            string cardUid,
            long? userId,
            bool isGranted,
            string reason,
            DateTimeOffset accessTimeUtc,
            long? deviceId = null,
            string? direction = null,
            bool isManual = false,
            string? note = null,
            string? editedBy = null)
        {
            using var connection = _db.Open();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = @"
                INSERT INTO AccessLogs (CardUid, AccessTime, IsGranted, Reason, UserId, DeviceId, Direction, IsManual, Note, EditedBy)
                VALUES (@uid, @time, @granted, @reason, @userId, @deviceId, @direction, @manual, @note, @editedBy);
                SELECT last_insert_rowid();";
            cmd.Parameters.AddWithValue("@manual", isManual ? 1 : 0);
            cmd.Parameters.AddWithValue("@note", DbValues.OrNull(note));
            cmd.Parameters.AddWithValue("@editedBy", DbValues.OrNull(editedBy));
            cmd.Parameters.AddWithValue("@uid", cardUid);
            // CURRENT_TIMESTAMP ile aynı biçim (UTC, "yyyy-MM-dd HH:mm:ss")
            cmd.Parameters.AddWithValue("@time", DbValues.FromUtc(accessTimeUtc));
            cmd.Parameters.AddWithValue("@granted", isGranted ? 1 : 0);
            cmd.Parameters.AddWithValue("@reason", reason);
            cmd.Parameters.AddWithValue("@userId", DbValues.OrNull(userId));
            cmd.Parameters.AddWithValue("@deviceId", DbValues.OrNull(deviceId));
            cmd.Parameters.AddWithValue("@direction", DbValues.OrNull(direction));
            return Convert.ToInt64(cmd.ExecuteScalar());
        }

        public LogRecord? Find(long logId)
        {
            using var connection = _db.Open();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = "SELECT LogId, CardUid, UserId, AccessTime, IsGranted, Direction, IsManual FROM AccessLogs WHERE LogId = @id";
            cmd.Parameters.AddWithValue("@id", logId);
            using var reader = cmd.ExecuteReader();
            return reader.Read()
                ? new LogRecord(reader.GetInt64(0), reader.GetString(1), DbValues.ReadNullableLong(reader, 2), DbValues.ReadUtc(reader, 3),
                    reader.GetInt64(4) == 1, DbValues.ReadNullableString(reader, 5), reader.GetInt64(6) == 1)
                : null;
        }

        // Elle düzeltme: zaman, yön ve not değişir; kayıt "elle düzeltildi" olarak işaretlenir
        public int UpdateManual(long logId, DateTimeOffset accessTimeUtc, string? direction, string? note, string? editedBy)
        {
            using var connection = _db.Open();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = @"
                UPDATE AccessLogs SET AccessTime = @time, Direction = @direction, Note = @note, EditedBy = @editedBy, IsManual = 1
                WHERE LogId = @id";
            cmd.Parameters.AddWithValue("@time", DbValues.FromUtc(accessTimeUtc));
            cmd.Parameters.AddWithValue("@direction", DbValues.OrNull(direction));
            cmd.Parameters.AddWithValue("@note", DbValues.OrNull(note));
            cmd.Parameters.AddWithValue("@editedBy", DbValues.OrNull(editedBy));
            cmd.Parameters.AddWithValue("@id", logId);
            return cmd.ExecuteNonQuery();
        }

        public int Delete(long logId)
        {
            using var connection = _db.Open();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = "DELETE FROM AccessLogs WHERE LogId = @id";
            cmd.Parameters.AddWithValue("@id", logId);
            return cmd.ExecuteNonQuery();
        }

        // Tüm loglar (en yeni en üstte). Büyük tablolarda Query tercih edilmeli.
        public List<AccessLogItem> GetAll() => Query(new LogQuery(All: true)).Items;

        public (List<AccessLogItem> Items, int Total) Query(LogQuery query)
        {
            using var connection = _db.Open();
            using var cmd = connection.CreateCommand();

            var where = new StringBuilder(" WHERE 1 = 1");
            if (!string.IsNullOrWhiteSpace(query.Search))
            {
                where.Append(" AND (L.CardUid LIKE @search OR (U.FirstName || ' ' || U.LastName) LIKE @search)");
                cmd.Parameters.AddWithValue("@search", "%" + query.Search.Trim() + "%");
            }
            if (query.Granted is { } granted)
            {
                where.Append(" AND L.IsGranted = @granted");
                cmd.Parameters.AddWithValue("@granted", granted ? 1 : 0);
            }
            if (query.FromUtc is { } from)
            {
                where.Append(" AND L.AccessTime >= @from");
                cmd.Parameters.AddWithValue("@from", DbValues.FromUtc(from));
            }
            if (query.ToUtc is { } to)
            {
                where.Append(" AND L.AccessTime < @to");
                cmd.Parameters.AddWithValue("@to", DbValues.FromUtc(to));
            }
            if (!string.IsNullOrWhiteSpace(query.CardUid))
            {
                where.Append(" AND L.CardUid = @cardUid");
                cmd.Parameters.AddWithValue("@cardUid", query.CardUid);
            }

            cmd.CommandText = "SELECT COUNT(1)" + FromWithJoins + where;
            var total = Convert.ToInt32(cmd.ExecuteScalar());

            var sql = "SELECT " + ItemColumns + FromWithJoins + where + " ORDER BY L.AccessTime DESC, L.LogId DESC";
            if (!query.All)
            {
                sql += " LIMIT @limit OFFSET @offset";
                cmd.Parameters.AddWithValue("@limit", query.PageSize);
                cmd.Parameters.AddWithValue("@offset", (query.Page - 1) * query.PageSize);
            }
            cmd.CommandText = sql;

            var items = new List<AccessLogItem>();
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                items.Add(ReadItem(reader));
            }
            return (items, total);
        }

        // Toplam kayıt ve verilen gün aralığındaki onay/ret sayıları
        public LogStats GetStats(DateTimeOffset todayStartUtc, DateTimeOffset todayEndUtc)
        {
            using var connection = _db.Open();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = @"
                SELECT
                    (SELECT COUNT(1) FROM AccessLogs),
                    (SELECT COUNT(1) FROM AccessLogs WHERE IsGranted = 1 AND AccessTime >= @from AND AccessTime < @to),
                    (SELECT COUNT(1) FROM AccessLogs WHERE IsGranted = 0 AND AccessTime >= @from AND AccessTime < @to)";
            cmd.Parameters.AddWithValue("@from", DbValues.FromUtc(todayStartUtc));
            cmd.Parameters.AddWithValue("@to", DbValues.FromUtc(todayEndUtc));

            using var reader = cmd.ExecuteReader();
            reader.Read();
            return new LogStats(reader.GetInt32(0), reader.GetInt32(1), reader.GetInt32(2));
        }

        // Kullanıcının belirtilen andan sonraki son onaylı giriş veya çıkış yönü ("In" / "Out" / null)
        public string? GetLastDirection(long userId, DateTimeOffset sinceUtc)
        {
            using var connection = _db.Open();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = @"
                SELECT Direction FROM AccessLogs
                WHERE UserId = @userId AND IsGranted = 1 AND Direction IN ('In', 'Out') AND AccessTime >= @since
                ORDER BY AccessTime DESC, LogId DESC
                LIMIT 1";
            cmd.Parameters.AddWithValue("@userId", userId);
            cmd.Parameters.AddWithValue("@since", DbValues.FromUtc(sinceUtc));
            return cmd.ExecuteScalar() as string;
        }

        // Son onaylı yönlü geçişi giriş olan kişiler (yalnızca yönü tanımlı cihazlarla anlamlı)
        public List<PresentPerson> GetPresent(DateTimeOffset sinceUtc)
        {
            var result = new List<PresentPerson>();
            using var connection = _db.Open();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = @"
                SELECT U.FirstName, U.LastName, U.CardUid, L.AccessTime, D.Name
                FROM AccessLogs L
                JOIN Users U ON U.UserId = L.UserId
                LEFT JOIN Devices D ON D.DeviceId = L.DeviceId
                WHERE L.LogId IN (
                    SELECT (SELECT L2.LogId FROM AccessLogs L2
                            WHERE L2.UserId = X.UserId AND L2.IsGranted = 1 AND L2.Direction IN ('In', 'Out') AND L2.AccessTime >= @since
                            ORDER BY L2.AccessTime DESC, L2.LogId DESC LIMIT 1)
                    FROM (SELECT DISTINCT UserId FROM AccessLogs WHERE UserId IS NOT NULL AND AccessTime >= @since) X
                )
                AND L.Direction = 'In'
                ORDER BY L.AccessTime";
            cmd.Parameters.AddWithValue("@since", DbValues.FromUtc(sinceUtc));

            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                result.Add(new PresentPerson(
                    reader.GetString(0) + " " + reader.GetString(1),
                    reader.GetString(2),
                    DbValues.ReadUtc(reader, 3),
                    DbValues.ReadNullableString(reader, 4)));
            }
            return result;
        }

        // [fromUtc, toUtc) aralığındaki onaylanmış geçişler, eskiden yeniye
        public List<GrantedAccess> GetGrantedBetween(DateTimeOffset fromUtc, DateTimeOffset toUtc)
        {
            var result = new List<GrantedAccess>();
            using var connection = _db.Open();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = @"
                SELECT L.CardUid, L.AccessTime, U.UserId, U.FirstName, U.LastName, L.Direction, U.GroupId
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
                    DbValues.ReadNullableLong(reader, 2),
                    DbValues.ReadNullableString(reader, 3),
                    DbValues.ReadNullableString(reader, 4),
                    DbValues.ReadNullableString(reader, 5),
                    DbValues.ReadNullableLong(reader, 6)));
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

        private static AccessLogItem ReadItem(SqliteDataReader reader)
        {
            var uid = reader.GetString(0);
            var accessTime = DbValues.ReadUtc(reader, 1);
            var granted = reader.GetInt32(2) == 1;
            var storedReason = DbValues.ReadNullableString(reader, 3);
            var hasUser = !reader.IsDBNull(4);
            var fullName = hasUser ? reader.GetString(4) + " " + reader.GetString(5) : UnknownUserName;

            // Neden kaydı olmayan eski satırlar için önceki hesaplama korunur
            var reason = storedReason ?? (granted ? "Onay" : (hasUser ? "Mesai Dışı" : "Yetkisiz Kart"));

            return new AccessLogItem(uid, accessTime, granted, reason, fullName,
                DbValues.ReadNullableString(reader, 6),
                DbValues.ReadNullableString(reader, 7),
                reader.GetInt64(8),
                reader.GetInt64(9) == 1,
                DbValues.ReadNullableString(reader, 10));
        }
    }
}
