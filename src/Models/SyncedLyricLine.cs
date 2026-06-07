using System;
using System.Collections.Generic;

namespace Isolate.Models;

public sealed class SyncedLyricLine
{
    public TimeSpan Timestamp { get; set; }
    public string Text { get; set; } = string.Empty;
    public List<SyncedWord>? WordTimings { get; set; }
}

public sealed class SyncedWord
{
    public TimeSpan Timestamp { get; set; }
    public string Text { get; set; } = string.Empty;
}
