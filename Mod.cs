using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using BepInEx;
using BepInEx.Bootstrap;
using Mono.Cecil;
using UnityEngine;

/// <summary>What a mod says about itself in the mod.json inside its file. Every line is optional.</summary>
public class Details
{
    public string name, description, author, homepage, license, updates;

    /// <summary>The version of the game it was tested with, such as "1.5.3", or null.</summary>
    public string game;

    public Other[] needs = new Other[0], worksWith = new Other[0];

    public static Details Read(string text)
    {
        var json = Json.Read(text);
        Func<string, Other[]> others = list => json.List(list).Where(o => o["guid"] != null)
            .Select(o => new Other { guid = o["guid"], name = o["name"] ?? o["guid"], link = o["link"], about = o["about"] }).ToArray();
        return new Details
        {
            name = json["name"], description = json["description"], author = json["author"], homepage = json["homepage"], license = json["license"], updates = json["updates"], game = json["game"],
            needs = others("needs"), worksWith = others("worksWith")
        };
    }
}

/// <summary>Another mod that a mod needs, or that goes well with it.</summary>
public class Other
{
    public string guid, name, link, about;

    /// <summary>The oldest version that will do, or null.</summary>
    public Version Least;
}

/// <summary>One mod file, switched on or off. Reading it doesn't run it.</summary>
public class Mod
{
    public const string On = ".dll", Off = ".dll.off", Old = ".old";

    public string Path, Guid, Name;
    public Version Version;
    public Details Details = new Details();
    public byte[] Picture;
    public List<Safety.Finding> Findings;

    /// <summary>What it doesn't start without. BepInEx decides by the attributes in the code, mod.json only adds names and links.</summary>
    public Other[] Needs = new Other[0];

    /// <summary>The next version, once one is known.</summary>
    public Release Update;

    /// <summary>Whether the game started with it, and whether its file is another one since.</summary>
    public bool WasOn, Replaced;

    /// <summary>Whether the next start is any different for it. Switched off and on again, everything is as before.</summary>
    public bool Changed { get { return IsOn != WasOn || IsOn && Replaced; } }

    private Texture2D icon;

    public bool IsOn { get { return Path.EndsWith(On, StringComparison.OrdinalIgnoreCase); } }

    /// <summary>The running mod, or null.</summary>
    public BaseUnityPlugin Running
    {
        get
        {
            PluginInfo info;
            return Chainloader.PluginInfos.TryGetValue(Guid, out info) ? info.Instance : null;
        }
    }

    /// <summary>Square, 256 pixels wide at best. Null if the mod has none.</summary>
    public Texture2D Icon
    {
        get
        {
            if (icon || Picture == null) return icon;
            icon = new Texture2D(2, 2, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp };
            if (!icon.LoadImage(Picture)) Picture = null;
            return icon;
        }
    }

    /// <summary>Reads a mod from its bytes. Null if there is no BepInEx plugin in it.</summary>
    public static Mod Read(byte[] file, string path)
    {
        // The marks for needed mods use a type of BepInEx, so its files have to be found.
        using (var resolver = new DefaultAssemblyResolver())
        using (var assembly = AssemblyDefinition.ReadAssembly(new MemoryStream(file), new ReaderParameters { AssemblyResolver = resolver }))
        {
            resolver.AddSearchDirectory(Paths.BepInExAssemblyDirectory);
            var mark = assembly.MainModule.GetTypes().SelectMany(t => t.CustomAttributes).FirstOrDefault(a => a.AttributeType.FullName == "BepInEx.BepInPlugin");
            if (mark == null) return null;

            var mod = new Mod
            {
                Path = path, Guid = (string)mark.ConstructorArguments[0].Value, Name = (string)mark.ConstructorArguments[1].Value,
                Version = new Version((string)mark.ConstructorArguments[2].Value), Findings = Safety.Look(file)
            };
            foreach (var resource in assembly.MainModule.Resources.OfType<EmbeddedResource>())
            {
                // The .NET SDK puts the project's name in front.
                if (resource.Name == "mod.json" || resource.Name.EndsWith(".mod.json"))
                {
                    try
                    {
                        mod.Details = Details.Read(Encoding.UTF8.GetString(resource.GetResourceData()));
                    }
                    catch (FormatException)
                    {
                        // A typing mistake in the description is no reason to hide the mod.
                    }
                }
                if (resource.Name == "icon.png" || resource.Name.EndsWith(".icon.png")) mod.Picture = resource.GetResourceData();
            }
            mod.Needs = NeedsOf(assembly, mod.Details.needs);
            if (!string.IsNullOrEmpty(mod.Details.name)) mod.Name = mod.Details.name;
            return mod;
        }
    }

    private static Other[] NeedsOf(AssemblyDefinition assembly, Other[] described)
    {
        var needs = new List<Other>();
        foreach (var mark in assembly.MainModule.GetTypes().SelectMany(t => t.CustomAttributes).Where(a => a.AttributeType.FullName == "BepInEx.BepInDependency"))
        {
            // The second value is either the oldest version, or whether it is needed (1) or only welcome (2).
            var guid = (string)mark.ConstructorArguments[0].Value;
            var second = mark.ConstructorArguments.Count > 1 ? mark.ConstructorArguments[1].Value : null;
            if (second is int && ((int)second & 1) == 0 || needs.Any(n => n.guid == guid)) continue;
            var need = described.FirstOrDefault(d => d.guid == guid) ?? new Other { guid = guid, name = guid };
            var number = Regex.Match(second as string ?? "", @"\d+(\.\d+){1,3}");
            if (number.Success) need.Least = new Version(number.Value);
            needs.Add(need);
        }
        return needs.ToArray();
    }

    /// <summary>Every mod in the folder, by name. A file that can't be read is left out.</summary>
    public static List<Mod> All(string folder)
    {
        var mods = new List<Mod>();
        foreach (var path in Directory.GetFiles(folder, "*", SearchOption.AllDirectories))
        {
            if (!path.EndsWith(On, StringComparison.OrdinalIgnoreCase) && !path.EndsWith(Off, StringComparison.OrdinalIgnoreCase)) continue;
            try
            {
                var mod = Read(File.ReadAllBytes(path), path);
                if (mod != null) mods.Add(mod);
            }
            catch (Exception)
            {
                // Libraries of other mods may be anything. BepInEx itself reports what it can't load.
            }
        }
        return mods.OrderBy(m => m.Name).ToList();
    }

    /// <summary>Takes effect with the next start, because a running mod can't be taken out of the game.</summary>
    public void Switch()
    {
        var target = IsOn ? Path + ".off" : Path.Substring(0, Path.Length - ".off".Length);
        Rename(Path, target);
        Path = target;
    }

    /// <summary>Removes the file and the settings. Windows keeps running files, so they are renamed until the next start.</summary>
    public void Remove(string settings)
    {
        Aside(Path);
        // Otherwise a running mod could write its settings again.
        if (Running) Running.Config.SaveOnConfigSet = false;
        File.Delete(System.IO.Path.Combine(settings, Guid + ".cfg"));
    }

    /// <summary>
    /// Puts a downloaded file into the folder, or in the place of the version that is there. Everything is checked
    /// before the first file changes. Returns what is wrong, or null.
    /// </summary>
    /// <param name="installed">The mod to replace, or null.</param>
    /// <param name="fingerprint">What the publisher says the file is.</param>
    /// <param name="known">Whether exactly this file is on the checked list.</param>
    public static string Install(byte[] file, string name, string folder, Mod installed, string fingerprint, bool known, string guid = null)
    {
        var wrong = Check(file, name, installed, fingerprint, known, guid);
        if (wrong != null) return wrong;

        var target = installed != null ? installed.Path : System.IO.Path.Combine(folder, name);
        // Written next to it first: if the disk is full, the old version is still whole.
        var fresh = target + ".new";
        File.WriteAllBytes(fresh, file);
        try
        {
            if (File.Exists(target)) Aside(target);
        }
        catch (IOException)
        {
            File.Delete(fresh);
            return "Something still uses the old file. Close the game, start it again and try once more.";
        }
        File.Move(fresh, target);
        return null;
    }

    /// <summary>The reasons to refuse a file, or null.</summary>
    public static string Check(byte[] file, string name, Mod installed, string fingerprint, bool known, string guid = null)
    {
        if (!Regex.IsMatch(name, @"^[\w][\w .-]*\.dll\z")) return "This is not a mod file.";
        if (string.IsNullOrEmpty(fingerprint)) return "The publisher gives no fingerprint, so nobody can tell if the file is real.";
        if (Safety.Fingerprint(file) != fingerprint.ToLowerInvariant()) return "This is not the file that was published. It was not installed.";
        Mod mod;
        try
        {
            mod = Read(file, name);
        }
        catch (Exception)
        {
            return "This file can't be read, so it can't be checked. It was not installed.";
        }
        if (mod == null) return "This is not a mod for BepInEx.";
        if (guid != null && mod.Guid != guid) return "The link leads to a different mod.";
        if (installed != null && mod.Guid != installed.Guid) return "This is a different mod with the same link. It was not installed.";
        if (installed != null && mod.Version <= installed.Version) return "You already have this version.";
        var danger = mod.Findings.Where(f => f.Danger).Select(f => f.Text).ToArray();
        if (danger.Length > 0 && !known) return "Not installed, because it could " + string.Join(" and ", danger) + ". Mods for this game don't need that.";
        return null;
    }

    private static void Aside(string path)
    {
        // A number, because the same mod can be replaced twice before the game starts again.
        var i = 0;
        while (File.Exists(path + "." + i + Old)) i++;
        Rename(path, path + "." + i + Old);
    }

    // At a start with new mods, BepInEx reads all of them, and also opens the files they build on, such as our library.
    // It never closes those again, and Windows doesn't rename open files. They are only needed while it reads.
    private static void Rename(string from, string to)
    {
        TypeLoader.Resolver.Dispose();
        File.Move(from, to);
    }

    /// <summary>Clears away what the last session had to leave.</summary>
    public static void CleanUp(string folder)
    {
        foreach (var path in Directory.GetFiles(folder, "*", SearchOption.AllDirectories))
            if (Regex.IsMatch(path, @"\.dll(\.off)?\.(\d+\.old|new)$"))
            {
                try
                {
                    File.Delete(path);
                }
                catch (Exception)
                {
                    // After a restart, the last game may still be closing. The next start gets it.
                }
            }
    }
}
