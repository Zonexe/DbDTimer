namespace DbDTimer.Core.Models;

/// <summary>Игровой персонаж-убийца из локального справочника.</summary>
public sealed class Killer
{
    public int Id { get; set; }

    public required string Name { get; set; }

    /// <summary>Путь к локальной иконке/портрету. Null — используется текстовая карточка-заглушка.</summary>
    public string? IconPath { get; set; }
}
