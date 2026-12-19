namespace DbDTimer.Core.Models;

/// <summary>Эталонное изображение одного из состояний HUD.</summary>
public sealed class HudTemplate
{
    public HudTemplate(string name, SurvivorHudState state, HudFrame frame)
    {
        Name = name;
        State = state;
        Frame = frame;
    }

    public string Name { get; }

    public SurvivorHudState State { get; }

    public HudFrame Frame { get; }
}
