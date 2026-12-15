using CardReaderAPI.Infrastructure;
using CardReaderAPI.Models;

namespace CardReaderAPI.Features.Users
{
    public sealed record AccessUser(long UserId, string FirstName, string LastName, string CardUid)
    {
        public string FullName => $"{FirstName} {LastName}";
    }

    // Panele gönderilen kullanıcı satırı (JSON: firstName, lastName, cardUid — önceki yanıtla aynı)
    public sealed record UserListItem(string FirstName, string LastName, string CardUid);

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
            cmd.CommandText = "SELECT UserId, FirstName, LastName, CardUid FROM Users WHERE CardUid = @uid";
            cmd.Parameters.AddWithValue("@uid", cardUid);

            using var reader = cmd.ExecuteReader();
            if (!reader.Read()) return null;

            return new AccessUser(reader.GetInt64(0), reader.GetString(1), reader.GetString(2), reader.GetString(3));
        }

        public List<UserListItem> GetAll()
        {
            var users = new List<UserListItem>();
            using var connection = _db.Open();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = "SELECT FirstName, LastName, CardUid FROM Users";

            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                users.Add(new UserListItem(reader.GetString(0), reader.GetString(1), reader.GetString(2)));
            }
            return users;
        }

        // Aynı UID tekrar eklenirse SqliteException fırlatır (UNIQUE kısıtı)
        public void Add(UserRequest user)
        {
            using var connection = _db.Open();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = "INSERT INTO Users (FirstName, LastName, CardUid) VALUES (@firstName, @lastName, @uid)";
            cmd.Parameters.AddWithValue("@firstName", user.FirstName);
            cmd.Parameters.AddWithValue("@lastName", user.LastName);
            cmd.Parameters.AddWithValue("@uid", user.CardUid);
            cmd.ExecuteNonQuery();
        }

        public int Update(string oldUid, UserRequest user)
        {
            using var connection = _db.Open();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = "UPDATE Users SET FirstName = @fn, LastName = @ln, CardUid = @newUid WHERE CardUid = @oldUid";
            cmd.Parameters.AddWithValue("@fn", user.FirstName);
            cmd.Parameters.AddWithValue("@ln", user.LastName);
            cmd.Parameters.AddWithValue("@newUid", user.CardUid);
            cmd.Parameters.AddWithValue("@oldUid", oldUid);
            return cmd.ExecuteNonQuery();
        }

        public int DeleteByCardUid(string cardUid)
        {
            using var connection = _db.Open();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = "DELETE FROM Users WHERE CardUid = @uid";
            cmd.Parameters.AddWithValue("@uid", cardUid);
            return cmd.ExecuteNonQuery();
        }
    }
}
