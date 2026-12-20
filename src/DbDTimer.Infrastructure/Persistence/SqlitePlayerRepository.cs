using DbDTimer.Core.Models;
using DbDTimer.Core.Repositories;
using Microsoft.Data.Sqlite;

namespace DbDTimer.Infrastructure.Persistence;

public sealed class SqlitePlayerRepository : IPlayerRepository
{
    private readonly DuelDatabase _database;

    public SqlitePlayerRepository(DuelDatabase database)
    {
        _database = database;
    }

    public int Add(Player player)
    {
        using var connection = _database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO Players (Nickname, CreatedAt)
            VALUES ($nickname, $createdAt);
            SELECT last_insert_rowid();
            """;
        command.Parameters.AddWithValue("$nickname", player.Nickname.Trim());
        command.Parameters.AddWithValue("$createdAt", DuelDatabase.FormatUtc(player.CreatedAt == default ? DateTime.UtcNow : player.CreatedAt));

        int id = Convert.ToInt32((long)command.ExecuteScalar()!);
        player.Id = id;
        return id;
    }

    public Player? GetById(int id)
    {
        using var connection = _database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT Id, Nickname, CreatedAt FROM Players WHERE Id = $id;";
        command.Parameters.AddWithValue("$id", id);

        using var reader = command.ExecuteReader();
        return reader.Read() ? MapPlayer(reader) : null;
    }

    public Player? GetByNickname(string nickname)
    {
        using var connection = _database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT Id, Nickname, CreatedAt FROM Players WHERE Nickname = $nickname COLLATE NOCASE;";
        command.Parameters.AddWithValue("$nickname", nickname.Trim());

        using var reader = command.ExecuteReader();
        return reader.Read() ? MapPlayer(reader) : null;
    }

    public IReadOnlyList<Player> GetAll()
    {
        var results = new List<Player>();
        using var connection = _database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT Id, Nickname, CreatedAt FROM Players ORDER BY Nickname COLLATE NOCASE ASC;";

        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            results.Add(MapPlayer(reader));
        }

        return results;
    }

    public void Update(Player player)
    {
        using var connection = _database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE Players SET Nickname = $nickname WHERE Id = $id;";
        command.Parameters.AddWithValue("$nickname", player.Nickname.Trim());
        command.Parameters.AddWithValue("$id", player.Id);
        command.ExecuteNonQuery();
    }

    public void Delete(int id)
    {
        using var connection = _database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM Players WHERE Id = $id;";
        command.Parameters.AddWithValue("$id", id);
        command.ExecuteNonQuery();
    }

    private static Player MapPlayer(SqliteDataReader reader) => new()
    {
        Id = reader.GetInt32(0),
        Nickname = reader.GetString(1),
        CreatedAt = DuelDatabase.ParseUtc(reader.GetString(2)),
    };
}
