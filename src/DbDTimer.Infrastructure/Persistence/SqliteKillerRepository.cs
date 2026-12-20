using DbDTimer.Core.Models;
using DbDTimer.Core.Repositories;
using Microsoft.Data.Sqlite;

namespace DbDTimer.Infrastructure.Persistence;

public sealed class SqliteKillerRepository : IKillerRepository
{
    private readonly DuelDatabase _database;

    public SqliteKillerRepository(DuelDatabase database)
    {
        _database = database;
    }

    public int Add(Killer killer)
    {
        using var connection = _database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO Killers (Name, IconPath)
            VALUES ($name, $iconPath);
            SELECT last_insert_rowid();
            """;
        command.Parameters.AddWithValue("$name", killer.Name.Trim());
        command.Parameters.AddWithValue("$iconPath", killer.IconPath ?? (object)DBNull.Value);

        int id = Convert.ToInt32((long)command.ExecuteScalar()!);
        killer.Id = id;
        return id;
    }

    public Killer? GetById(int id)
    {
        using var connection = _database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT Id, Name, IconPath FROM Killers WHERE Id = $id;";
        command.Parameters.AddWithValue("$id", id);

        using var reader = command.ExecuteReader();
        return reader.Read() ? MapKiller(reader) : null;
    }

    public IReadOnlyList<Killer> GetAll()
    {
        var results = new List<Killer>();
        using var connection = _database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT Id, Name, IconPath FROM Killers ORDER BY Name COLLATE NOCASE ASC;";

        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            results.Add(MapKiller(reader));
        }

        return results;
    }

    public void Update(Killer killer)
    {
        using var connection = _database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE Killers SET Name = $name, IconPath = $iconPath WHERE Id = $id;";
        command.Parameters.AddWithValue("$name", killer.Name.Trim());
        command.Parameters.AddWithValue("$iconPath", killer.IconPath ?? (object)DBNull.Value);
        command.Parameters.AddWithValue("$id", killer.Id);
        command.ExecuteNonQuery();
    }

    public void Delete(int id)
    {
        using var connection = _database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM Killers WHERE Id = $id;";
        command.Parameters.AddWithValue("$id", id);
        command.ExecuteNonQuery();
    }

    private static Killer MapKiller(SqliteDataReader reader) => new()
    {
        Id = reader.GetInt32(0),
        Name = reader.GetString(1),
        IconPath = reader.IsDBNull(2) ? null : reader.GetString(2),
    };
}
