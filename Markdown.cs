using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

/// <summary>
/// Turns a text from GitHub into lines the game can show. The game's font has one weight and only plain English
/// letters, so formatting inside a line is taken out, and what stands on a line of its own keeps its look.
/// </summary>
public static class Markdown
{
    public enum Kind { Text, Heading, Quote, Code }

    public class Line
    {
        public Kind Kind;

        /// <summary>How deep it is in lists and quotes.</summary>
        public int Depth;

        /// <summary>What stands in front, such as "- " or "2. ". When the text takes several lines, they all start behind it.</summary>
        public string Mark = "";

        /// <summary>Empty for a gap.</summary>
        public string Text = "";
    }

    // Nobody writes this much, and the patterns below take long on endless lines.
    private const int MostText = 20000, MostLine = 3000;

    private const string Address = @"\((?:[^()\n]|\([^()\n]*\))*\)", Name = @"\[((?:[^\[\]\n]|\[[^\[\]\n]*\])*)\]";

    // Code comes first in the pattern, so whatever it contains is stepped over.
    private const string AnyCode = @"(?<code>^[ \t]*(?<fence>(?>```+|~~~+))[^\n]*\n.*?(?:^[ \t]*\k<fence>[`~]*[ \t]*$|\z)|(?<!`)(?<ticks>(?>`+))[^`\n]+\k<ticks>)|";

    static Markdown()
    {
        // Without this, .NET builds most of the patterns below anew for every line.
        Regex.CacheSize = Math.Max(Regex.CacheSize, 60);
    }

    public static List<Line> Read(string text)
    {
        var tooLong = text.Length > MostText;
        if (tooLong) text = text.Substring(0, MostText);
        text = text.Replace("\r\n", "\n").Replace('\r', '\n').Replace("\t", "    ");
        text = Outside(text, @"<!--.*?(-->|\z)", "");
        text = Outside(text, @"<li\b[^>\n]*>", "\n- ");
        text = Outside(text, @"<h[1-6]\b[^>\n]*>", "\n# ");
        text = Outside(text, @"<hr\b[^>\n]*>|</?(p|div|ul|ol|li|h[1-6]|details|summary|table|tr|blockquote|center)\b[^>\n]*>", "\n");

        // "[name]: address" somewhere in the text belongs to "[name]" somewhere else.
        var names = new List<string>();
        text = Outside(text, @"^ {0,3}\[(?<name>[^\]\n^][^\]\n]*)\]:[ ]*\S[^\n]*$", found =>
        {
            names.Add(found.Groups["name"].Value.ToLowerInvariant());
            return "";
        });

        var result = new List<Line>();
        var lists = new List<int>(); // how far in each list around this line starts
        var rows = text.Split('\n').Select(r => r.Length > MostLine ? r.Substring(0, MostLine) + "..." : r).ToArray();
        string fence = null;
        var fenceDepth = 0;
        var wasQuoted = false;
        for (var i = 0; i < rows.Length; i++)
        {
            var row = rows[i];
            var edge = Regex.Match(row, @"^\s*(```+|~~~+)([^`]*)$");
            if (fence != null)
            {
                if (edge.Success && edge.Groups[1].Value.StartsWith(fence) && edge.Groups[2].Value.Trim() == "") fence = null;
                else result.Add(new Line { Kind = Kind.Code, Depth = fenceDepth, Text = Letters(row).TrimEnd() });
                continue;
            }

            // Quotes can contain everything else, so only their sign is taken off.
            var quote = Regex.Match(row, @"^ {0,3}((?:> ?)+)(.*)$");
            var quoted = quote.Success;
            var deep = 0;
            // A quote ends the list before it, and the other way round.
            if (quoted != wasQuoted) lists.Clear();
            wasQuoted = quoted;
            if (quoted)
            {
                deep = quote.Groups[1].Value.Count(c => c == '>');
                row = quote.Groups[2].Value;
                var call = Regex.Match(row, @"^\s*\[!(\w+)\]\s*$"); // GitHub's coloured boxes
                if (call.Success) row = call.Groups[1].Value.Substring(0, 1).ToUpperInvariant() + call.Groups[1].Value.Substring(1).ToLowerInvariant() + ":";
                edge = Regex.Match(row, @"^\s*(```+|~~~+)([^`]*)$");
                if (edge.Success) continue; // code in a quote is shown as the quote it is
            }
            var kind = quoted ? Kind.Quote : Kind.Text;
            var before = result.Count > 0 ? result[result.Count - 1] : null;
            var gap = before == null || before.Text == "";

            if (edge.Success)
            {
                fence = edge.Groups[1].Value;
                fenceDepth = lists.Count;
                continue;
            }
            if (row.Trim() == "")
            {
                result.Add(new Line());
                continue;
            }
            // A line of signs under a text makes it a heading. Alone, it is a line across the page.
            if (Regex.IsMatch(row, @"^ {0,3}(=+|-+)\s*$") && !gap && before.Kind == Kind.Text && before.Mark == "" && before.Depth == 0)
            {
                before.Kind = Kind.Heading;
                continue;
            }
            if (Regex.IsMatch(row, @"^ {0,3}([-*_])( *\1){2,}\s*$"))
            {
                lists.Clear();
                result.Add(new Line());
                continue;
            }
            var heading = Regex.Match(row, @"^ {0,3}#{1,6}(?: +(.*?))?(?: +#+)? *$");
            if (heading.Success)
            {
                lists.Clear();
                if (!gap) result.Add(new Line());
                Add(result, Kind.Heading, deep, "", heading.Groups[1].Value, names);
                continue;
            }
            if (row.Contains("|") && i + 1 < rows.Length && rows[i + 1].Contains("|") && Regex.IsMatch(rows[i + 1], @"^\s*\|?\s*:?-+:?\s*(\|\s*:?-+:?\s*)*\|?\s*$"))
            {
                lists.Clear();
                Add(result, Kind.Heading, 0, "", Cells(row), names);
                for (i += 2; i < rows.Length && rows[i].Contains("|"); i++) Add(result, Kind.Text, 0, "", Cells(rows[i]), names);
                i--;
                continue;
            }
            var space = row.Length - row.TrimStart().Length;
            var point = Regex.Match(row, @"^\s*([-*+\u2022]|\d{1,9}[.)])(?: +(\[[ xX]\])(?= ))?(?: +(.*))?$");
            if (point.Success)
            {
                while (lists.Count > 0 && lists[lists.Count - 1] > space) lists.RemoveAt(lists.Count - 1);
                if (lists.Count == 0 || lists[lists.Count - 1] < space) lists.Add(space);
                var mark = point.Groups[1].Value;
                Add(result, kind, deep + lists.Count - 1, (char.IsDigit(mark[0]) ? mark : "-") + " " + (point.Groups[2].Success ? point.Groups[2].Value.ToLowerInvariant() + " " : ""), point.Groups[3].Value, names);
                continue;
            }
            if (space == 0 && !(quoted && lists.Count > 0)) lists.Clear();
            if (space >= 4 && lists.Count == 0 && (gap || before.Kind == Kind.Code))
            {
                result.Add(new Line { Kind = Kind.Code, Depth = deep, Text = Letters(row.Substring(4)).TrimEnd() });
                continue;
            }
            // More text that belongs to a point stands where the point's own text does.
            Add(result, kind, deep + lists.Count, "", row, names);
        }
        if (tooLong) result.Add(new Line { Text = "..." });
        return Tidy(result);
    }

    // Everything but code.
    private static string Outside(string text, string pattern, string by)
    {
        return Outside(text, pattern, found => by);
    }

    private static string Outside(string text, string pattern, Func<Match, string> by)
    {
        return Regex.Replace(text, AnyCode + pattern, found => found.Groups["code"].Success ? found.Value : by(found), RegexOptions.Singleline | RegexOptions.Multiline | RegexOptions.IgnoreCase);
    }

    private static string Cells(string row)
    {
        row = Regex.Replace(row.Trim(), @"^\||(?<!\\)\|$", "");
        row = Regex.Replace(row, @"<br\s*/?>", " ", RegexOptions.IgnoreCase);
        return string.Join(" | ", Regex.Split(row, @"(?<!\\)\|").Select(c => c.Trim()).ToArray());
    }

    private static void Add(List<Line> to, Kind kind, int depth, string mark, string text, List<string> names)
    {
        var parts = Inline(text, names).Split('\n').Select(p => p.Trim()).ToArray();
        for (var i = 0; i < parts.Length; i++)
        {
            // What was only a picture or a tag leaves nothing behind, not even a gap.
            if (parts[i] == "") continue;
            to.Add(new Line { Kind = kind, Depth = i == 0 || mark == "" ? depth : depth + 1, Mark = i == 0 ? mark : "", Text = parts[i] });
        }
    }

    /// <summary>Takes the formatting out of one line.</summary>
    private static string Inline(string text, List<string> names)
    {
        // Code and signs behind a backslash stay as they are, so they wait aside until the end.
        var aside = new List<string>();
        Func<string, string> keep = what =>
        {
            aside.Add(what);
            return "\uE000" + (char)('\uE001' + aside.Count - 1);
        };
        text = text.Replace("\uE000", "");
        text = Regex.Replace(text, @"\\([!-/:-@\[-`{-~])|(?<!`)((?>`+))(.+?)(?<!`)\2(?!`)", found => aside.Count > 4000 ? found.Value : keep(found.Groups[1].Success ? found.Groups[1].Value : found.Groups[3].Value.Trim()));
        text = Regex.Replace(text, @"\\$", "");

        text = Regex.Replace(text, "!" + Name + "(" + Address + @"|\[[^\]\n]*\])", ""); // pictures
        text = Regex.Replace(text, Name + Address, "$1");
        text = Regex.Replace(text, @"\[\^([^\]\n]+)\]:?", "($1)"); // footnotes
        text = Regex.Replace(text, @"\[([^\[\]\n]+)\](?:\[([^\[\]\n]*)\])?", found =>
            names.Contains((string.IsNullOrEmpty(found.Groups[2].Value) ? found.Groups[1] : found.Groups[2]).Value.ToLowerInvariant()) ? found.Groups[1].Value : found.Value);
        text = Regex.Replace(text, @"<((?:https?://|mailto:)[^<>\s]+|[^<>\s@]+@[^<>\s@]+)>", "$1");
        text = Regex.Replace(text, @"<br\s*/?>", "\n", RegexOptions.IgnoreCase);
        text = Regex.Replace(text, @"<(del|s|strike)>(.+?)</\1>", "~~$2~~", RegexOptions.IgnoreCase);
        text = Regex.Replace(text, @"</?[a-zA-Z][^<>\n]*>", "");
        // Addresses can contain signs that would count as formatting. GitHub shortens those of its own pages.
        text = Regex.Replace(text, @"https?://[^\s\uE000]+", found =>
        {
            var issue = Regex.Match(found.Value, @"^https://github\.com/[\w.-]+/[\w.-]+/(?:pull|issues|discussions)/(\d+)([.,;:)]*)$");
            return aside.Count > 4000 ? found.Value : keep(issue.Success ? "#" + issue.Groups[1].Value + issue.Groups[2].Value : found.Value);
        });

        // Without this note, a crossed out text would say the opposite.
        text = Regex.Replace(text, @"~~(?=[^\s~])(.+?)(?<=[^\s~])~~", "(crossed out: $1)");
        // Three times, for bold in italic and the like.
        for (var i = 0; i < 3; i++)
        {
            text = Regex.Replace(text, @"(\*{1,3})(?=[^\s*])(.+?)(?<=[^\s*])\1", "$2");
            text = Regex.Replace(text, @"(?<!\w)(_{1,3})(?=[^\s_])(.+?)(?<=[^\s_])\1(?!\w)", "$2");
        }
        text = Regex.Replace(text, @"(?<![\w:]):[a-z+-][a-z0-9_+-]*:(?![\w:])", ""); // :tada:
        text = Regex.Replace(text, @"&(?:#(\d{1,6})|#[xX]([0-9a-fA-F]{1,5})|(amp|lt|gt|quot|apos|nbsp|copy|mdash|ndash|hellip|bull|rarr|times));", Entity);
        text = Regex.Replace(text, "\uE000(.)", found => found.Groups[1].Value[0] - '\uE001' < aside.Count && found.Groups[1].Value[0] >= '\uE001' ? aside[found.Groups[1].Value[0] - '\uE001'] : "");
        return Regex.Replace(Letters(text), " {2,}", " ").Trim();
    }

    private static string Entity(Match found)
    {
        if (found.Groups[3].Success)
            switch (found.Groups[3].Value)
            {
                case "amp": return "&";
                case "lt": return "<";
                case "gt": return ">";
                case "quot": return "\"";
                case "apos": return "'";
                case "copy": return "(c)";
                case "mdash":
                case "ndash":
                case "bull": return "-";
                case "hellip": return "...";
                case "rarr": return "->";
                case "times": return "x";
                default: return " ";
            }
        var number = found.Groups[1].Success ? int.Parse(found.Groups[1].Value) : Convert.ToInt32(found.Groups[2].Value, 16);
        // Anything above is an emoji, and below are signs that control a printer.
        return number >= ' ' && number < 0xD800 ? ((char)number).ToString() : "";
    }

    private static readonly Dictionary<char, string> Others = new Dictionary<char, string>
    {
        { '\u2018', "'" }, { '\u2019', "'" }, { '\u201A', "'" }, { '\u201C', "\"" }, { '\u201D', "\"" }, { '\u201E', "\"" }, { '\u00AB', "\"" }, { '\u00BB', "\"" },
        { '\u2010', "-" }, { '\u2011', "-" }, { '\u2012', "-" }, { '\u2013', "-" }, { '\u2014', "-" }, { '\u2212', "-" }, { '\u2022', "-" }, { '\u00B7', "-" },
        { '\u2026', "..." }, { '\u00A0', " " }, { '\u202F', " " }, { '\u2009', " " }, { '\u2192', "->" }, { '\u21D2', "=>" }, { '\u2190', "<-" }, { '\u2194', "<->" },
        { '\u00D7', "x" }, { '\u2264', "<=" }, { '\u2265', ">=" }, { '\u2260', "!=" }, { '\u00B1', "+-" }, { '\u00A9', "(c)" }, { '\u00AE', "(R)" }, { '\u2122', "(TM)" },
        { '\u00DF', "ss" }, { '\u00E6', "ae" }, { '\u00C6', "AE" }, { '\u0153', "oe" }, { '\u00F8', "o" }, { '\u00D8', "O" }, { '\u0142', "l" }, { '\u0141', "L" }
    };

    /// <summary>Writes a text with the letters the font has: without accents, curly quotes and emojis.</summary>
    private static string Letters(string text)
    {
        if (text.All(c => c < 127)) return text;
        var result = new StringBuilder();
        foreach (var c in text)
        {
            string other;
            if (c < 127) result.Append(c);
            else if (Others.TryGetValue(c, out other)) result.Append(other);
            else
                switch (char.GetUnicodeCategory(c))
                {
                    // Halves of emojis, signs that change them, small pictures and accents on their own.
                    case UnicodeCategory.Surrogate:
                    case UnicodeCategory.Format:
                    case UnicodeCategory.Control:
                    case UnicodeCategory.OtherSymbol:
                    case UnicodeCategory.NonSpacingMark:
                    case UnicodeCategory.EnclosingMark: break;
                    default:
                        // A letter with an accent comes apart into the letter and the accent.
                        var bare = c.ToString().Normalize(NormalizationForm.FormD)[0];
                        result.Append(bare < 127 ? bare : c);
                        break;
                }
        }
        return result.ToString();
    }

    // Single gaps only, and none at the ends. Leaves out what isn't news.
    private static List<Line> Tidy(List<Line> lines)
    {
        var result = new List<Line>();
        var skip = false;
        foreach (var line in lines)
        {
            if (line.Text == "" && line.Kind != Kind.Code)
            {
                skip = false;
                if (result.Count > 0 && result[result.Count - 1].Text != "") result.Add(line);
                continue;
            }
            // Our own releases tell newcomers how to install in such a paragraph. GitHub adds a link to all changes in the code.
            if (line.Kind == Kind.Text && line.Text.StartsWith("New here?")) skip = true;
            if (skip || line.Text.StartsWith("Full Changelog: http")) continue;
            result.Add(line);
        }
        while (result.Count > 0 && result[result.Count - 1].Text == "") result.RemoveAt(result.Count - 1);
        return result;
    }
}
