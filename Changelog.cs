using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

/// <summary>What was new in each version of a mod, from its releases on GitHub.</summary>
public class Changelog
{
    public class Entry
    {
        /// <summary>As the release is named, such as "1.2.0".</summary>
        public string Version;

        /// <summary>Such as "30 December 2026", or empty.</summary>
        public string Date;

        public List<Markdown.Line> Lines;
    }

    /// <summary>The newest first. Null while it loads or if that failed.</summary>
    public Entry[] Entries;

    /// <summary>What went wrong, or null.</summary>
    public string Problem;

    /// <summary>Reads GitHub's answer. Throws a FormatException if it is none.</summary>
    public static Entry[] Parse(string answer)
    {
        // GitHub sends a bare list, and the reader wants an object around it. The names in here are GitHub's.
        return Json.Read("{\"all\":" + answer + "}").List("all").Where(r => !string.IsNullOrEmpty(r["tag_name"])).Select(r =>
        {
            DateTime day;
            var known = DateTime.TryParse(r["published_at"], CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, out day);
            var lines = Markdown.Read(r["body"] ?? "");
            if (lines.Count == 0) lines.Add(new Markdown.Line { Text = "The author wrote nothing about this version." });
            return new Entry
            {
                Version = Regex.Replace(r["tag_name"], @"^v(?=\d)", ""),
                Date = known ? day.ToString("d MMMM yyyy", CultureInfo.InvariantCulture) : "",
                Lines = lines
            };
        }).ToArray();
    }
}
