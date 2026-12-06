using System.Globalization;
using System.Text;

namespace CordMic.Core;

/// <summary>One repeated piece of text on a page: the two source strings and why they were flagged.</summary>
public sealed record DuplicateText(string First, string Second, string Why);

/// <summary>
/// 1.1.3: finds text that says the same thing twice on one Settings page (the 1.1.2 Connection page showed the USB
/// tethering instructions twice, and "Connect the phone with USB tethering first" twice, once in lower case).
/// Case, punctuation and spacing are ignored. Two strings clash when they are equal, when a sentence or line of one
/// equals a sentence or line of the other, or when two longer sentences share nearly all their words.
/// </summary>
public static class TextDuplicates
{
    /// <summary>Sentences shorter than this many words are only compared as whole strings (labels such as "Phone").</summary>
    public const int MinSentenceWords = 4;
    /// <summary>Near-duplicate sentences need at least this many words and this word overlap (Jaccard index).</summary>
    public const int MinNearWords = 6;
    public const double NearThreshold = 0.8;

    /// <summary>Lower-case words only: punctuation, digits' separators, list numbers and spacing removed.</summary>
    public static string Normalize(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        var sb = new StringBuilder(text.Length);
        bool gap = true;
        foreach (var ch in text)
        {
            if (char.IsLetterOrDigit(ch)) { sb.Append(char.ToLowerInvariant(ch)); gap = false; }
            else if (!gap) { sb.Append(' '); gap = true; }
        }
        return sb.ToString().Trim();
    }

    private static readonly System.Text.RegularExpressions.Regex ListMarker = new(@"^\s*\d{1,2}[.)]\s+", System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>Splits a text into lines and sentences (a full stop, ! or ? followed by a space ends one; "1." list numbers are dropped).</summary>
    public static IEnumerable<string> Sentences(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) yield break;
        foreach (var raw in text.Split('\n'))
        {
            var line = ListMarker.Replace(raw, "");
            int start = 0;
            for (int i = 0; i < line.Length; i++)
            {
                bool end = line[i] is '.' or '!' or '?' && (i + 1 == line.Length || char.IsWhiteSpace(line[i + 1]));
                if (!end) continue;
                var s = line[start..(i + 1)];
                if (Normalize(s).Length > 0) yield return s;
                start = i + 1;
            }
            if (start < line.Length && Normalize(line[start..]).Length > 0) yield return line[start..];
        }
    }

    private static int Words(string normalized) => normalized.Length == 0 ? 0 : normalized.Split(' ').Length;

    private static double Jaccard(string a, string b)
    {
        var x = new HashSet<string>(a.Split(' '));
        var y = new HashSet<string>(b.Split(' '));
        int inter = x.Count(y.Contains);
        int union = x.Count + y.Count - inter;
        return union == 0 ? 0 : (double)inter / union;
    }

    /// <summary>Every pair of different strings in <paramref name="texts"/> (all visible at once) that repeat each other.</summary>
    public static IReadOnlyList<DuplicateText> Find(IEnumerable<string?> texts)
    {
        var list = texts.Where(t => !string.IsNullOrWhiteSpace(t)).Select(t => t!).ToList();
        var found = new List<DuplicateText>();
        for (int i = 0; i < list.Count; i++)
        {
            var na = Normalize(list[i]);
            var sa = Sentences(list[i]).Select(Normalize).Where(s => s.Length > 0).ToList();
            for (int j = i + 1; j < list.Count; j++)
            {
                var nb = Normalize(list[j]);
                if (na == nb) { found.Add(new(list[i], list[j], "same text")); continue; }
                var sb = Sentences(list[j]).Select(Normalize).Where(s => s.Length > 0).ToList();
                string? why = null;
                foreach (var a in sa)
                {
                    int wa = Words(a);
                    foreach (var b in sb)
                    {
                        if (a == b && wa >= MinSentenceWords) { why = "same sentence: " + a; break; }
                        int wb = Words(b);
                        if (wa >= MinNearWords && wb >= MinNearWords && Jaccard(a, b) >= NearThreshold) { why = "near-identical sentences: " + a + " / " + b; break; }
                    }
                    if (why is not null) break;
                }
                if (why is not null) found.Add(new(list[i], list[j], why));
            }
        }
        return found;
    }
}
