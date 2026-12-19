using System;
using System.Collections.Generic;
using DbDTimer.Core.Models;
using DbDTimer.Core.Repositories;
using Microsoft.Data.Sqlite;

namespace DbDTimer.Infrastructure.Persistence;

/// <summary>SQLite-backed match history (Microsoft.Data.Sqlite; no EF Core, per KISS).</summary>
public sealed class SqliteMatchRepository : IMatchRepository
{
    private readonly string _connectionString;

    public SqliteMatchRepository(string? databasePath = null)
    {
        databasePath ??= DefaultDatabasePath;
        var directory = System.IO.Path.GetDirectoryName(databasePath)!;
        System.IO.Directory.CreateDirectory(directory);
        _connectionString = new SqliteConnectionStringBuilder { DataSource = databasePath }.ToString();
        EnsureCreated();
    }

    public static string DefaultDatabasePath => System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "DbDTimer", "dbdTimer.db");

    private void EnsureCreated()
    {
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS Matches (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                StartedAt TEXT NOT NULL,
                FirstDownAt TEXT NULL,
                TimeToFirstDownMs INTEGER NULL,
                MapName TEXT NULL,
                KillerName TEXT NULL,
                Notes TEXT NULL
            );
            """;
        command.ExecuteNonQuery();
    }

    public void Add(MatchRecord record)
    {
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO Matches (StartedAt, FirstDownAt, TimeToFirstDownMs, MapName, KillerName, Notes)
            VALUES ($startedAt, $firstDownAt, $timeToFirstDownMs, $mapName, $killerName, $notes);
            """;
        command.Parameters.AddWithValue("$startedAt", record.StartedAt.ToString("O"));
        command.Parameters.AddWithValue("$firstDownAt",
            record.FirstDownAt?.ToString("O") is string s ? s : (object)DBNull.Value);
        command.Parameters.AddWithValue("$timeToFirstDownMs",
            record.TimeToFirstDownMs is long ms ? ms : (object)DBNull.Value);
        command.Parameters.AddWithValue("$mapName",
            record.MapName ?? (object)DBNull.Value);
        command.Parameters.AddWithValue("$killerName",
            record.KillerName ?? (object)DBNull.Value);
        command.Parameters.AddWithValue("$notes",
            record.Notes ?? (object)DBNull.Value);
        command.ExecuteNonQuery();
    }

    public IReadOnlyList<MatchRecord> GetAll()
    {
        var results = new List<MatchRecord>();
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT Id, StartedAt, FirstDownAt, TimeToFirstDownMs, MapName, KillerName, Notes
            FROM Matches ORDER BY Id DESC;
            """;

        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            results.Add(new MatchRecord
            {
                Id = reader.GetInt32(0),
                StartedAt = DateTime.Parse(reader.GetString(1)),
                FirstDownAt = reader.IsDBNull(2) ? null : DateTime.Parse(reader.GetString(2)),
                TimeToFirstDownMs = reader.IsDBNull(3) ? null : reader.GetInt64(3),
                MapName = reader.IsDBNull(4) ? null : reader.GetString(4),
                KillerName = reader.IsDBNull(5) ? null : reader.GetString(5),
                Notes = reader.IsDBNull(6) ? null : reader.GetString(6),
            });
        }

        return results;
    }

    private SqliteConnection OpenConnection()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        return connection;
    }
}
