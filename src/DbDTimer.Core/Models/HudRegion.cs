namespace DbDTimer.Core.Models;

/// <summary>Калиброванная область HUD и эталонный размер экрана для контроля смены разрешения.</summary>
public sealed record HudRegion(
    int X,
    int Y,
    int Width,
    int Height,
    int ReferenceWidth = 0,
    int ReferenceHeight = 0)
{
    public bool IsValid => Width > 0 && Height > 0;

    public bool MatchesResolution(int width, int height) =>
        ReferenceWidth <= 0 ||
        ReferenceHeight <= 0 ||
        (ReferenceWidth == width && ReferenceHeight == height);
}
