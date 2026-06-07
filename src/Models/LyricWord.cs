using Avalonia.Media;

namespace Isolate.Models;

public sealed class LyricWord
{
    public string Text { get; init; } = string.Empty;
    public bool IsHighlighted { get; init; }

    public double FontSize => IsHighlighted ? 24 : 17;
    public string FontWeight => IsHighlighted ? "Black" : "SemiBold";
    public double Opacity => IsHighlighted ? 1.0 : 0.55;
    public IEffect? Glow => IsHighlighted
        ? new DropShadowEffect { Color = Color.Parse("#1DB954"), BlurRadius = 20, OffsetX = 0, OffsetY = 0 }
        : null;
}
