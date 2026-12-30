using System;
using System.Collections;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using UnityEngine;
using UnityEngine.Networking;

/// <summary>The newest version of a mod on GitHub.</summary>
public class Release
{
    public Version Version;
    public string File, Link, Fingerprint;
}

/// <summary>A mod on the checked list.</summary>
public class Listed
{
    public string guid, name, author, description, version, link, download, sha256;

    /// <summary>The version of the game this version of the mod was tested with, or null.</summary>
    public string game;

    /// <summary>Pictures beside the list, such as "icons/BHL-Library.png", or null.</summary>
    public string icon, picture;

    /// <summary>Names of the mods it doesn't start without.</summary>
    public string[] needs;
}

/// <summary>Talks to GitHub, and to nobody else. Sends nothing but the address of the file.</summary>
public static class Download
{
    public const int MaxMod = 20 * 1024 * 1024, MaxText = 2 * 1024 * 1024, MaxPicture = 512 * 1024;

    private static readonly string[] Hosts = { "github.com", "api.github.com", "raw.githubusercontent.com" };

    /// <summary>"owner/project" from a link to GitHub, or null.</summary>
    public static string Project(string link)
    {
        var match = Regex.Match((link ?? "").Trim(), @"^https://github\.com/([\w-]+/[\w.-]+?)(\.git)?(/.*)?$");
        return match.Success ? match.Groups[1].Value : null;
    }

    /// <summary>Loads a file. The second value given to <paramref name="done"/> says what went wrong, or is null.</summary>
    public static IEnumerator Get(string link, int most, Action<byte[], string> done)
    {
        Uri address;
        if (!Uri.TryCreate(link, UriKind.Absolute, out address) || address.Scheme != "https" || !Hosts.Contains(address.Host))
        {
            done(null, "Only files from GitHub can be loaded.");
            yield break;
        }
        using (var request = UnityWebRequest.Get(link))
        {
            request.timeout = 60;
            request.SendWebRequest();
            while (!request.isDone)
            {
                if (request.downloadedBytes > (ulong)most) request.Abort();
                yield return null;
            }
            if (request.responseCode == 404) done(null, "missing");
            else if (request.responseCode == 403 || request.responseCode == 429) done(null, "GitHub wants a break. Try again in an hour.");
            else if (request.isNetworkError || request.isHttpError) done(null, "No connection to GitHub.");
            else if (request.downloadedBytes > (ulong)most) done(null, "This file is too big for a mod.");
            else done(request.downloadHandler.data, null);
        }
    }

    /// <summary>Asks for the newest version.</summary>
    /// <param name="file">The name of the file to look for, if a project publishes several mods.</param>
    public static IEnumerator Newest(string link, string file, Action<Release, string> done)
    {
        var project = Project(link);
        if (project == null)
        {
            done(null, "This is not a link to a project on GitHub.");
            yield break;
        }
        yield return Get("https://api.github.com/repos/" + project + "/releases/latest", MaxText, (data, wrong) =>
        {
            if (wrong != null) done(null, wrong == "missing" ? "There is no release yet." : wrong);
            else
            {
                string problem;
                var release = Parse(Encoding.UTF8.GetString(data), project, file, out problem);
                done(release, problem);
            }
        });
    }

    /// <summary>Picks the mod out of GitHub's answer.</summary>
    public static Release Parse(string answer, string project, string file, out string problem)
    {
        // The names in here are GitHub's.
        Json data;
        try
        {
            data = Json.Read(answer);
        }
        catch (FormatException)
        {
            problem = "GitHub gave an answer that can't be read.";
            return null;
        }
        var number = Regex.Match(data["tag_name"] ?? "", @"\d+(\.\d+){1,3}");
        var files = data.List("assets").Where(a => (a["name"] ?? "").EndsWith(".dll", StringComparison.OrdinalIgnoreCase) && a["browser_download_url"] != null).ToArray();
        var ours = files.FirstOrDefault(a => a["name"] == file) ?? (files.Length == 1 ? files[0] : null);
        problem = !number.Success ? "The release has no version number." : ours == null ? "The release contains no single mod file." : null;
        // A release can only point to its own project.
        if (problem == null && !ours["browser_download_url"].StartsWith("https://github.com/" + project + "/releases/download/", StringComparison.OrdinalIgnoreCase)) problem = "The release points somewhere else.";
        if (problem != null) return null;
        var digest = ours["digest"] ?? "";
        return new Release { Version = new Version(number.Value), File = ours["name"], Link = ours["browser_download_url"], Fingerprint = digest.StartsWith("sha256:") ? digest.Substring(7) : null };
    }

    // Only pictures out of the list's own folders.
    private static string Beside(string path)
    {
        return path != null && Regex.IsMatch(path, @"^[\w-]+/[\w-]+\.(png|jpg)$") ? path : null;
    }

    /// <summary>What the list has of a mod, if that is newer than <paramref name="have"/>, otherwise null.</summary>
    public static Release Newer(Listed entry, Version have)
    {
        var number = Regex.Match(entry.version ?? "", @"^\d{1,9}(\.\d{1,9}){1,3}$");
        if (!number.Success || new Version(number.Value) <= have) return null;
        return new Release { Version = new Version(number.Value), File = entry.download.Substring(entry.download.LastIndexOf('/') + 1), Link = entry.download, Fingerprint = entry.sha256 };
    }

    /// <summary>Reads the checked list. An entry without a file or its fingerprint is no use, so it is left out.</summary>
    public static Listed[] ParseList(string text)
    {
        try
        {
            return Json.Read(text).List("mods").Select(m => new Listed
            {
                guid = m["guid"], name = m["name"], author = m["author"], description = m["description"], version = m["version"], link = m["link"], download = m["download"], sha256 = m["sha256"], game = m["game"],
                icon = Beside(m["icon"]), picture = Beside(m["picture"]), needs = m.List("needs").Select(n => n["name"]).Where(n => n != null).ToArray()
            }).Where(m => m.guid != null && m.name != null && m.download != null && m.sha256 != null).ToArray();
        }
        catch (FormatException)
        {
            return new Listed[0];
        }
    }
}
