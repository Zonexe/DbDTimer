using System.Globalization;
using System.IO;
using DbDTimer.Infrastructure.Logging;
using Microsoft.Data.Sqlite;

namespace DbDTimer.Infrastructure.Persistence;

/// <summary>
/// Управляет SQLite-базой для модели матчей 1v1:
/// таблицы Players, Killers, DuelMatches, Attempts с включёнными внешними ключами.
/// Старая таблица Matches не затрагивается; перед первым обновлением создаётся резервная копия БД.
/// </summary>
public sealed class DuelDatabase
{
    private static readonly (string Name, string IconSlug)[] DefaultKillers =
    {
        ("Охотник", "trapper"),
        ("Призрак", "wraith"),
        ("Деревенщина", "hillbilly"),
        ("Медсестра", "nurse"),
        ("Тень", "shape"),
        ("Ведьма", "hag"),
        ("Доктор", "doctor"),
        ("Охотница", "huntress"),
        ("Каннибал", "cannibal"),
        ("Кошмар", "nightmare"),
        ("Свинья", "pig"),
        ("Клоун", "clown"),
        ("Дух", "spirit"),
        ("Легион", "legion"),
        ("Чума", "plague"),
        ("Гоуст Фейс", "ghostface"),
        ("Демогоргон", "demogorgon"),
        ("Они", "oni"),
        ("Стрелок", "deathslinger"),
        ("Палач", "executioner"),
        ("Мор", "blight"),
        ("Близнецы", "twins"),
        ("Трюкач", "trickster"),
        ("Немезис", "nemesis"),
        ("Сенобит", "cenobite"),
        ("Художница", "artist"),
        ("Онрё", "onryo"),
        ("Грязь", "dredge"),
        ("Кукловод", "mastermind"),
        ("Рыцарь", "knight"),
        ("Торговка черепами", "skullmerchant"),
        ("Сингулярность", "singularity"),
        ("Ксеноморф", "xenomorph"),
        ("Хороший парень", "goodguy"),
        ("Неведомое", "unknown"),
        ("Лич", "lich"),
        ("Тёмный Властелин", "darklord"),
        ("Егерь", "houndmaster"),
        ("Гуль", "ghoul"),
        ("Аниматроник", "animatronic"),
    };

    private static readonly string[] IconExtensions = { ".png", ".jpg", ".jpeg", ".webp" };

    private readonly string _databasePath;
    private readonly string _connectionString;
    private readonly AppLogger? _logger;

    public DuelDatabase(AppLogger? logger = null, string? databasePath = null)
    {
        _logger = logger;
        _databasePath = databasePath ?? SqliteMatchRepository.DefaultDatabasePath;

        var directory = Path.GetDirectoryName(_databasePath)!;
        Directory.CreateDirectory(directory);
        Directory.CreateDirectory(KillersIconsDirectory);

        _connectionString = new SqliteConnectionStringBuilder { DataSource = _databasePath }.ToString();

        BackupLegacyDatabaseIfNeeded();
        EnsureSchema();
        SeedDefaultKillersIfEmpty();
    }

    public static string KillersIconsDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "DbDTimer",
        "killers");

    /// <summary>Открывает соединение с обязательно включёнными внешними ключами (PRAGMA foreign_keys = ON).</summary>
    public SqliteConnection OpenConnection()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();

        using var pragma = connection.CreateCommand();
        pragma.CommandText = "PRAGMA foreign_keys = ON;";
        pragma.ExecuteNonQuery();

        return connection;
    }

    public static string FormatUtc(DateTime value) =>
        value.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);

    public static DateTime ParseUtc(string value) =>
        DateTime.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind).ToUniversalTime();

    /// <summary>Ищет локальный портрет убийцы в папке %APPDATA%\DbDTimer\killers\.</summary>
    public static string? FindLocalIcon(string slug)
    {
        foreach (var ext in IconExtensions)
        {
            var candidate = Path.Combine(KillersIconsDirectory, slug + ext);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    private void BackupLegacyDatabaseIfNeeded()
    {
        if (!File.Exists(_databasePath))
        {
            return;
        }

        bool needsBackup;
        var checkConnectionString = new SqliteConnectionStringBuilder
        {
            DataSource = _databasePath,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false,
        }.ToString();

        using (var connection = new SqliteConnection(checkConnectionString))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT name FROM sqlite_master WHERE type = 'table' AND name IN ('Matches', 'DuelMatches');";

            bool hasLegacyMatches = false;
            bool hasDuelMatches = false;

            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                var tableName = reader.GetString(0);
                if (string.Equals(tableName, "Matches", StringComparison.OrdinalIgnoreCase))
                {
                    hasLegacyMatches = true;
                }
                else if (string.Equals(tableName, "DuelMatches", StringComparison.OrdinalIgnoreCase))
                {
                    hasDuelMatches = true;
                }
            }

            needsBackup = hasLegacyMatches && !hasDuelMatches;
        }

        if (!needsBackup)
        {
            return;
        }

        var directory = Path.GetDirectoryName(_databasePath)!;
        var backupName = $"dbdTimer.legacy-backup-{DateTime.Now:yyyyMMdd_HHmmss}.db";
        var backupPath = Path.Combine(directory, backupName);
        File.Copy(_databasePath, backupPath, overwrite: false);
        _logger?.Info($"Создана резервная копия старой БД: {backupName}");
    }

    private void EnsureSchema()
    {
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS Players (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                Nickname TEXT NOT NULL UNIQUE COLLATE NOCASE,
                CreatedAt TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS Killers (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                Name TEXT NOT NULL UNIQUE COLLATE NOCASE,
                IconPath TEXT NULL
            );

            CREATE TABLE IF NOT EXISTS DuelMatches (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                SurvivorPlayerId INTEGER NOT NULL,
                KillerPlayerId INTEGER NOT NULL,
                KillerId INTEGER NOT NULL,
                StartedAt TEXT NOT NULL,
                EndedAt TEXT NULL,
                Status TEXT NOT NULL,
                Notes TEXT NULL,
                FOREIGN KEY (SurvivorPlayerId) REFERENCES Players(Id) ON DELETE RESTRICT,
                FOREIGN KEY (KillerPlayerId) REFERENCES Players(Id) ON DELETE RESTRICT,
                FOREIGN KEY (KillerId) REFERENCES Killers(Id) ON DELETE RESTRICT
            );

            CREATE TABLE IF NOT EXISTS Attempts (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                MatchId INTEGER NOT NULL,
                AttemptNumber INTEGER NOT NULL,
                StartedAt TEXT NOT NULL,
                EndedAt TEXT NULL,
                DurationMs INTEGER NULL,
                Status TEXT NOT NULL,
                Source TEXT NOT NULL,
                Notes TEXT NULL,
                UNIQUE (MatchId, AttemptNumber),
                FOREIGN KEY (MatchId) REFERENCES DuelMatches(Id) ON DELETE CASCADE
            );

            CREATE INDEX IF NOT EXISTS IX_DuelMatches_Survivor ON DuelMatches(SurvivorPlayerId);
            CREATE INDEX IF NOT EXISTS IX_DuelMatches_KillerPlayer ON DuelMatches(KillerPlayerId);
            CREATE INDEX IF NOT EXISTS IX_DuelMatches_Killer ON DuelMatches(KillerId);
            CREATE INDEX IF NOT EXISTS IX_Attempts_MatchId ON Attempts(MatchId);
            """;
        command.ExecuteNonQuery();
    }

    private void SeedDefaultKillersIfEmpty()
    {
        using var connection = OpenConnection();
        using var countCommand = connection.CreateCommand();
        countCommand.CommandText = "SELECT COUNT(*) FROM Killers;";
        long existingCount = (long)countCommand.ExecuteScalar()!;
        if (existingCount > 0)
        {
            return;
        }

        using var transaction = connection.BeginTransaction();
        using var insert = connection.CreateCommand();
        insert.Transaction = transaction;
        insert.CommandText = "INSERT OR IGNORE INTO Killers (Name, IconPath) VALUES ($name, $iconPath);";

        var nameParam = insert.Parameters.Add("$name", SqliteType.Text);
        var iconParam = insert.Parameters.Add("$iconPath", SqliteType.Text);

        foreach (var (name, slug) in DefaultKillers)
        {
            nameParam.Value = name;
            iconParam.Value = FindLocalIcon(slug) ?? (object)DBNull.Value;
            insert.ExecuteNonQuery();
        }

        transaction.Commit();
        _logger?.Info($"Справочник убийц заполнен по умолчанию ({DefaultKillers.Length} записей, папка иконок: {KillersIconsDirectory})");
    }
}
