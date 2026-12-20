namespace DbDTimer.Core.Models;

/// <summary>Сохранённый игрок. Может выступать и как выживший, и как убийца в разных матчах.</summary>
public sealed class Player
{
    public int Id { get; set; }

    public required string Nickname { get; set; }

    public DateTime CreatedAt { get; set; }
}
