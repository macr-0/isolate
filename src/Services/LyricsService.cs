using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Isolate.Models;

namespace Isolate.Services;

public static class LyricsService
{
    /// <summary>
    /// Looks for a companion .lrc or .txt file next to the audio file (same stem).
    /// Returns the raw text and parsed synced lines (non-null for .lrc files).
    /// </summary>
    public static (string? text, List<SyncedLyricLine>? synced) FindCompanion(string audioPath)
    {
        if (string.IsNullOrWhiteSpace(audioPath)) return (null, null);

        string dir  = Path.GetDirectoryName(audioPath) ?? string.Empty;
        string stem = Path.GetFileNameWithoutExtension(audioPath);

        // Prefer .lrc over .txt if both exist.
        string lrcPath = Path.Combine(dir, stem + ".lrc");
        string txtPath = Path.Combine(dir, stem + ".txt");

        if (File.Exists(lrcPath))
        {
            try
            {
                var lrcText = File.ReadAllText(lrcPath);
                return (lrcText, ParseLrc(lrcText));
            }
            catch { return (null, null); }
        }

        if (File.Exists(txtPath))
        {
            try
            {
                var plain = File.ReadAllText(txtPath);
                return (plain, null);
            }
            catch { return (null, null); }
        }

        return (null, null);
    }

    // Regex for line-level timestamp: [mm:ss.xx]
    private static readonly Regex LineTimestampRx = new(@"\[(\d+):(\d+(?:\.\d+)?)\]", RegexOptions.Compiled);
    // Regex for word-level timestamp: <mm:ss.xx>
    private static readonly Regex WordTimestampRx = new(@"<(\d+):(\d+(?:\.\d+)?)>", RegexOptions.Compiled);

    /// <summary>
    /// Parses a standard .lrc or Enhanced LRC (word-level timestamps) file.
    /// Format: [mm:ss.xx]text or [mm:ss.xx]&lt;mm:ss.xx&gt;word1 &lt;mm:ss.xx&gt;word2 ...
    /// </summary>
    public static List<SyncedLyricLine> ParseLrc(string lrcText)
    {
        var lines = new List<SyncedLyricLine>();

        if (string.IsNullOrWhiteSpace(lrcText)) return lines;

        foreach (var rawLine in lrcText.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var line = rawLine.Trim();
            if (line.Length < 2 || line[0] != '[') continue;

            // Parse line-level timestamp
            var lineMatch = LineTimestampRx.Match(line);
            if (!lineMatch.Success) continue;

            if (!TryParseTimeParts(lineMatch.Groups[1].Value, lineMatch.Groups[2].Value, out var lineTime))
                continue;

            // Extract text after the last line timestamp bracket
            int textStart = line.LastIndexOf(']') + 1;
            if (textStart >= line.Length) continue;
            var lineText = line[textStart..].Trim();

            // Try to extract word-level timestamps from lineText
            var wordTimings = ParseWordTimestamps(lineText);

            // Strip word timestamps from display text
            var displayText = wordTimings is { Count: > 0 }
                ? string.Join("", wordTimings.Select(w => w.Text))
                : lineText;

            if (!string.IsNullOrWhiteSpace(displayText))
            {
                lines.Add(new SyncedLyricLine
                {
                    Timestamp = lineTime,
                    Text = displayText.Trim(),
                    WordTimings = wordTimings,
                });
            }
        }

        lines.Sort((a, b) => a.Timestamp.CompareTo(b.Timestamp));
        return lines;
    }

    private static List<SyncedWord>? ParseWordTimestamps(string text)
    {
        // Enhanced LRC: <mm:ss.xx>word1 <mm:ss.xx>word2 ...
        if (string.IsNullOrWhiteSpace(text) || text[0] != '<') return null;

        var words = new List<SyncedWord>();

        int pos = 0;
        while (pos < text.Length && text[pos] == '<')
        {
            var wordMatch = WordTimestampRx.Match(text, pos);
            if (!wordMatch.Success || wordMatch.Index != pos) break;

            if (!TryParseTimeParts(wordMatch.Groups[1].Value, wordMatch.Groups[2].Value, out var wordTime))
                break;

            int afterTs = wordMatch.Index + wordMatch.Length;

            // Find the end of this word — next timestamp or end of string
            int nextTs = text.IndexOf('<', afterTs);
            int wordEnd = nextTs >= 0 ? nextTs : text.Length;

            var wordText = text[afterTs..wordEnd];
            if (!string.IsNullOrWhiteSpace(wordText))
            {
                words.Add(new SyncedWord
                {
                    Timestamp = wordTime,
                    Text = wordText,
                });
            }

            pos = wordEnd;
        }

        return words.Count > 0 ? words : null;
    }

    public static bool TryParseTimeParts(string minStr, string secStr, out TimeSpan time)
    {
        time = TimeSpan.Zero;
        if (int.TryParse(minStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out var min) &&
            double.TryParse(secStr, NumberStyles.Float, CultureInfo.InvariantCulture, out var sec))
        {
            time = TimeSpan.FromSeconds(min * 60 + sec);
            return true;
        }
        return false;
    }

    private static bool TryParseLrcTimestamp(string ts, out TimeSpan time)
    {
        time = TimeSpan.Zero;

        // [mm:ss.xx]
        if (ts.Length >= 5 && ts.Contains(':'))
        {
            var parts = ts.Split(':');
            if (parts.Length == 2 &&
                int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var min) &&
                double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var sec))
            {
                time = TimeSpan.FromSeconds(min * 60 + sec);
                return true;
            }
        }

        return false;
    }
}
