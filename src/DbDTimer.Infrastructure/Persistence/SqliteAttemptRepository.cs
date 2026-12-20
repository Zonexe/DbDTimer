using DbDTimer.Core.Models;
using DbDTimer.Core.Repositories;
using Microsoft.Data.Sqlite;

namespace DbDTimer.Infrastructure.Persistence;

public sealed class SqliteAttemptRepository : IAttemptRepository
{
    private readonly DuelDatabase _database;

    public SqliteAttemptRepository(DuelDatabase database)
    {
        _database = database;
    }

    public int Add(Attempt attempt)
    {
        using var connection = _database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO Attempts (MatchId, AttemptNumber, StartedAt, EndedAt, DurationMs, Status, Source, Notes)
            VALUES ($matchId, $attemptNumber, $startedAt, $endedAt, $durationMs, $status, $source, $notes);
            SELECT last_insert_rowid();
            """;
        BindParameters(command, attempt);

        int id = Convert.ToInt32((long)command.ExecuteScalar()!);
        attempt.Id = id;
        return id;
    }

    public IReadOnlyList<Attempt> GetByMatchId(int matchId)
    {
        var results = new List<Attempt>();
        using var connection = _database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT Id, MatchId, AttemptNumber, StartedAt, EndedAt, DurationMs, Status, Source, Notes
            FROM Attempts
            WHERE MatchId = $matchId
            ORDER BY AttemptNumber ASC, Id ASC;
            """;
        command.Parameters.AddWithValue("$matchId", matchId);

        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            results.Add(MapAttempt(reader));
        }

        return results;
    }

    public IReadOnlyList<Attempt> GetAll()
    {
        var results = new List<Attempt>();
        using var connection = _database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT Id, MatchId, AttemptNumber, StartedAt, EndedAt, DurationMs, Status, Source, Notes
            FROM Attempts
            ORDER BY MatchId DESC, AttemptNumber ASC;
            """;

        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            results.Add(MapAttempt(reader));
        }

        return results;
    }

    public int GetNextAttemptNumber(int matchId)
    {
        using var connection = _database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COALESCE(MAX(AttemptNumber), 0) + 1 FROM Attempts WHERE MatchId = $matchId;";
        command.Parameters.AddWithValue("$matchId", matchId);

        return Convert.ToInt32((long)command.ExecuteScalar()!);
    }

    public void Update(Attempt attempt)
    {
        using var connection = _database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE Attempts
            SET MatchId = $matchId,
                AttemptNumber = $attemptNumber,
                StartedAt = $startedAt,
                EndedAt = $endedAt,
                DurationMs = $durationMs,
                Status = $status,
                Source = $source,
                Notes = $notes
            WHERE Id = $id;
            """;
        BindParameters(command, attempt);
        command.Parameters.AddWithValue("$id", attempt.Id);
        command.ExecuteNonQuery();
    }

    public void Delete(int id)
    {
        using var connection = _database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM Attempts WHERE Id = $id;";
        command.Parameters.AddWithValue("$id", id);
        command.ExecuteNonQuery();
    }

    private static void BindParameters(SqliteCommand command, Attempt attempt)
    {
        command.Parameters.AddWithValue("$matchId", attempt.MatchId);
        command.Parameters.AddWithValue("$attemptNumber", attempt.AttemptNumber);
        command.Parameters.AddWithValue("$startedAt", DuelDatabase.FormatUtc(attempt.StartedAt == default ? DateTime.UtcNow : attempt.StartedAt));
        command.Parameters.AddWithValue("$endedAt", attempt.EndedAt is DateTime end ? DuelDatabase.FormatUtc(end) : (object)DBNull.Value);
        command.Parameters.AddWithValue("$durationMs", attempt.DurationMs is long ms ? ms : (object)DBNull.Value);
        command.Parameters.AddWithValue("$status", attempt.Status.ToString());
        command.Parameters.AddWithValue("$source", attempt.Source);
        command.Parameters.AddWithValue("$notes", attempt.Notes ?? (object)DBNull.Value);
    }

    private static Attempt MapAttempt(SqliteDataReader reader) => new()
    {
        Id = reader.GetInt32(0),
        MatchId = reader.GetInt32(1),
        AttemptNumber = reader.GetInt32(2),
        StartedAt = DuelDatabase.ParseUtc(reader.GetString(3)),
        EndedAt = reader.IsDBNull(4) ? null : DuelDatabase.ParseUtc(reader.GetString(4)),
        DurationMs = reader.IsDBNull(5) ? null : reader.GetInt64(5),
        Status = Enum.TryParse<AttemptStatus>(reader.GetString(6), out var status) ? status : AttemptStatus.Incomplete,
        Source = reader.GetString(7),
        Notes = reader.IsDBNull(8) ? null : reader.GetString(8),
    };
}
