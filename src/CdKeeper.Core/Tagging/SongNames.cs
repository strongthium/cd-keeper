using System.Text.RegularExpressions;

namespace Strongthium.CdKeeper.Tagging;

/// <summary>Song names pasted from somewhere else (a web page, a shop, the back of the case typed up): one a line, with the
/// numbers before them and the lengths after them taken off.</summary>
public static partial class SongNames
{
    public static List<string> Parse(string text) =>
        [.. text.Split('\n').Select(line => Length().Replace(Number().Replace(line.Trim(), ""), "").Trim().Trim('"', '“', '”').Trim()).Where(name => name.Length > 0)];

    /// <summary>"1. ", "01 - ", "3) ", "Track 4: " or a number and a tab: a number alone isn't one ("99 Luftballons").</summary>
    [GeneratedRegex(@"^(?:track\s+)?\d{1,3}(?:\s*[.):\-–—]\s+|\s*\t\s*)", RegexOptions.IgnoreCase)]
    private static partial Regex Number();

    /// <summary>"3:45", "(3:45)" or "[1:03:45]" at the end, with what sets it off.</summary>
    [GeneratedRegex(@"(?:\s+[-–—])?\s+[(\[]?(?:\d{1,2}:)?\d{1,2}:\d{2}[)\]]?$")]
    private static partial Regex Length();
}
