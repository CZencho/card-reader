using CardReaderAPI.Infrastructure;
using CardReaderAPI.Models;

namespace CardReaderAPI.Features.Users
{
    public sealed record AccessUser(long UserId, string FirstName, string LastName, string CardUid, bool IsActive, DateOnly? ValidUntil, long? GroupId)
    {
        public string FullName => $"{FirstName} {LastName}";
    }

    public sealed record ReportUser(long UserId, string Name, string CardUid, bool IsActive, long? GroupId, DateTime? CreatedUtc);

    // Panele gönderilen kullanıcı satırı (JSON: firstName, lastName, cardUid, isActive, validUntil, groupId, hasPhoto)
    public sealed record UserListItem(string FirstName, string LastName, string CardUid, bool IsActive, DateOnly? ValidUntil, long? GroupId, bool HasPhoto);

    // Users tablosuna erişimin tek noktası
    public sealed class UserRepository
    {
        private readonly SqliteConnectionFactory _db;

        public UserRepository(SqliteConnectionFactory db)
        {
            _db = db;
        }

        public AccessUser? FindByCardUid(string cardUid)
        {
            using var connection = _db.Open();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = "SELECT UserId, FirstName, LastName, CardUid, IsActive, ValidUntil, GroupId FROM Users WHERE CardUid = @uid";
            cmd.Parameters.AddWithValue("@uid", cardUid);

            using var reader = cmd.ExecuteReader();
            if (!reader.Read()) return null;

            return new AccessUser(
                reader.GetInt64(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetString(3),
                reader.GetInt64(4) == 1,
                DbValues.ReadDate(reader, 5),
                DbValues.ReadNullableLong(reader, 6));
        }

        // Puantaj (devamsızlık) için kullanıcılar
        public List<ReportUser> GetForReport()
        {
            var users = new List<ReportUser>();
            using var connection = _db.Open();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = "SELECT UserId, FirstName || ' ' || LastName, CardUid, IsActive, GroupId, CreatedUtc FROM Users";
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                users.Add(new ReportUser(
                    reader.GetInt64(0),
                    reader.GetString(1),
                    reader.GetString(2),
                    reader.GetInt64(3) == 1,
                    DbValues.ReadNullableLong(reader, 4),
                    DbValues.ReadNullableUtc(reader, 5)));
            }
            return users;
        }

        // Çevrimdışı beyaz liste için tüm aktif kullanıcılar
        public List<AccessUser> GetActive()
        {
            var users = new List<AccessUser>();
            using var connection = _db.Open();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = "SELECT UserId, FirstName, LastName, CardUid, IsActive, ValidUntil, GroupId FROM Users WHERE IsActive = 1";
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                users.Add(new AccessUser(
                    reader.GetInt64(0),
                    reader.GetString(1),
                    reader.GetString(2),
                    reader.GetString(3),
                    true,
                    DbValues.ReadDate(reader, 5),
                    DbValues.ReadNullableLong(reader, 6)));
            }
            return users;
        }

        public List<UserListItem> GetAll()
        {
            var users = new List<UserListItem>();
            using var connection = _db.Open();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = @"
                SELECT U.FirstName, U.LastName, U.CardUid, U.IsActive, U.ValidUntil, U.GroupId,
                       EXISTS (SELECT 1 FROM UserPhotos P WHERE P.UserId = U.UserId)
                FROM Users U";

            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                users.Add(new UserListItem(
                    reader.GetString(0),
                    reader.GetString(1),
                    reader.GetString(2),
                    reader.GetInt64(3) == 1,
                    DbValues.ReadDate(reader, 4),
                    DbValues.ReadNullableLong(reader, 5),
                    reader.GetInt64(6) == 1));
            }
            return users;
        }

        // Aynı UID tekrar eklenirse SqliteException fırlatır (UNIQUE kısıtı)
        public void Add(UserRequest user, DateTimeOffset? nowUtc = null)
        {
            using var connection = _db.Open();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = @"
                INSERT INTO Users (FirstName, LastName, CardUid, IsActive, ValidUntil, GroupId, CreatedUtc)
                VALUES (@firstName, @lastName, @uid, @active, @validUntil, @groupId, @created)";
            cmd.Parameters.AddWithValue("@created", DbValues.FromUtc(nowUtc ?? DateTimeOffset.UtcNow));
            cmd.Parameters.AddWithValue("@firstName", user.FirstName);
            cmd.Parameters.AddWithValue("@lastName", user.LastName);
            cmd.Parameters.AddWithValue("@uid", user.CardUid);
            cmd.Parameters.AddWithValue("@active", user.IsActive == false ? 0 : 1);
            cmd.Parameters.AddWithValue("@validUntil", DbValues.FromDate(user.ValidUntil));
            cmd.Parameters.AddWithValue("@groupId", DbValues.OrNull(user.GroupId));
            cmd.ExecuteNonQuery();
        }

        public int Update(string oldUid, UserRequest user)
        {
            using var connection = _db.Open();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = @"
                UPDATE Users
                SET FirstName = @fn,
                    LastName = @ln,
                    CardUid = @newUid,
                    IsActive = COALESCE(@active, IsActive),
                    ValidUntil = @validUntil,
                    GroupId = @groupId
                WHERE CardUid = @oldUid";
            cmd.Parameters.AddWithValue("@fn", user.FirstName);
            cmd.Parameters.AddWithValue("@ln", user.LastName);
            cmd.Parameters.AddWithValue("@newUid", user.CardUid);
            cmd.Parameters.AddWithValue("@active", user.IsActive is null ? (object)DBNull.Value : (user.IsActive.Value ? 1 : 0));
            cmd.Parameters.AddWithValue("@validUntil", DbValues.FromDate(user.ValidUntil));
            cmd.Parameters.AddWithValue("@groupId", DbValues.OrNull(user.GroupId));
            cmd.Parameters.AddWithValue("@oldUid", oldUid);
            return cmd.ExecuteNonQuery();
        }

        public int DeleteByCardUid(string cardUid)
        {
            using var connection = _db.Open();

            // Kullanıcının fotoğrafı ve izinleri de silinir
            using var photo = connection.CreateCommand();
            photo.CommandText = @"
                DELETE FROM UserPhotos WHERE UserId IN (SELECT UserId FROM Users WHERE CardUid = @uid);
                DELETE FROM Leaves WHERE UserId IN (SELECT UserId FROM Users WHERE CardUid = @uid);";
            photo.Parameters.AddWithValue("@uid", cardUid);
            photo.ExecuteNonQuery();

            using var cmd = connection.CreateCommand();
            cmd.CommandText = "DELETE FROM Users WHERE CardUid = @uid";
            cmd.Parameters.AddWithValue("@uid", cardUid);
            return cmd.ExecuteNonQuery();
        }
    }
}
