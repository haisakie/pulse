using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using Pulse.Pages;

namespace Pulse.Ui;

/// <summary>
/// The controller drawings in <see cref="PadArt"/>, read once into frozen shapes and paints, for code that draws them
/// straight onto a DrawingContext (the clips' input overlay). The Controller page reads the same data.
/// </summary>
public static class PadArtModel
{
    /// <summary>One piece: a shape (filled and/or outlined) or a word.</summary>
    public sealed record Item(Geometry Geo, Brush Fill, Pen Stroke, double Opacity, bool Glow, bool Icon, string Trig,
        string Text, Point At, double Size, Brush Ink);

    /// <summary>One button: its shape and paint, where its middle is, and what's drawn on it.</summary>
    public sealed record Spot(string Name, Geometry Geo, Brush Fill, Pen Stroke, Point Middle, IReadOnlyList<Item> Extra);

    public sealed record Layout(string Key, double Width, double Height, Brush Background, IReadOnlyList<Item> Art, IReadOnlyDictionary<string, Spot> Spots);

    static readonly object Gate = new();
    static Dictionary<string, Layout> _layouts;
    static JsonElement _root;
    static readonly Dictionary<string, Brush> Brushes = new();

    /// <summary>"ps5" or "xbox" (anything else: the PS5).</summary>
    public static Layout Get(string key)
    {
        lock (Gate)
        {
            _layouts ??= Load();
            return _layouts.TryGetValue(key, out var l) ? l : _layouts["ps5"];
        }
    }

    static Dictionary<string, Layout> Load()
    {
        _root = JsonDocument.Parse(PadArt.Json).RootElement.Clone();
        double w = _root.GetProperty("w").GetDouble(), h = _root.GetProperty("h").GetDouble();
        var bg = Str(_root, "bg") is { } b ? Paint(b) : null;
        var all = new Dictionary<string, Layout>();
        foreach (var l in _root.GetProperty("layouts").EnumerateArray())
        {
            var art = l.GetProperty("art").EnumerateArray().Select(ItemOf).Where(i => i != null).ToList();
            var spots = new Dictionary<string, Spot>();
            foreach (var s in l.GetProperty("spots").EnumerateObject())
            {
                var v = s.Value;
                var geo = Freeze(Geometry.Parse(Str(v, "d")));
                var extra = v.TryGetProperty("extra", out var ex) ? ex.EnumerateArray().Select(ItemOf).Where(i => i != null).ToList() : new List<Item>();
                spots[s.Name] = new Spot(s.Name, geo, Paint(Str(v, "f")), PenOf(Str(v, "edge") == "none" ? null : Str(v, "st") ?? Str(_root, "edge"), Num(v, "sw", 1.2)),
                    new Point(Num(v, "lx", 0), Num(v, "ly", 0)), extra);
            }
            all[l.GetProperty("key").GetString()] = new Layout(l.GetProperty("key").GetString(), w, h, bg, art, spots);
        }
        return all;
    }

    static Item ItemOf(JsonElement a)
    {
        if (a.TryGetProperty("t", out var t))
            return new Item(null, null, null, Num(a, "o", 1), false, Flag(a, "icon"), null, t.GetString(),
                new Point(Num(a, "x", 0), Num(a, "y", 0)), Num(a, "size", 12), Paint(Str(a, "ink")));
        Geometry geo;
        Brush fill = null;
        Pen stroke;
        if (a.TryGetProperty("line", out var ln))
        {
            geo = new LineGeometry(new Point(ln[0].GetDouble(), ln[1].GetDouble()), new Point(ln[2].GetDouble(), ln[3].GetDouble()));
            stroke = PenOf(Str(a, "f"), Num(a, "sw", 1), round: true);
        }
        else
        {
            if (Str(a, "d") is not { } d) return null;
            geo = Geometry.Parse(d);
            fill = Paint(Str(a, "f"));
            stroke = PenOf(Str(a, "st"), Num(a, "sw", 1));
        }
        return new Item(Freeze(geo), fill, stroke, Num(a, "o", 1), Str(a, "fx") == "glow", Flag(a, "icon"), Str(a, "trig"), null, default, 0, null);
    }

    static Geometry Freeze(Geometry g) { g.Freeze(); return g; }
    static string Str(JsonElement e, string n) => e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
    static double Num(JsonElement e, string n, double f) => e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : f;
    static bool Flag(JsonElement e, string n) => e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.True;

    static Pen PenOf(string paint, double width, bool round = false)
    {
        if (Paint(paint) is not { } b) return null;
        var p = new Pen(b, width);
        if (round) { p.StartLineCap = PenLineCap.Round; p.EndLineCap = PenLineCap.Round; }
        p.Freeze();
        return p;
    }

    /// <summary>"#RRGGBB", "#RRGGBBAA" (the web's order), "g:name" for one of the art's gradients, or "light" (Vanta violet).</summary>
    public static Brush Paint(string v)
    {
        if (string.IsNullOrEmpty(v)) return null;
        lock (Brushes)
        {
            if (Brushes.TryGetValue(v, out var cached)) return cached;
            Brush b;
            if (v == "light") b = new SolidColorBrush(Color.FromRgb(0x8b, 0x6c, 0xff));
            else if (v == "lightCore") b = new SolidColorBrush(Color.FromRgb(0xc5, 0xb5, 0xff));
            else if (v.StartsWith("g:"))
            {
                var g = _root.GetProperty("g").GetProperty(v[2..]);
                GradientBrush gb = g.GetProperty("k").GetString() == "l"
                    ? new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) }
                    : new RadialGradientBrush
                    {
                        Center = new Point(g.GetProperty("cx").GetDouble(), g.GetProperty("cy").GetDouble()),
                        GradientOrigin = new Point(g.GetProperty("cx").GetDouble(), g.GetProperty("cy").GetDouble()),
                        RadiusX = g.GetProperty("r").GetDouble(), RadiusY = g.GetProperty("r").GetDouble(),
                    };
                foreach (var s in g.GetProperty("s").EnumerateArray()) gb.GradientStops.Add(new GradientStop(Hex(s[1].GetString()), s[0].GetDouble()));
                b = gb;
            }
            else b = new SolidColorBrush(Hex(v));
            b.Freeze();
            return Brushes[v] = b;
        }
    }

    public static Color Hex(string h)
    {
        uint v = Convert.ToUInt32(h[1..], 16);
        return h.Length == 9 ? Color.FromArgb((byte)v, (byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8)) : Color.FromRgb((byte)(v >> 16), (byte)(v >> 8), (byte)v);
    }
}
