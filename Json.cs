using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

/// <summary>
/// A small reader for JSON. Unity's own one leaves out lists of objects when their type comes from a mod.
/// Anything malformed ends in a FormatException.
/// </summary>
public class Json
{
    private const int Deepest = 50; // a file that nests deeper only wants to crash the game

    private readonly string text;
    private int at, depth;

    /// <summary>The values of an object, empty for anything else.</summary>
    private Dictionary<string, object> values = new Dictionary<string, object>();

    private Json(string text)
    {
        this.text = text;
    }

    public static Json Read(string text)
    {
        var reader = new Json(text.TrimStart('\uFEFF'));
        var value = reader.Value();
        reader.Space();
        if (reader.at < reader.text.Length) throw reader.Wrong();
        return value as Json ?? new Json("");
    }

    /// <summary>A text, or null if there is none with this name.</summary>
    public string this[string name]
    {
        get
        {
            object value;
            return values.TryGetValue(name, out value) ? value as string : null;
        }
    }

    /// <summary>The objects in a list, none if there is no list with this name.</summary>
    public Json[] List(string name)
    {
        object value;
        return values.TryGetValue(name, out value) && value is List<object> ? ((List<object>)value).OfType<Json>().ToArray() : new Json[0];
    }

    private FormatException Wrong()
    {
        return new FormatException("Not JSON at character " + at);
    }

    private void Space()
    {
        while (at < text.Length && " \t\r\n".IndexOf(text[at]) >= 0) at++;
    }

    private bool Skip(char expected)
    {
        Space();
        if (at >= text.Length || text[at] != expected) return false;
        at++;
        return true;
    }

    private object Value()
    {
        if (++depth > Deepest) throw Wrong();
        object value;
        if (Skip('{'))
        {
            var found = new Json("");
            if (!Skip('}'))
            {
                do
                {
                    if (!Skip('"')) throw Wrong();
                    var name = Text();
                    if (!Skip(':')) throw Wrong();
                    found.values[name] = Value();
                }
                while (Skip(','));
                if (!Skip('}')) throw Wrong();
            }
            value = found;
        }
        else if (Skip('['))
        {
            var list = new List<object>();
            if (!Skip(']'))
            {
                do list.Add(Value());
                while (Skip(','));
                if (!Skip(']')) throw Wrong();
            }
            value = list;
        }
        else if (Skip('"')) value = Text();
        else
        {
            // Numbers, true, false and null: nobody here asks for them, so they are only stepped over.
            var start = at;
            while (at < text.Length && (char.IsLetterOrDigit(text[at]) || "+-.".IndexOf(text[at]) >= 0)) at++;
            if (at == start) throw Wrong();
            value = null;
        }
        depth--;
        return value;
    }

    private string Text()
    {
        var result = new StringBuilder();
        while (at < text.Length)
        {
            var c = text[at++];
            if (c == '"') return result.ToString();
            if (c == '\\')
            {
                if (at >= text.Length) break;
                c = text[at++];
                var known = "nrtbf".IndexOf(c);
                if (known >= 0) c = "\n\r\t\b\f"[known];
                else if (c == 'u')
                {
                    ushort code;
                    if (at + 4 > text.Length || !ushort.TryParse(text.Substring(at, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out code)) throw Wrong();
                    c = (char)code;
                    at += 4;
                }
            }
            result.Append(c);
        }
        throw Wrong();
    }
}
