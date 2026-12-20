using DbDTimer.Core.Models;
using DbDTimer.Core.Repositories;
using Microsoft.Data.Sqlite;

namespace DbDTimer.Infrastructure.Persistence;

public sealed class SqliteDuelMatchRepository : IDuelMatchRepository
{
    private readonly DuelDatabase _database;

    public SqliteDuelMatchRepository(DuelDatabase database)
    {
        _database = database;
    }

    public int Add(DuelMatch match)
    {
        using var connection = _database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO DuelMatches (SurvivorPlayerId, KillerPlayerId, KillerId, StartedAt, EndedAt, Status, Notes)
            VALUES ($survivorId, $killerPlayerId, $killerId, $startedAt, $endedAt, $status, $notes);
            SELECT last_insert_rowid();
            """;
        BindParameters(command, match);

        int id = Convert.ToInt32((long)command.ExecuteScalar()!);
        match.Id = id;
        return id;
    }

    public DuelMatch? GetById(int id)
    {
        using var connection = _database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT Id, SurvivorPlayerId, KillerPlayerId, KillerId, StartedAt, EndedAt, Status, Notes
            FROM DuelMatches
            WHERE Id = $id;
            """;
        command.Parameters.AddWithValue("$id", id);

        using var reader = command.ExecuteReader();
        return reader.Read() ? MapMatch(reader) : null;
    }

    public IReadOnlyList<DuelMatch> GetAll()
    {
        var results = new List<DuelMatch>();
        using var connection = _database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT Id, SurvivorPlayerId, KillerPlayerId, KillerId, StartedAt, EndedAt, Status, Notes
            FROM DuelMatches
            ORDER BY StartedAt DESC, Id DESC;
            """;

        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            results.Add(MapMatch(reader));
        }

        return results;
    }

    public void Update(DuelMatch match)
    {
        using var connection = _database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE DuelMatches
            SET SurvivorPlayerId = $survivorId,
                KillerPlayerId = $killerPlayerId,
                KillerId = $killerId,
                StartedAt = $startedAt,
                EndedAt = $endedAt,
                Status = $status,
                Notes = $notes
            WHERE Id = $id;
            """;
        BindParameters(command, match);
        command.Parameters.AddWithValue("$id", match.Id);
        command.ExecuteNonQuery();
    }

    public void Delete(int id)
    {
        using var connection = _database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM DuelMatches WHERE Id = $id;";
        command.Parameters.AddWithValue("$id", id);
        command.ExecuteNonQuery();
    }

    private static void BindParameters(SqliteCommand command, DuelMatch match)
    {
        command.Parameters.AddWithValue("$survivorId", match.SurvivorPlayerId);
        command.Parameters.AddWithValue("$killerPlayerId", match.KillerPlayerId);
        command.Parameters.AddWithValue("$killerId", match.KillerId);
        command.Parameters.AddWithValue("$startedAt", DuelDatabase.FormatUtc(match.StartedAt == default ? DateTime.UtcNow : match.StartedAt));
        command.Parameters.AddWithValue("$endedAt", match.EndedAt is DateTime end ? DuelDatabase.FormatUtc(end) : (object)DBNull.Value);
        command.Parameters.AddWithValue("$status", match.Status.ToString());
        command.Parameters.AddWithValue("$notes", match.Notes ?? (object)DBNull.Value);
    }

    private static DuelMatch MapMatch(SqliteDataReader reader) => new()
    {
        Id = reader.GetInt32(0),
        SurvivorPlayerId = reader.GetInt32(1),
        KillerPlayerId = reader.GetInt32(2),
        KillerId = reader.GetInt32(3),
        StartedAt = DuelDatabase.ParseUtc(reader.GetString(4)),
        EndedAt = reader.IsDBNull(5) ? null : DuelDatabase.ParseUtc(reader.GetString(5)),
        Status = Enum.TryParse<MatchStatus>(reader.GetString(6), out var status) ? status : MatchStatus.Incomplete,
        Notes = reader.IsDBNull(7) ? null : reader.GetString(7),
    };
}
