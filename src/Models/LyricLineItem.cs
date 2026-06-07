using System.Collections.Generic;

namespace Isolate.Models;

public sealed class LyricLineItem
{
    public string Text { get; init; } = string.Empty;
    public bool IsActive { get; init; }
    public bool IsPast { get; init; }
    public double Progress { get; init; }
    public List<LyricWord> Words { get; init; } = new();
}
