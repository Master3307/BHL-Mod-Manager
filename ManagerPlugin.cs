using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using BepInEx;
using BepInEx.Bootstrap;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

/// <summary>A picture from the internet.</summary>
public class Loaded
{
    /// <summary>Null while it loads, and for good if that failed.</summary>
    public Texture2D Texture;

    /// <summary>When loading ended, or -1.</summary>
    public float Since = -1;
}

/// <summary>Shows, updates, switches and removes mods inside the game.</summary>
[BepInPlugin("de.mrkoby07.bhl.modmanager", "BHL Mod Manager", "1.6.0")]
public class ManagerPlugin : BaseUnityPlugin
{
    // The list of mods is a project of its own, so new mods show up without a new version of the manager.
    private const string ListFolder = "https://raw.githubusercontent.com/Master3307/BHL-Mod-List/master/";

    public static ManagerPlugin Me;
    public static readonly LogBook Log = new LogBook();

    public List<Mod> Mods;
    public Listed[] Checked = new Listed[0];

    /// <summary>What the checked list has to say instead of mods, or null.</summary>
    public string ListNote = "Loading...";

    /// <summary>Whether the next start is any different from this one.</summary>
    public bool Restart { get { return removed || Mods.Any(m => m.Changed); } }

    /// <summary>Whether it is asking for new versions right now.</summary>
    public bool Looking;

    /// <summary>What the library found out about mods that get in each other's way, as GUID and text.</summary>
    public List<KeyValuePair<string, string>> Problems = new List<KeyValuePair<string, string>>();

    /// <summary>Mods that broke off while they started, by GUID, with the first line of the error.</summary>
    public readonly Dictionary<string, string> Failed = new Dictionary<string, string>();

    public ConfigEntry<bool> Look;

    private readonly Dictionary<string, Loaded> pictures = new Dictionary<string, Loaded>();
    private readonly Dictionary<string, Changelog> changelogs = new Dictionary<string, Changelog>();
    private ConfigEntry<KeyCode> key;
    private ConfigEntry<bool> button;
    private bool asked, shared, removed;

    private void Awake()
    {
        Me = this;
        Log.Start();
        Crash.Begin(gameObject);
        key = Config.Bind("General", "Key", KeyCode.F1, "Opens and closes the mod manager.");
        button = Config.Bind("General", "Show the button", true, "The puzzle piece on the map and with your characters.");
        Look = Config.Bind("Updates", "Look for updates", true, "Looks for new versions when you open the manager for the first time after a start. Nothing is installed by itself.");

        Mod.CleanUp(Paths.PluginPath);
        var harmony = new Harmony(Info.Metadata.GUID);
        Panel.Install(harmony);
    }

    // Not in Awake: only now is every mod there, also the library.
    private void Start()
    {
        StartCoroutine(FindFailed());
        shared = ShareButtons();
        if (shared) return;
        var harmony = new Harmony(Info.Metadata.GUID);
        harmony.Patch(AccessTools.Method("MotherBrain_Map:Update"), prefix: new HarmonyMethod(typeof(ManagerPlugin), nameof(BeforeMap)));
        harmony.Patch(AccessTools.Method("MotherBrain_FileIO:Update"), prefix: new HarmonyMethod(typeof(ManagerPlugin), nameof(BeforeCharacters)));
    }

    /// <summary>
    /// Lets the library place the puzzle piece among the buttons of other mods. False without the library, or with one from
    /// before 1.1. Then the manager does it alone, because it is there to get the library in the first place.
    /// </summary>
    private bool ShareButtons()
    {
        var library = AccessTools.TypeByName("BattleheartMods.Library");
        if (library == null) return false;
        var kinds = new[] { typeof(string), typeof(string), typeof(Texture2D), typeof(Action), typeof(Func<bool>) };
        var calls = new[] { "AddMapButton", "AddListButton" }.Select(c => library.GetMethod(c, kinds)).ToArray();
        if (calls.Any(c => c == null)) return false;
        var picture = ManagerPanel.Load("button.png");
        foreach (var call in calls) call.Invoke(null, new object[] { Info.Metadata.GUID, "mods", picture, (Action)OpenMenu, (Func<bool>)(() => button.Value) });
        return true;
    }

    private void Update()
    {
        Log.Update();
        if (Input.GetKeyDown(key.Value)) OpenMenu();
    }

    private void OnApplicationQuit()
    {
        Crash.End();
        Restarter.WhenQuitting();
    }

    public void OpenMenu()
    {
        if (Mods == null)
        {
            Mods = Mod.All(Paths.PluginPath);
            foreach (var mod in Mods) mod.WasOn = mod.IsOn;
        }
        FindProblems();
        Panel.Toggle<ManagerPanel>();
        if (asked || !Look.Value) return;
        asked = true;
        StartCoroutine(Ask());
    }

    /// <summary>Opens the library's menu of all menus. Null if there is no library, or one from before it had that.</summary>
    public Action Menus
    {
        get
        {
            PluginInfo library;
            if (!Chainloader.PluginInfos.TryGetValue("de.mrkoby07.bhl.library", out library) || !library.Instance) return null;
            var open = library.Instance.GetType().GetMethod("OpenMenu", Type.EmptyTypes);
            return open == null ? (Action)null : () => open.Invoke(library.Instance, null);
        }
    }

    public void Say(string text)
    {
        Logger.LogInfo(text);
    }

    /// <summary>Asks the library, if it is there. The manager also works without it.</summary>
    public void FindProblems()
    {
        PluginInfo library;
        if (!Chainloader.PluginInfos.TryGetValue("de.mrkoby07.bhl.library", out library) || !library.Instance) return;
        var type = library.Instance.GetType().Assembly.GetType("BattleheartMods.Library");
        var ask = type == null ? null : type.GetMethod("Problems", Type.EmptyTypes);
        if (ask != null) Problems = ask.Invoke(null, null) as List<KeyValuePair<string, string>> ?? Problems;
    }

    // One frame later, when the others have started too.
    private IEnumerator FindFailed()
    {
        yield return null;
        var text = Log.Beginning();
        var known = Log.Text(true);
        foreach (var info in Chainloader.PluginInfos.Values.Where(p => p.Instance))
        {
            var type = info.Instance.GetType().FullName;
            // Beginners often keep the same name for the class. Then nobody can tell whose error it is.
            if (Chainloader.PluginInfos.Values.Count(p => p.Instance && p.Instance.GetType().FullName == type) > 1) continue;
            var error = LogBook.Failure(text, type);
            if (error == null) continue;
            Failed[info.Metadata.GUID] = error;
            if (LogBook.Failure(known, type) == null) Logger.LogError(info.Metadata.Name + " had an error when it started: " + error);
        }
    }

    /// <summary>The version of the game a mod was tested with, if that isn't the one that runs. Null if it is, or if nobody says.</summary>
    public string Untested(Mod mod)
    {
        // The list can be ahead: after an update of the game, a mod is often tested again without a new version of it.
        var listed = Checked.FirstOrDefault(c => c.guid == mod.Guid && c.version == mod.Version.ToString());
        return Other(listed != null && listed.game != null ? listed.game : mod.Details.game);
    }

    /// <summary>The same version of the game back if it isn't the one that runs, otherwise null.</summary>
    public static string Other(string game)
    {
        return string.IsNullOrEmpty(game) || game == Application.version ? null : game;
    }

    public Mod Find(string guid)
    {
        return Mods.FirstOrDefault(m => m.Guid == guid);
    }

    /// <summary>Whether something this mod needs isn't there, is too old or is switched off.</summary>
    public bool Lacks(Mod mod)
    {
        return mod.Needs.Any(n => !Good(n) || !Find(n.guid).IsOn);
    }

    private bool Good(Other need)
    {
        var have = Find(need.guid);
        return have != null && (need.Least == null || have.Version >= need.Least);
    }

    /// <summary>The mods that are on and can't do without this one, also by way of others.</summary>
    public List<Mod> Users(Mod mod)
    {
        var users = new List<Mod>();
        var look = new Queue<Mod>(new[] { mod });
        while (look.Count > 0)
        {
            var one = look.Dequeue();
            foreach (var user in Mods.Where(m => m.IsOn && m != mod && !users.Contains(m) && m.Needs.Any(n => n.guid == one.Guid)))
            {
                users.Add(user);
                look.Enqueue(user);
            }
        }
        return users;
    }

    public void Switch(Mod mod)
    {
        mod.Switch();
        Say("Turned " + (mod.IsOn ? "on " : "off ") + mod.Name);
    }

    public void Remove(Mod mod)
    {
        mod.Remove(Paths.ConfigPath);
        Mods.Remove(mod);
        if (mod.WasOn) removed = true;
        Say("Removed " + mod.Name + " " + mod.Version);
    }

    /// <summary>Installs and switches on everything a mod needs, and what that needs in turn.</summary>
    public IEnumerator Complete(string guid, Action<string> say)
    {
        // Each one is tried once, so mods that need each other come to an end.
        var tried = new List<string>();
        var look = new Queue<string>(new[] { guid });
        while (look.Count > 0)
        {
            var mod = Find(look.Dequeue());
            if (mod == null) continue;
            foreach (var need in mod.Needs.Where(n => !tried.Contains(n.guid)))
            {
                tried.Add(need.guid);
                if (!Good(need))
                {
                    string trouble = null;
                    yield return Get(need, text => trouble = text);
                    if (!Good(need))
                    {
                        say(mod.Name + " needs " + need.name + ", which could not be installed: " + trouble);
                        yield break;
                    }
                }
                try
                {
                    if (!Find(need.guid).IsOn) Switch(Find(need.guid));
                }
                catch (IOException)
                {
                    say(need.name + " could not be switched on.");
                    yield break;
                }
                look.Enqueue(need.guid);
            }
        }
        var ready = Find(guid);
        if (ready != null && !ready.Changed && !tried.Any(t => Find(t).Changed)) say(ready.Name + (ready.IsOn ? " is on, as before." : " is still turned off."));
        else if (ready != null) say(ready.Name + (tried.Count == 0 ? " is" : " and all it needs are") + " there the next time you start the game.");
    }

    /// <summary>Installs every new version that was found, one after the other. One that fails doesn't stop the rest.</summary>
    public IEnumerator UpdateAll(Action<string> say)
    {
        var all = Mods.Where(m => m.Update != null).Select(m => m.Guid).ToArray();
        var failed = new List<string>();
        for (var i = 0; i < all.Length; i++)
        {
            var mod = Find(all[i]);
            // Somebody may have removed it since, or another one needed it and brought it along.
            if (mod == null || mod.Update == null) continue;
            var step = "Updating " + mod.Name + " (" + (i + 1) + " of " + all.Length + ")...";
            say(step);
            var answer = "";
            yield return Fetch(mod.Update.Link, FileName(mod), mod.Update.Fingerprint, mod, text => answer = text);
            mod = Find(all[i]);
            if (mod == null) continue;
            if (mod.Update != null) failed.Add(mod.Name + " was not updated: " + answer);
            // The new version may need something the old one didn't.
            else yield return Complete(mod.Guid, text => answer = text);
            if (mod.Update == null && Lacks(Find(mod.Guid))) failed.Add(answer);
        }
        say(failed.Count > 0 ? string.Join(" ", failed.ToArray()) : Restart ? "Everything is up to date the next time you start the game." : "Everything is up to date.");
    }

    // The checked list comes first. The link in the mod's own description is only for what isn't on it.
    private IEnumerator Get(Other need, Action<string> say)
    {
        var listed = Checked.FirstOrDefault(c => c.guid == need.guid);
        if (listed != null)
        {
            yield return Fetch(listed.download, listed.download.Substring(listed.download.LastIndexOf('/') + 1), listed.sha256, Find(need.guid), say, need.guid);
            yield break;
        }
        Release found = null;
        yield return Download.Newest(need.link, null, (release, wrong) =>
        {
            found = release;
            say(wrong);
        });
        if (found != null) yield return Fetch(found.Link, found.File, found.Fingerprint, Find(need.guid), say, need.guid);
    }

    /// <summary>Loads the checked list and looks for new versions: on the list, or else at the mod's own link.</summary>
    public IEnumerator Ask()
    {
        asked = Looking = true;
        ListNote = "Loading...";
        changelogs.Clear();
        yield return Download.Get(ListFolder + "mods.json", Download.MaxText, (data, wrong) =>
        {
            ListNote = wrong == "missing" ? "The list of mods isn't online yet." : wrong;
            if (wrong == null) Checked = Download.ParseList(Encoding.UTF8.GetString(data));
        });
        foreach (var mod in Mods)
        {
            var listed = Checked.FirstOrDefault(c => c.guid == mod.Guid);
            if (listed != null) mod.Update = Download.Newer(listed, mod.Version);
        }
        // GitHub only answers 60 questions an hour, so it is only asked about what isn't on the list.
        foreach (var mod in Mods.Where(m => Checked.All(c => c.guid != m.Guid) && Download.Project(m.Details.updates) != null).ToArray())
        {
            yield return Download.Newest(mod.Details.updates, FileName(mod), (release, wrong) =>
            {
                if (release != null && release.Version > mod.Version) mod.Update = release;
            });
        }
        Looking = false;
    }

    /// <summary>A picture beside the list. The first call starts loading it, later ones give the same object.</summary>
    public Loaded Picture(string path)
    {
        Loaded picture;
        if (pictures.TryGetValue(path, out picture)) return picture;
        pictures[path] = picture = new Loaded();
        StartCoroutine(Download.Get(ListFolder + path, Download.MaxPicture, (data, wrong) =>
        {
            picture.Since = Time.unscaledTime;
            var texture = new Texture2D(2, 2, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp };
            if (wrong == null && texture.LoadImage(data)) picture.Texture = texture;
            else Destroy(texture);
        }));
        return picture;
    }

    /// <summary>What was new in each version. The first call starts loading it, later ones give the same object.</summary>
    /// <param name="project">"owner/project" on GitHub.</param>
    public Changelog Changes(string project)
    {
        Changelog changes;
        // After a failure, opening it again is a new try.
        if (changelogs.TryGetValue(project, out changes) && changes.Problem == null) return changes;
        changelogs[project] = changes = new Changelog();
        StartCoroutine(Download.Get("https://api.github.com/repos/" + project + "/releases?per_page=100", Download.MaxText, (data, wrong) =>
        {
            try
            {
                if (wrong == null) changes.Entries = Changelog.Parse(Encoding.UTF8.GetString(data));
            }
            catch (FormatException)
            {
                wrong = "GitHub gave an answer that can't be read.";
            }
            changes.Problem = wrong == "missing" || wrong == null && changes.Entries.Length == 0 ? "This mod has no changelog yet." : wrong;
        }));
        return changes;
    }

    public static string FileName(Mod mod)
    {
        var name = Path.GetFileName(mod.Path);
        return mod.IsOn ? name : name.Substring(0, name.Length - ".off".Length);
    }

    /// <summary>Loads a file, checks it and installs it. Tells <paramref name="say"/> how it went.</summary>
    /// <param name="guid">Which mod it has to be, or null for any.</param>
    public IEnumerator Fetch(string link, string file, string fingerprint, Mod installed, Action<string> say, string guid = null)
    {
        say("Loading...");
        yield return Download.Get(link, Download.MaxMod, (data, wrong) =>
        {
            if (wrong == null)
            {
                try
                {
                    wrong = Mod.Install(data, file, Paths.PluginPath, installed, fingerprint, Checked.Any(c => c.sha256 == Safety.Fingerprint(data)), guid);
                }
                catch (IOException e)
                {
                    Logger.LogWarning(e.Message);
                    wrong = "The file could not be written. Is the disk full?";
                }
                catch (UnauthorizedAccessException)
                {
                    wrong = "The game's folder can't be changed.";
                }
            }
            Say(wrong == null ? "Installed " + file : "Did not install " + file + ": " + wrong);
            if (wrong != null)
            {
                say(wrong == "missing" ? "The file is not there any more." : wrong);
                return;
            }
            if (installed != null) installed.Replaced = true;
            if (installed != null) installed.Update = null;
            // Read anew, because the new version may say other things about itself. Links already found are kept.
            var before = Mods;
            Mods = Mod.All(Paths.PluginPath);
            foreach (var mod in Mods)
            {
                var same = before.FirstOrDefault(m => m.Guid == mod.Guid);
                if (same == null) continue;
                mod.Update = same.Update;
                mod.WasOn = same.WasOn;
                mod.Replaced = same.Replaced;
            }
            say("Installed. It is there the next time you start the game.");
        });
    }

    // On the map: in line with the game's two icons in the bottom left corner and as big as they are. The picture has a
    // margin, so its place is larger. In parts of a screen 540 high.
    private static Rect Place()
    {
        var one = Screen.height / 540f;
        return new Rect(151 * one, 476 * one, 56 * one, 56 * one);
    }

    /// <summary>Stands in front of the game, so that the click doesn't also reach what is behind the button.</summary>
    public static bool BeforeMap()
    {
        if (!Input.GetMouseButtonDown(0) || !Me.button.Value || !Panel.Map || !Panel.Free()) return true;
        if (!Place().Contains(new Vector2(Input.mousePosition.x, Screen.height - Input.mousePosition.y))) return true;
        Me.OpenMenu();
        return false;
    }

    private void OnGUI()
    {
        if (shared || Event.current.type != EventType.Repaint || !button.Value || !Panel.Visible() || !Panel.Map) return;
        GUI.color = Panel.Light();
        ManagerPanel.Piece(Place());
    }

    // With the characters: a third button between "New" and "Quit". It is a part of the game's row and moves along with it.
    private const string ModsName = "bhl mods";
    private const float Step = 1.35f; // from the middle of one button to the next

    private static Sprite framed;
    private static float freshX, quitX;

    /// <summary>Stands in front of the game's own look at the mouse.</summary>
    public static bool BeforeCharacters(Transform ___newSlot, Camera ___IOCamera, int ___currentPage, int ___editingSlot)
    {
        Arrange(___newSlot, ___IOCamera);
        RaycastHit hit;
        if (!Input.GetMouseButtonDown(0) || ___currentPage != 0 || ___editingSlot != -1 || !Panel.Free()) return true;
        if (!Physics.Raycast(___IOCamera.ScreenPointToRay(Input.mousePosition), out hit, 2000, 1) || hit.transform.name != ModsName) return true;
        Me.OpenMenu();
        return false;
    }

    // Looks each time, because the setting can change while the row is there.
    private static void Arrange(Transform row, Camera view)
    {
        var mods = row.Find(ModsName);
        if ((bool)mods == Me.button.Value) return;
        var fresh = row.Find("new");
        var quit = row.Find("quitbutton");
        if (!fresh || !quit) return;
        if (mods)
        {
            Move(fresh, freshX);
            Move(quit, quitX);
            DestroyImmediate(mods.gameObject);
            return;
        }

        freshX = fresh.position.x;
        quitX = quit.position.x;
        var shape = fresh.GetComponent<Renderer>().bounds;
        // The game looks at this screen from behind, so left is where x is larger.
        var middle = (shape.center.x + quit.GetComponent<Renderer>().bounds.center.x) / 2;
        Move(fresh, freshX + middle + Step - shape.center.x);
        Move(quit, quitX + middle - Step - quit.GetComponent<Renderer>().bounds.center.x);

        if (!framed)
        {
            var picture = ManagerPanel.Load("mods.png");
            framed = Sprite.Create(picture, new Rect(0, 0, picture.width, picture.height), new Vector2(.5f, .5f), picture.width);
        }
        // Not a copy of "Quit", and on a layer the game doesn't ask about: a click on it must never quit.
        mods = new GameObject(ModsName).transform;
        mods.gameObject.AddComponent<SpriteRenderer>().sprite = framed;
        mods.gameObject.AddComponent<BoxCollider>().size = new Vector3(1, 1, .1f);
        mods.rotation = view.transform.rotation;
        mods.localScale = Vector3.one * shape.size.y * .975f; // the bounds are a little larger than the frame one sees
        mods.position = new Vector3(middle, shape.center.y, quit.position.z);
        mods.SetParent(row, true);
    }

    private static void Move(Transform one, float x)
    {
        one.position = new Vector3(x, one.position.y, one.position.z);
    }
}
