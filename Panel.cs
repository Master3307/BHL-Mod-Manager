using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// A window in the style of the game's inventory, drawn with the game's own pictures and font.
/// The game stands still and takes no clicks while one is open. Only one window is open at a time,
/// whichever mod it belongs to. The same as in the library, because the manager has to work without it to install it.
/// </summary>
public abstract class Panel : MonoBehaviour
{
    // Windows of other mods are found by this name, because their classes are strangers to this one.
    private const string Name = "BHL Panel";
    private const float Fade = .12f;

    protected static readonly Color Ink = new Color(.27f, .16f, .07f), Grey = new Color(.6f, .6f, .57f), Red = new Color(1, .25f, .2f);

    private static Panel current;
    private static bool untilRelease;
    private static int closedFrame = -1;

    private static Texture2D wood, paper;
    private static Font font;

    private float previousTime, changed;
    private bool closing;
    private float dragFrom = -1;

    /// <summary>Size of the window. It is 720 high on every screen and as wide as the screen allows.</summary>
    protected float Width { get; private set; }

    protected string Title;

    protected abstract void Draw();

    /// <summary>Keeps the game from reacting to anything while a window is open. Call once per mod.</summary>
    public static void Install(Harmony harmony)
    {
        foreach (var type in new[] { "MotherBrain_Ground", "MotherBrain_Map", "MotherBrain_Merchants", "MotherBrain_FileIO" })
            foreach (var method in new[] { "Update", "LateUpdate" })
            {
                var target = AccessTools.TypeByName(type).GetMethod(method, AccessTools.allDeclared);
                if (target != null) harmony.Patch(target, prefix: new HarmonyMethod(typeof(Panel), nameof(GameMayRun)));
            }
    }

    public static bool GameMayRun()
    {
        // The click that closes the window must not also send the hero walking.
        if (untilRelease && !Input.GetMouseButton(0) && Time.frameCount != closedFrame) untilRelease = false;
        return !current && !untilRelease && Time.frameCount != closedFrame;
    }

    /// <summary>The game's own object of a type, or null.</summary>
    protected static UnityEngine.Object Game(string type)
    {
        return FindObjectOfType(AccessTools.TypeByName(type));
    }

    /// <summary>Whether a character is loaded and nobody else controls it, such as a cutscene.</summary>
    public static bool Playing()
    {
        var ground = Game("MotherBrain_Ground");
        return ground ? !Traverse.Create(ground).Field("autoPilot").GetValue<bool>() && Traverse.Create(ground).Field("DB").Field("health").GetValue<float>() > 0
            : Game("MotherBrain_Map");
    }

    /// <summary>Whether the map is there, and not a level or the list of characters.</summary>
    public static bool Map { get; private set; }

    /// <summary>Whether the bare map or the list of characters is on the screen, without a menu or a window over it.</summary>
    public static bool Free()
    {
        return Visible() && !current;
    }

    /// <summary>Whether the map or the list of characters is on the screen, also behind an open window.</summary>
    public static bool Visible()
    {
        // Asked in every frame, but looking through all objects is slow. A new scene counts at once, so nothing pops up late.
        var now = SceneManager.GetActiveScene();
        if (Time.unscaledTime >= nextLook || now != scene)
        {
            scene = now;
            nextLook = Time.unscaledTime + .3f;
            map = Game("MotherBrain_Map");
            files = Game("MotherBrain_FileIO");
            Map = map;
        }
        if (!map && !files) return false;
        if (!map) return true;
        var brain = Traverse.Create(map);
        return !Game("MotherBrain_Ground") && !new[] { "equipMenuCamera", "optionsCamera" }.Any(c => brain.Field(c).GetValue<Camera>() && brain.Field(c).GetValue<Camera>().enabled);
    }

    /// <summary>
    /// How bright the screen is: 1, or less while the game fades to or from black. What a mod draws is in front of the
    /// game's black, so it has to get darker by itself: multiply GUI.color with this.
    /// </summary>
    /// <param name="brain">The game's MotherBrain_... of the screen. Without it, the one of the map or the list of characters.</param>
    public static Color Light(UnityEngine.Object brain = null)
    {
        if (!brain) brain = map ? map : files;
        var fader = brain ? Traverse.Create(brain).Field("fader").GetValue<Renderer>() : null;
        var light = fader && fader.enabled ? 1 - Mathf.Clamp01(fader.material.color.a) : 1;
        return new Color(light, light, light);
    }

    private static UnityEngine.Object map, files;
    private static float nextLook;
    private static Scene scene;

    /// <summary>Opens a window, or closes it if it is the one that is open.</summary>
    public static void Toggle<T>() where T : Panel
    {
        // In a click on one of our buttons, which has made its sound already.
        if (Event.current == null || Event.current.type != EventType.Used) Sound();
        var wasMine = current is T;
        var open = GameObject.Find(Name);
        if (open) open.SendMessage(nameof(Close));
        if (wasMine) return;

        current = new GameObject(Name).AddComponent<T>();
        current.previousTime = Time.timeScale;
        current.changed = Time.unscaledTime;
        Time.timeScale = .0001f; // what the game's own pause does
    }

    public void Close()
    {
        if (closing) return;
        closing = true;
        name = "closed";
        changed = Time.unscaledTime;
        Time.timeScale = previousTime;
        current = null;
        untilRelease = true;
        closedFrame = Time.frameCount;
        Destroy(gameObject, Fade * Mathf.Max(previousTime, .0001f));
    }

    private void OnDestroy()
    {
        if (current != this) return;
        current = null;
        Time.timeScale = previousTime;
    }

    protected virtual void Update()
    {
        if (closing || !Input.GetKeyDown(KeyCode.Escape)) return;
        Sound();
        Close();
    }

    /// <summary>Finds the game's pictures and font. Needed before drawing anything outside of a window.</summary>
    protected static void Prepare()
    {
        if (!wood) wood = (Texture2D)Resources.Load("DynamicTextures/menu_main_2x");
        if (!paper) paper = (Texture2D)Resources.Load("DynamicTextures/menu_parchment_2x");
        if (!font) font = Resources.FindObjectsOfTypeAll(typeof(Font)).Cast<Font>().FirstOrDefault(f => f.name == "Baar_EquipScreen");
    }

    private void OnGUI()
    {
        Prepare();

        // Mouse clicks still arrive while the window fades out, but no longer do anything.
        if (closing && Event.current.type != EventType.Repaint) return;
        var shown = Mathf.Clamp01((Time.unscaledTime - changed) / Fade);
        if (closing) shown = 1 - shown;
        GUI.depth = -100;
        GUI.color = new Color(1, 1, 1, shown);

        var scale = Mathf.Min(Screen.height / 720f, Screen.width / 960f);
        Width = Mathf.Min(Screen.width / scale - 40, 1200);
        GUI.matrix = Matrix4x4.identity;
        Fill(new Rect(0, 0, Screen.width, Screen.height), new Color(0, 0, 0, .7f));
        GUI.matrix = Matrix4x4.TRS(new Vector3((Screen.width - Width * scale) / 2, (Screen.height - 720 * scale) / 2), Quaternion.identity, Vector3.one * scale);

        Fill(new Rect(10, 40, Width - 20, 490), new Color(.055f, .052f, .045f));
        Art(new Rect(14, 48, Width - 28, 90), paper, 388, 498, 352, 148);
        Write(new Rect(30, 4, Width - 140, 36), Title, 30, Color.white, TextAnchor.MiddleLeft);
        Art(new Rect(4, 44, 16, 484), wood, 984, 12, 33, 1004);
        Art(new Rect(Width - 20, 44, 16, 484), wood, 984, 12, 33, 1004);
        Art(new Rect(0, 38, Width, 18), wood, 6, 6, 780, 36);
        Paper(new Rect(0, 520, Width, 200));
        Draw();

        var close = new Rect(Width - 72, 0, 68, 68);
        Art(close, wood, 816, 8, 148, 148);
        if (Pressed(close)) Close();
        // Nothing behind the window gets the click, not even another mod's drawings.
        if (Event.current.type == EventType.MouseDown) Event.current.Use();
    }

    /// <summary>Whether the pointer is over a place.</summary>
    protected static bool Over(Rect place)
    {
        return place.Contains(Event.current.mousePosition);
    }

    /// <summary>Whether a place was just pressed, with the game's click. Counts on the way down, so fast clicking misses nothing.</summary>
    protected static bool Pressed(Rect place)
    {
        return Pressed(place, "menu");
    }

    private static bool Pressed(Rect place, string sound)
    {
        if (Event.current.type != EventType.MouseDown || Event.current.button != 0 || !Over(place)) return false;
        Event.current.Use();
        Sound(sound);
        return true;
    }

    /// <summary>A button like the game's dark number fields, with its white glow under the pointer.</summary>
    protected static bool Button(Rect place, string text, bool on = false, float size = 22, bool enabled = true)
    {
        Frame(place, wood, on ? 416 : 204, on ? 166 : 200, 206, on ? 108 : 107, 14);
        if (enabled && Over(place)) Glow(place);
        Write(Inset(place, 6), text, size, enabled ? Color.white : Grey, TextAnchor.MiddleCenter);
        return Pressed(place, enabled ? "menu" : "error") && enabled;
    }

    /// <summary>One of the coloured tabs from the top of the game's inventory. The words painted on them are covered.</summary>
    protected static bool Tab(Rect place, string text, int colour, bool open)
    {
        int x = open ? 172 : 420, y = 780 - 85 * colour;
        // Only the plain left end of the tab is used, stretched over the whole width.
        Art(new Rect(place.x, place.y, 10, place.height), wood, x, y, 10, 79);
        Art(new Rect(place.x + 10, place.y, place.width - 20, place.height), wood, x + 10, y, 18, 79);
        Art(new Rect(place.xMax - 10, place.y, 10, place.height), wood, x + 228, y, 10, 79);
        Write(place, text, 22, open ? Color.white : Grey, TextAnchor.MiddleCenter);
        return Pressed(place);
    }

    /// <summary>An item slot. A picture that isn't loaded yet leaves it empty.</summary>
    protected static bool Slot(Rect place, Texture icon)
    {
        Art(place, wood, 476, 866, 156, 155);
        if (icon) GUI.DrawTexture(Inset(place, place.width * .03f), icon);
        if (Over(place)) Glow(place);
        return Pressed(place);
    }

    protected static void Glow(Rect place)
    {
        Frame(new Rect(place.x - 5, place.y - 5, place.width + 10, place.height + 10), wood, 16, 58, 220, 121, 24, 12);
    }

    /// <summary>The parchment at the bottom: the game's hanging one, turned on its side.</summary>
    private static void Paper(Rect place)
    {
        var before = GUI.matrix;
        GUI.matrix = before * Matrix4x4.TRS(new Vector3(place.xMax, place.y), Quaternion.Euler(0, 0, 90), Vector3.one);
        Art(new Rect(0, 0, place.height, place.width), paper, 798, 6, 218, 1010);
        GUI.matrix = before;
    }

    /// <summary>
    /// Shows rows that may not all fit, with the wheel and a bar to drag. Only rows in view are drawn.
    /// </summary>
    /// <param name="scroll">First visible row, kept by the caller.</param>
    protected void Rows(Rect place, int count, float height, ref int scroll, Action<int, Rect> draw)
    {
        var fit = Mathf.FloorToInt(place.height / height);
        var last = Mathf.Max(0, count - fit);
        if (Event.current.type == EventType.ScrollWheel && Over(place))
        {
            // The caller may ask for more than there is to get to the end. From there, the first step has to count too.
            scroll = Mathf.Clamp(scroll, 0, last) + (Event.current.delta.y > 0 ? 1 : -1);
            Event.current.Use();
        }
        if (last > 0)
        {
            var track = new Rect(place.xMax - 26, place.y, 26, fit * height);
            var size = Mathf.Max(40, track.height * fit / count);
            if (Event.current.type == EventType.MouseDown && Over(track)) dragFrom = place.x;
            if (Event.current.rawType == EventType.MouseUp) dragFrom = -1;
            if (dragFrom == place.x && (Event.current.type == EventType.MouseDrag || Event.current.type == EventType.MouseDown))
            {
                scroll = Mathf.RoundToInt((Event.current.mousePosition.y - track.y - size / 2) / (track.height - size) * last);
                Event.current.Use();
            }
            scroll = Mathf.Clamp(scroll, 0, last);
            Fill(new Rect(track.x + 9, track.y, 8, track.height), new Color(0, 0, 0, .6f));
            Art(new Rect(track.x + 5, track.y + (track.height - size) * scroll / last, 16, size), paper, 880, 60, 60, Mathf.Min(900, size * 3));
            place.width -= 32;
        }
        else scroll = 0;
        for (var i = 0; i < fit && scroll + i < count; i++) draw(scroll + i, new Rect(place.x, place.y + i * height, place.width, height));
    }

    /// <summary>
    /// Writes in the game's font. Unity's own text drawing leaves a font of fixed size out as soon as it is
    /// scaled, so the letters are placed one by one here.
    /// </summary>
    protected static void Write(Rect place, string text, float size, Color colour, TextAnchor anchor, bool wrap = false)
    {
        if (Event.current.type != EventType.Repaint || string.IsNullOrEmpty(text) || !font) return;
        var scale = size / font.fontSize;
        // Long names get smaller instead of leaving their field.
        if (!wrap) scale = Mathf.Min(scale, place.width / Mathf.Max(1, Length(text)));
        var lines = wrap ? Wrap(text, place.width / scale) : new List<string> { text };
        var line = font.lineHeight * scale;
        var fit = Mathf.Max(1, Mathf.FloorToInt((place.height + line * .2f) / line));

        int across = (int)anchor % 3, down = (int)anchor / 3;
        var y = place.y + (place.height - line * Mathf.Min(fit, lines.Count)) * down / 2;
        colour *= GUI.color;
        var screen = GUI.matrix;
        font.material.SetPass(0);
        GL.PushMatrix();
        GL.LoadPixelMatrix(0, Screen.width, Screen.height, 0);
        GL.Begin(GL.QUADS);
        GL.Color(colour);
        foreach (var row in lines.Take(fit))
        {
            var x = place.x + (place.width - Length(row) * scale) * across / 2;
            foreach (var letter in row)
            {
                CharacterInfo c;
                if (!Glyph(letter, out c)) continue;
                // Four corners each, because the font's picture holds some letters lying on their side.
                float left = x + c.minX * scale, right = x + c.maxX * scale, top = y + (font.ascent - c.maxY) * scale, bottom = y + (font.ascent - c.minY) * scale;
                Corner(screen, left, bottom, c.uvBottomLeft);
                Corner(screen, left, top, c.uvTopLeft);
                Corner(screen, right, top, c.uvTopRight);
                Corner(screen, right, bottom, c.uvBottomRight);
                x += c.advance * scale;
            }
            y += line;
        }
        GL.End();
        GL.PopMatrix();
    }

    private static void Corner(Matrix4x4 screen, float x, float y, Vector2 inFont)
    {
        GL.TexCoord(inFont);
        GL.Vertex(screen.MultiplyPoint3x4(new Vector3(x, y)));
    }

    // The font only has English letters. Anything else shows as a question mark, so nothing goes missing silently.
    private static bool Glyph(char letter, out CharacterInfo info)
    {
        return font.GetCharacterInfo(letter == '\u2019' ? '\'' : letter, out info) || font.GetCharacterInfo('?', out info);
    }

    private static float Length(string text)
    {
        CharacterInfo c;
        return text.Sum(letter => Glyph(letter, out c) ? c.advance : 0);
    }

    /// <summary>A long text as the lines it takes up at this size, for a list that scrolls.</summary>
    protected static List<string> Lines(string text, float size, float width)
    {
        return font ? Wrap(text, width * font.fontSize / size) : new List<string>();
    }

    /// <summary>How wide a text is at this size.</summary>
    protected static float Long(string text, float size)
    {
        return font ? Length(text) * size / font.fontSize : 0;
    }

    private static List<string> Wrap(string text, float width)
    {
        var lines = new List<string>();
        foreach (var paragraph in text.Replace("\r", "").Split('\n'))
        {
            var row = "";
            foreach (var word in paragraph.Split(' '))
            {
                var longer = row == "" ? word : row + " " + word;
                // A word that is wider than a whole line, such as an address, is cut.
                if (Length(word) > width)
                {
                    foreach (var letter in row == "" ? word : " " + word)
                    {
                        if (row != "" && Length(row + letter) > width)
                        {
                            lines.Add(row);
                            row = "";
                        }
                        row += letter;
                    }
                    continue;
                }
                if (row != "" && Length(longer) > width)
                {
                    lines.Add(row);
                    row = word;
                }
                else row = longer;
            }
            lines.Add(row);
        }
        return lines;
    }

    /// <summary>Draws a part of a picture, given in its own pixels from the top left.</summary>
    protected static void Art(Rect place, Texture2D sheet, float x, float y, float w, float h)
    {
        if (!sheet || Event.current.type != EventType.Repaint) return;
        GUI.DrawTextureWithTexCoords(place, sheet, new Rect(x / 1024, 1 - (y + h) / 1024, w / 1024, h / 1024));
    }

    // Draws a frame of any size without stretching its corners.
    private static void Frame(Rect place, Texture2D sheet, float x, float y, float w, float h, float edge, float corner = 7)
    {
        float[] px = { place.x, place.x + corner, place.xMax - corner, place.xMax }, py = { place.y, place.y + corner, place.yMax - corner, place.yMax };
        float[] sx = { x, x + edge, x + w - edge, x + w }, sy = { y, y + edge, y + h - edge, y + h };
        for (var i = 0; i < 3; i++)
            for (var j = 0; j < 3; j++)
                Art(Rect.MinMaxRect(px[i], py[j], px[i + 1], py[j + 1]), sheet, sx[i], sy[j], sx[i + 1] - sx[i], sy[j + 1] - sy[j]);
    }

    protected static void Fill(Rect place, Color colour)
    {
        var before = GUI.color;
        GUI.color = colour * before;
        GUI.DrawTexture(place, Texture2D.whiteTexture);
        GUI.color = before;
    }

    protected static Rect Inset(Rect place, float by)
    {
        return new Rect(place.x + by, place.y + by, place.width - 2 * by, place.height - 2 * by);
    }

    /// <summary>The click of the game's own menus.</summary>
    protected static void Sound()
    {
        Sound("menu");
    }

    /// <summary>
    /// A sound of the game's own menus: "menu" for a click, "equip" for putting something on, "sell" for buying and
    /// selling, "error" for what isn't possible. Windows make the clicks by themselves.
    /// </summary>
    protected static void Sound(string name)
    {
        // The list of characters only has its click.
        var list = Game("MotherBrain_FileIO");
        if (list)
        {
            Traverse.Create(list).Field("selectSound").GetValue<AudioSource>().Play();
            return;
        }
        // The game's inventory has the sounds, and is there on the map and in every level.
        var inventory = Game("MotherBrain_Map");
        if (!inventory) return;
        var clip = Traverse.Create(inventory).Field(name + "Sound").GetValue<AudioClip>();
        if (clip) Traverse.Create(inventory).Method("PlaySound", clip, 1f, 1f).GetValue();
    }
}
