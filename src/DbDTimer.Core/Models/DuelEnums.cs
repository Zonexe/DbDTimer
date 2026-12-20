namespace DbDTimer.Core.Models;

/// <summary>Статус матча 1v1.</summary>
public enum MatchStatus
{
    Active,
    Completed,
    Incomplete,
}

/// <summary>Статус отдельной попытки (забега) внутри матча.</summary>
public enum AttemptStatus
{
    Completed,
    Incomplete,
    Cancelled,
}

/// <summary>Роль игрока в конкретном матче (не привязана к игроку навсегда).</summary>
public enum PlayerRole
{
    Survivor,
    Killer,
}
