using System.Text;
using System.Globalization;
using System.Text.Json;
using System.Xml.Linq;
using static G64Mcp.GdfxDoc;

namespace G64Mcp;

/// <summary>
/// MTT GraphWorX component library. Patterns = the user-tested standards from GENESIS64_GraphWorX_Workbench_skill.md
/// (COMMAND vs NORMAL buttons, 9-colour palette, 0-9 machine status colours, glass lamps, cards, value/entry boxes).
/// </summary>
public sealed class Components
{
    public sealed record Palette(string Normal, string Hover, string Text, string Pressed);

    public static readonly Dictionary<string, Palette> Palettes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["AMBER"] = new("#FFB45309", "#FF78350F", "#FFFCD34D", "#FF451A03"),   // MANUAL
        ["GREEN"] = new("#FF15803D", "#FF14532D", "#FF86EFAC", "#FF052E16"),   // AUTO / START / RUN
        ["RED"] = new("#FFB91C1C", "#FF7F1D1D", "#FFFCA5A5", "#FF450A0A"),     // STOP / TRIP
        ["BLUE"] = new("#FF1D4ED8", "#FF1E3A8A", "#FF93C5FD", "#FF172554"),    // NAV / POPUP
        ["SLATE"] = new("#FF475569", "#FF1E293B", "#FFCBD5E1", "#FF0F172A"),   // RESET / CLOSE
        ["TEAL"] = new("#FF0F766E", "#FF134E4A", "#FF5EEAD4", "#FF042F2E"),    // OPEN VALVE / ON
        ["ORANGE"] = new("#FFC2410C", "#FF7C2D12", "#FFFDBA74", "#FF431407"),  // ACK / WARNING
        ["PURPLE"] = new("#FF7E22CE", "#FF581C87", "#FFD8B4FE", "#FF3B0764"),  // MAINT
        ["CYAN"] = new("#FF0E7490", "#FF164E63", "#FF67E8F9", "#FF083344"),    // TREND / INFO
    };

    public sealed record State(int V, string Text, string Lamp, string Badge, string BadgeText, string? FlashDim = null, string? BadgeDim = null);

    /// <summary>Default machine states (RUN green / STOP red). some projects use RUN red / STOP green — pass "states" to override.</summary>
    public static readonly State[] DefaultStates =
    {
        new(0, "NO SIGNAL", "#FF9CA3AF", "#FF475569", "#FFFFFFFF"),
        new(1, "RUN", "#FF00E600", "#FF15803D", "#FFFFFFFF"),
        new(2, "STOP", "#FFE60000", "#FFB91C1C", "#FFFFFFFF"),
        new(3, "ALARM", "#FFFFFF00", "#FFFFFF00", "#FF000000", "#FF808000", "#FF808000"),
        new(4, "TRIP", "#FFFF00FF", "#FFA21CAF", "#FFFFFFFF", "#FF800080", "#FF800080"),
        new(5, "MANUAL", "#FFF59E0B", "#FFB45309", "#FFFFFFFF"),
        new(6, "AUTO", "#FF3B82F6", "#FF1D4ED8", "#FFFFFFFF"),
        new(7, "STANDBY", "#FF22D3EE", "#FF0E7490", "#FFFFFFFF"),
        new(8, "MAINT", "#FFA855F7", "#FF7E22CE", "#FFFFFFFF"),
        new(9, "COMM FAIL", "#FFFFFFFF", "#FF1F2937", "#FFFFFFFF"),
    };

    // design tokens (skill: Components standard)
    const string Font = "Segoe UI";
    const string CardFill = "#FFF8FAFC", CardBorder = "#FF94A3B8", TitleBar = "#FF1F2937", Muted = "#FF64748B";
    const string ValueBox = "#FF262626", ValueText = "#FF00D4FF", Zebra = "#FFEEF2F7", EntryBorder = "#FF2563EB";

    readonly GdfxDoc _doc;
    readonly HashSet<string> _names;
    readonly string _hoverTag;
    int _hoverN;
    public List<string> Notes { get; } = new();

    public Components(GdfxDoc doc)
    {
        _doc = doc;
        _names = doc.Names();
        var page = SafeName(System.IO.Path.GetFileNameWithoutExtension(doc.Path)).ToUpperInvariant();
        _hoverTag = $"localsim::{page}_HOVER:Int64";
        // continue numbering after existing hover ids on this tag
        _hoverN = doc.Root.Descendants()
            .Where(e => e.Name.LocalName == "GwxPick" && (string?)e.Attribute("DataSource") == _hoverTag)
            .SelectMany(e => e.Descendants().Where(c => c.Name.LocalName == "WriteValueCommand"))
            .Select(c => int.TryParse((string?)c.Attribute("OnMouseEnterValue"), out var n) ? n : 0)
            .DefaultIfEmpty(0).Max();
    }

    // ---------------- entry ----------------
    public IEnumerable<XElement> Build(JsonElement s, double ox = 0, double oy = 0)
    {
        var type = Str(s, "type")?.ToLowerInvariant() ?? throw new ArgumentException("component needs \"type\"");
        return type switch
        {
            "rect" => new[] { RectC(s, ox, oy) },
            "ellipse" => new[] { EllipseC(s, ox, oy) },
            "line" => new[] { LineC(s, ox, oy) },
            "text" => new[] { TextC(s, ox, oy) },
            "value" => new[] { ValueC(s, ox, oy) },
            "button" => new[] { ButtonC(s, ox, oy) },
            "lamp" => new[] { LampC(s, ox, oy) },
            "status" => new[] { StatusC(s, ox, oy) },
            "bar" => new[] { BarC(s, ox, oy) },
            "clock" => new[] { ClockC(s, ox, oy) },
            "card" => new[] { CardC(s, ox, oy) },
            "group" => new[] { GroupC(s, ox, oy) },
            "nav" => NavC(s, ox, oy),
            "table" => new[] { TableC(s, ox, oy) },
            "trend" => TrendC(s, ox, oy),
            "alarms" => AlarmsC(s, ox, oy),
            "dbgrid" => DbGridC(s, ox, oy),
            "dbchart" => DbChartC(s, ox, oy),
            "xaml" => Xaml(Str(s, "xaml") ?? throw new ArgumentException("xaml component needs \"xaml\"")),
            _ => throw new ArgumentException($"Unknown component type '{type}'. Use gdfx_components to list them."),
        };
    }

    // ---------------- primitives ----------------
    XElement RectC(JsonElement s, double ox, double oy)
    {
        var r = Rect(Num(s, "w", 100), Num(s, "h", 40), Str(s, "fill") ?? "#FFE2E8F0", Str(s, "stroke"), Num(s, "strokeWidth", 1), Num(s, "radius", 0));
        Place(r, s, ox, oy); NameIt(r, s, "Rect");
        return r;
    }

    XElement EllipseC(JsonElement s, double ox, double oy)
    {
        var e = new XElement(Wpf + "Ellipse", A("Width", Num(s, "w", 40)), A("Height", Num(s, "h", Num(s, "w", 40))), A("Fill", Str(s, "fill") ?? "#FF9CA3AF"));
        if (Str(s, "stroke") is { } st) { e.Add(A("Stroke", st), A("StrokeThickness", Num(s, "strokeWidth", 1))); }
        Place(e, s, ox, oy); NameIt(e, s, "Ellipse");
        return e;
    }

    XElement LineC(JsonElement s, double ox, double oy)
    {
        var l = new XElement(Wpf + "Line", A("X1", Num(s, "x1", 0) + ox), A("Y1", Num(s, "y1", 0) + oy), A("X2", Num(s, "x2", 100) + ox), A("Y2", Num(s, "y2", 0) + oy),
            A("Stroke", Str(s, "stroke") ?? "#FF94A3B8"), A("StrokeThickness", Num(s, "width", 1)));
        NameIt(l, s, "Line");
        return l;
    }

    XElement TextC(JsonElement s, double ox, double oy)
    {
        var t = Text(Str(s, "text") ?? "", Num(s, "size", 14), Str(s, "color") ?? "#FF1F2937", Bool(s, "bold"), Str(s, "font"));
        if (Has(s, "w")) { t.Add(A("Width", Num(s, "w", 100))); t.Add(A("TextAlignment", Cap(Str(s, "align") ?? "Left"))); }
        if (Bool(s, "wrap")) t.Add(A("TextWrapping", "Wrap"));
        Place(t, s, ox, oy); NameIt(t, s, "Text");
        return t;
    }

    // ---------------- value / entry ----------------
    XElement ValueC(JsonElement s, double ox, double oy)
    {
        var src = Req(s, "source");
        double w = Num(s, "w", 140), h = Num(s, "h", 36), fs = Num(s, "size", 18);
        bool entry = Bool(s, "entry");
        var style = (Str(s, "style") ?? (entry ? "entry" : "box")).ToLowerInvariant();
        var g = Group(s, ox, oy, entry ? "Entry" : "Value", w, h);
        var pp = new XElement(Gwx + "GwxProcessPoint", A("AnimationMode", "Analog"), A("DataSource", src));
        if (Has(s, "decimals")) pp.Add(A("DecimalPlaces", Num(s, "decimals", 1)));
        if (Str(s, "unit") is { } u) { pp.Add(A("PostfixLabel", " " + u), A("PostfixSeparator", "")); }
        if (Bool(s, "digitGrouping")) pp.Add(A("DigitGrouping", "True"));
        if (entry) { pp.Add(A("Control", "True"), A("DataEntryLostFocusWritesValue", "True")); }

        string fg;
        if (style == "entry")
        {
            // white box + blue rounded frame ~6 px bigger on every side = editable (skill: Form standard)
            g.Add(Rect(w, h, "#FFFFFFFF", EntryBorder, 1.5, 8));
            fg = "#FF111827";
        }
        else if (style == "plain") fg = Str(s, "color") ?? "#FF111827";
        else { g.Add(Rect(w, h, ValueBox, null, 0, 4)); fg = ValueText; }
        var lbl = new XElement(Wpf + "Label", A("Width", w), A("Height", h), A("Padding", "8,0,8,0"),
            A("HorizontalContentAlignment", Cap(Str(s, "align") ?? "Right")), A("VerticalContentAlignment", "Center"),
            A("Foreground", Str(s, "color") ?? fg), A("FontFamily", Font), A("FontSize", fs), A("FontWeight", "Bold"));
        Dyn(lbl, pp);
        lbl.Add(new XElement(Wpf + "TextBlock", A("Text", "*.?")));
        g.Add(lbl);
        return g;
    }

    // ---------------- buttons ----------------
    XElement ButtonC(JsonElement s, double ox, double oy)
    {
        double w = Num(s, "w", 140), h = Num(s, "h", 44), fs = Num(s, "size", 15);
        var label = Str(s, "label") ?? "BUTTON";
        var action = s.TryGetProperty("action", out var a) ? a : throw new ArgumentException($"button '{label}' needs an \"action\"");
        bool isWrite = action.ValueKind == JsonValueKind.Object && (Has(action, "write") || Has(action, "toggle") || Has(action, "set"));
        var style = (Str(s, "style") ?? (isWrite ? "command" : "normal")).ToLowerInvariant();
        var pal = Palettes.TryGetValue(Str(s, "palette") ?? (isWrite ? "GREEN" : "BLUE"), out var p) ? p
            : throw new ArgumentException("palette must be one of " + string.Join(", ", Palettes.Keys));
        int n = ++_hoverN;
        var g = Group(s, ox, oy, "Btn", w, h);
        g.Add(A("Cursor", "Hand"));
        var confirm = Str(s, "confirm") ?? (style == "command" && isWrite ? $"{label}?" : null);
        var actionPick = ActionPick(action, confirm, Str(s, "confirmTitle") ?? "Confirm");

        if (style == "normal")
        {
            var hoverPick = Pick(new XElement(GwxCmd + "WriteValueCommand", A("OnMouseEnterValue", n), A("OnMouseLeaveValue", 0)),
                ("ExecuteOnMouseEnter", "True"), ("ExecuteOnMouseLeave", "True"), ("DataSource", _hoverTag));
            Dyn(g, actionPick, hoverPick, HoverColor("Fill", pal.Hover, n), HoverColor("Foreground", pal.Text, n));
            g.Add(Rect(w, h, pal.Normal, null, 0, 6));
            g.Add(BtnLabel(label, w, h, fs, "#FFFFFFFF"));
            return g;
        }
        if (style != "command") throw new ArgumentException("button style must be 'command' or 'normal'");

        int pressed = n + 1000;
        var statePick = Pick(new XElement(GwxCmd + "WriteValueCommand", A("OnDownValue", pressed), A("OnUpValue", n), A("OnMouseEnterValue", n), A("OnMouseLeaveValue", 0)),
            ("ExecuteOnDown", "True"), ("ExecuteOnUp", "True"), ("ExecuteOnMouseEnter", "True"), ("ExecuteOnMouseLeave", "True"), ("DataSource", _hoverTag));
        Dyn(g, actionPick, statePick);

        // normal set: shadow + face with hover colours, hidden while pressed
        var up = new XElement(Wpf + "Canvas", A("Name", Unique(g.Attribute("Name")!.Value + "_Up")), A("Width", w), A("Height", h), A(Gwx + "GwxProperties.IsGroup", "True"));
        up.Add(Shadow(5, 12.5));
        Dyn(up, Hide(pressed, "EqualLowLimit"));
        var face = new XElement(Wpf + "Canvas", A("Name", Unique(g.Attribute("Name")!.Value + "_Face")), A("Width", w), A("Height", h), A(Gwx + "GwxProperties.IsGroup", "True"));
        Dyn(face, HoverColor("Fill", pal.Hover, n), HoverColor("Foreground", pal.Text, n));
        face.Add(Rect(w, h, pal.Normal, null, 0, 6), BtnLabel(label, w, h, fs, "#FFFFFFFF"));
        up.Add(face);
        // pressed set: moved 2 px towards the shadow, small shadow, shown only while pressed
        var down = new XElement(Wpf + "Canvas", A("Name", Unique(g.Attribute("Name")!.Value + "_Down")), A("Canvas.Left", 2), A("Canvas.Top", 2),
            A("Width", w), A("Height", h), A("Visibility", "Collapsed"), A(Gwx + "GwxProperties.IsGroup", "True"));
        down.Add(Shadow(1, 4));
        var hd = Hide(pressed, "NotEqualLowLimit"); hd.Add(A("ExplicitShow", "True"));
        Dyn(down, hd);
        down.Add(Rect(w, h, pal.Pressed, null, 0, 6), BtnLabel(label, w, h, fs, pal.Text));
        g.Add(up, down);
        return g;
    }

    XElement ActionPick(JsonElement a, string? confirm, string title)
    {
        XElement cmd; string? ds = null;
        if (a.ValueKind == JsonValueKind.String) a = JsonDocument.Parse($"{{\"nav\":{JsonSerializer.Serialize(a.GetString())}}}").RootElement;
        if (Str(a, "nav") is { } nav)
        {
            cmd = new XElement(GwxCmd + "LoadDisplayCommand", A("FileName", nav));
            if (Str(a, "target") is { } t) cmd.Add(A("TargetType", "AllWindowTypes"), A("TargetName", t));
            if (Str(a, "aliases") is { } al) cmd.Add(A("GlobalAliases", al));
        }
        else if (Str(a, "popup") is { } pop)
        {
            cmd = new XElement(GwxCmd + "LoadDisplayCommand", A("FileName", pop), A("TargetType", "DisplayOwnedPopup"));
            if (Str(a, "aliases") is { } al) cmd.Add(A("GlobalAliases", al));
            if (Str(a, "targetName") is { } tn) cmd.Add(A("TargetName", tn));
            var wp = new XElement(Gwx + "GwxWindowProperties", A("StartLocation", "CenterScreen"), A("SpecifyWindowStyle", "True"), A("MaximizeBox", "False"), A("MinimizeBox", "False"), A("Resizable", "False"),
                // operator popup: no GraphWorX menu / address bar / status bar (as in real project popups); title bar + close stay
                A("MenuVisible", "False"), A("NavigationBarVisible", "False"), A("StatusBarVisible", "False"), A("ShowContextMenu", "False"));
            if (Has(a, "w") || Has(a, "h")) wp.Add(A("SpecifyWindowSize", "True"));
            if (Has(a, "w")) wp.Add(A("Width", Num(a, "w", 400) + 16));
            if (Has(a, "h")) wp.Add(A("Height", Num(a, "h", 300) + 39));
            if (Str(a, "title") is { } ti) wp.Add(A("Text", ti));
            cmd.Add(new XElement(GwxCmd + "LoadDisplayCommand.WindowProperties", wp));
        }
        else if (Str(a, "write") is { } wtag)
        {
            ds = wtag;
            cmd = new XElement(GwxCmd + "WriteValueCommand", A("OnUpValue", Str(a, "value") ?? "1"));
        }
        else if (Str(a, "toggle") is { } ttag)
        {
            ds = ttag;
            var vals = a.TryGetProperty("values", out var v) && v.ValueKind == JsonValueKind.Array ? v.EnumerateArray().Select(x => x.ToString()).ToArray() : new[] { "1", "0" };
            cmd = new XElement(GwxCmd + "ToggleValueCommand", new XElement(GwxCmd + "ToggleValueCommand.Values", vals.Select(x => new XElement(Sys + "String", x))));
        }
        else if (Str(a, "set") is { } stag)
        {
            cmd = Commanding(new XElement(Icc + "SetValueCommandData", A("PointName", stag), A("ValueType", Str(a, "valueType") ?? "String"), A("Value", Str(a, "value") ?? ""), A("Target", "*")));
        }
        else if (Str(a, "alias") is { } ga)
            cmd = Commanding(new XElement(Icc + "SetGlobalAliasCommandData", A("GlobalAliases", ga), A("Target", "*")));
        else if (Has(a, "close")) cmd = new XElement(GwxCmd + "CloseWindowCommand");
        else if (Has(a, "back")) cmd = new XElement(GwxCmd + "HistoryBackCommand");
        else if (Has(a, "login")) cmd = new XElement(GwxCmd + "LoginLogoutCommand");
        else throw new ArgumentException("action must have one of: nav, popup, write, toggle, set, alias, close, back, login");

        var attrs = new List<(string, string)> { ("ExecuteOnUp", "True") };
        if (ds != null) attrs.Add(("DataSource", ds));
        var pick = Pick(cmd, attrs.ToArray());
        if (confirm != null)
        {
            pick.Add(A("Confirm", "True"), A("UseCustomConfirmMessage", "True"));
            pick.Add(new XElement(Gwx + "GwxPick.CustomConfirmMessage",
                new XElement(Gwx + "GwxCustomConfirmMessage", A("Buttons", "OKCancel"), A("Caption", title), A("Text", confirm))));
        }
        return pick;
    }

    static XElement Commanding(XElement data) =>
        new(GwxCmd + "IcoCommandingCommand", new XElement(GwxCmd + "IcoCommandingCommand.Command", data));

    IEnumerable<XElement> NavC(JsonElement s, double ox, double oy)
    {
        double x = Num(s, "x", 0), y = Num(s, "y", 0), w = Num(s, "w", 160), h = Num(s, "h", 44), gap = Num(s, "gap", 8);
        bool vertical = (Str(s, "orientation") ?? "horizontal").StartsWith("v", StringComparison.OrdinalIgnoreCase);
        var list = new List<XElement>();
        foreach (var it in s.GetProperty("items").EnumerateArray())
        {
            var spec = new Dictionary<string, object?>
            {
                ["type"] = "button", ["style"] = "normal", ["x"] = x, ["y"] = y, ["w"] = w, ["h"] = h,
                ["label"] = Str(it, "label"), ["palette"] = Str(it, "palette") ?? Str(s, "palette") ?? "BLUE",
                ["name"] = Str(it, "name") ?? "Nav_" + Str(it, "label"), ["size"] = Num(s, "size", 15),
                ["action"] = new Dictionary<string, object?> { ["nav"] = Str(it, "file"), ["target"] = Str(it, "target") ?? Str(s, "target") }
                    .Where(k => k.Value != null).ToDictionary(k => k.Key, k => k.Value),
            };
            list.Add(ButtonC(JsonSerializer.SerializeToElement(spec), ox, oy));
            if (vertical) y += h + gap; else x += w + gap;
        }
        return list;
    }

    // ---------------- lamp / status ----------------
    XElement LampC(JsonElement s, double ox, double oy)
    {
        var src = Req(s, "source");
        double d = Num(s, "size", 24);
        var g = Group(s, ox, oy, "Lamp", d, d);
        var lamp = new XElement(Wpf + "Ellipse", A("Width", d), A("Height", d), A("Stroke", "#FF000000"), A("StrokeThickness", 1.5));
        var mode = (Str(s, "mode") ?? "bool").ToLowerInvariant();
        var dyn = new List<XElement>();
        if (mode == "state")
        {
            var states = States(s);
            lamp.Add(A("Fill", states.FirstOrDefault(x => x.V == 0)?.Lamp ?? "#FF9CA3AF"));
            foreach (var st in states.Where(x => x.V != 0))
            {
                if (st.FlashDim != null)
                {
                    dyn.Add(ColorEq("Fill", st.FlashDim, src, st.V));
                    var f = ColorEq("Fill", st.Lamp, src, st.V); f.Add(A("PeriodicToggleRate", 500)); dyn.Add(f);
                }
                else dyn.Add(ColorEq("Fill", st.Lamp, src, st.V));
            }
        }
        else
        {
            lamp.Add(A("Fill", Str(s, "off") ?? "#FF9CA3AF"));
            var on = Str(s, "on") ?? "#FF00E600";
            if (Bool(s, "flash"))
            {
                dyn.Add(Color("Fill", Str(s, "dim") ?? "#FF808000", src, "NotEqualZero"));
                var f = Color("Fill", on, src, "NotEqualZero"); f.Add(A("PeriodicToggleRate", 500)); dyn.Add(f);
            }
            else dyn.Add(Color("Fill", on, src, "NotEqualZero"));
        }
        Dyn(lamp, dyn.ToArray());
        g.Add(lamp, Glass(d));
        return g;
    }

    XElement StatusC(JsonElement s, double ox, double oy)
    {
        var src = Req(s, "source");
        double w = Num(s, "w", 120), h = Num(s, "h", 28), fs = Num(s, "size", 13);
        var states = States(s);
        var g = Group(s, ox, oy, "Status", w, h);
        var rect = Rect(w, h, states.FirstOrDefault(x => x.V == 0)?.Badge ?? "#FF475569", null, 0, h / 2);
        var rd = new List<XElement>();
        foreach (var st in states.Where(x => x.V != 0))
        {
            if (st.BadgeDim != null)
            {
                rd.Add(ColorEq("Fill", st.BadgeDim, src, st.V));
                var f = ColorEq("Fill", st.Badge, src, st.V); f.Add(A("PeriodicToggleRate", 500)); rd.Add(f);
            }
            else rd.Add(ColorEq("Fill", st.Badge, src, st.V));
        }
        Dyn(rect, rd.ToArray());
        var expr = "x=CASE {{" + src + "}} " + string.Concat(states.Select(st => $"WHEN {st.V} THEN \"{st.Text}\" ")) + "ELSE \"?\" END";
        var lbl = new XElement(Wpf + "Label", A("Width", w), A("Height", h), A("Padding", "0"), A("HorizontalContentAlignment", "Center"), A("VerticalContentAlignment", "Center"),
            A("Foreground", states.FirstOrDefault(x => x.V == 0)?.BadgeText ?? "#FFFFFFFF"), A("FontFamily", Font), A("FontSize", fs), A("FontWeight", "Bold"));
        var ld = new List<XElement> { new XElement(Gwx + "GwxProcessPoint", A("AnimationMode", "Analog"), A("DataSource", expr)) };
        var def = states.FirstOrDefault(x => x.V == 0)?.BadgeText ?? "#FFFFFFFF";
        foreach (var st in states.Where(x => x.V != 0 && x.BadgeText != def)) ld.Add(ColorEq("Foreground", st.BadgeText, src, st.V));
        Dyn(lbl, ld.ToArray());
        lbl.Add(new XElement(Wpf + "TextBlock", A("Text", "*.?")));
        g.Add(rect, lbl);
        return g;
    }

    List<State> States(JsonElement s)
    {
        if (!s.TryGetProperty("states", out var arr) || arr.ValueKind != JsonValueKind.Array) return DefaultStates.ToList();
        return arr.EnumerateArray().Select(x => new State((int)Num(x, "v", 0), Str(x, "text") ?? "", Str(x, "lamp") ?? Str(x, "color") ?? "#FF9CA3AF",
            Str(x, "badge") ?? Str(x, "color") ?? "#FF475569", Str(x, "badgeText") ?? "#FFFFFFFF", Str(x, "flashDim"), Str(x, "badgeDim"))).ToList();
    }

    // ---------------- bar ----------------
    XElement BarC(JsonElement s, double ox, double oy)
    {
        var src = Req(s, "source");
        bool vertical = !(Str(s, "orientation") ?? "vertical").StartsWith("h", StringComparison.OrdinalIgnoreCase);
        double w = Num(s, "w", vertical ? 40 : 200), h = Num(s, "h", vertical ? 200 : 20);
        var g = Group(s, ox, oy, "Bar", w, h);
        g.Add(Rect(w, h, Str(s, "back") ?? "#FFE2E8F0", Str(s, "stroke") ?? "#FF94A3B8", 1, Num(s, "radius", 3)));
        var fill = Rect(w, h, Str(s, "fill") ?? "#FF0EA5E9", null, 0, Num(s, "radius", 3));
        var size = new XElement(Gwx + "GwxSize", A("AnimationMode", "Analog"), A("DataSource", src),
            A("LowLimitSource", Str(s, "min") ?? "0"), A("HighLimitSource", Str(s, "max") ?? "100"), A("StartPercent", 0), A("EndPercent", 1));
        if (vertical) size.Add(A("SizeVertical", "True"), A("VerticalAnchor", 1)); else size.Add(A("SizeHorizontal", "True"), A("HorizontalAnchor", 0));
        Dyn(fill, size);
        g.Add(fill);
        return g;
    }

    XElement ClockC(JsonElement s, double ox, double oy)
    {
        var lbl = new XElement(Wpf + "Label", A("Padding", "0"), A("Foreground", Str(s, "color") ?? "#FF1F2937"), A("FontFamily", Font), A("FontSize", Num(s, "size", 16)));
        if (Bool(s, "bold")) lbl.Add(A("FontWeight", "Bold"));
        Place(lbl, s, ox, oy); NameIt(lbl, s, "Clock");
        // a custom format already holds date + time; DateAndTime would prepend the system date again (seen in runtime 19 Dec)
        var td = new XElement(Gwx + "GwxTimeDate", A("TimeDateMode", Str(s, "format") != null ? "TimeOnly" : Str(s, "mode") ?? "TimeOnly"));
        if (Str(s, "format") is { } fmt) td.Add(A("TimeFormat", "Custom"), A("CustomTimeFormat", fmt));
        else if ((Str(s, "mode") ?? "TimeOnly") == "TimeOnly") td.Add(A("TimeFormat", "Custom"), A("CustomTimeFormat", "HH:mm:ss"));
        Dyn(lbl, td);
        lbl.Add(new XElement(Wpf + "TextBlock", A("Text", "00:00:00")));
        return lbl;
    }

    // ---------------- containers ----------------
    XElement CardC(JsonElement s, double ox, double oy)
    {
        double w = Num(s, "w", 360), h = Num(s, "h", 220), tb = Num(s, "titleHeight", 36);
        var g = Group(s, ox, oy, "Card", w, h);
        g.Add(Rect(w, h, Str(s, "fill") ?? CardFill, CardBorder, 1, 8));
        if (Str(s, "title") is { } title)
        {
            // title bar with top-rounded corners only
            var path = $"M0,{tb} L0,8 A8,8 0 0 1 8,0 L{F(w - 8)},0 A8,8 0 0 1 {F(w)},8 L{F(w)},{F(tb)} Z";
            g.Add(new XElement(Wpf + "Path", A("Data", path), A("Fill", Str(s, "titleFill") ?? TitleBar)));
            var t = Text(title, Num(s, "titleSize", 15), "#FFFFFFFF", true, null);
            t.Add(A("Canvas.Left", 16), A("Canvas.Top", (tb - Num(s, "titleSize", 15) * 1.35) / 2));
            g.Add(t);
        }
        AddChildren(g, s);
        return g;
    }

    XElement GroupC(JsonElement s, double ox, double oy)
    {
        var g = Group(s, ox, oy, "Group", Num(s, "w", 0), Num(s, "h", 0));
        AddChildren(g, s);
        return g;
    }

    void AddChildren(XElement g, JsonElement s)
    {
        if (!s.TryGetProperty("children", out var ch)) return;
        foreach (var c in ch.EnumerateArray()) foreach (var e in Build(c)) g.Add(e);
    }

    XElement TableC(JsonElement s, double ox, double oy)
    {
        double rowH = Num(s, "rowH", 36);
        var cols = new[] { ("TAG", Num(s, "wTag", 130)), ("DESCRIPTION", Num(s, "wDesc", 260)), ("VALUE", Num(s, "wValue", 120)), ("UNIT", Num(s, "wUnit", 70)), ("STATUS", Num(s, "wStatus", 120)) };
        var rows = s.GetProperty("rows").EnumerateArray().ToList();
        bool hasStatus = rows.Any(r => Has(r, "state"));
        if (!hasStatus) cols = cols.Take(4).ToArray();
        double w = cols.Sum(c => c.Item2);
        var stack = new XElement(Wpf + "StackPanel", A("Orientation", "Vertical"), A("Width", w));
        Place(stack, s, ox, oy); NameIt(stack, s, "Table");
        // header
        var head = new XElement(Wpf + "Canvas", A("Width", w), A("Height", rowH), A(Gwx + "GwxProperties.IsGroup", "True"));
        head.Add(Rect(w, rowH, TitleBar, null, 0, 0));
        double cx = 0;
        foreach (var (title, cw) in cols) { var t = Text(title, 12, "#FFFFFFFF", true, null); t.Add(A("Canvas.Left", cx + 10), A("Canvas.Top", (rowH - 16) / 2)); head.Add(t); cx += cw; }
        stack.Add(head);
        int i = 0;
        foreach (var r in rows)
        {
            var row = new XElement(Wpf + "Canvas", A("Name", Unique("Row_" + (Str(r, "tag") ?? i.ToString()))), A("Width", w), A("Height", rowH), A(Gwx + "GwxProperties.IsGroup", "True"));
            row.Add(Rect(w, rowH, i % 2 == 1 ? Zebra : "#FFFFFFFF", null, 0, 0));
            cx = 0;
            var tag = Text(Str(r, "tag") ?? "", 13, "#FF111827", true, null); tag.Add(A("Canvas.Left", cx + 10), A("Canvas.Top", (rowH - 18) / 2)); row.Add(tag); cx += cols[0].Item2;
            var desc = Text(Str(r, "desc") ?? "", 13, "#FF374151", false, null); desc.Add(A("Canvas.Left", cx + 10), A("Canvas.Top", (rowH - 18) / 2), A("Width", cols[1].Item2 - 16), A("TextTrimming", "CharacterEllipsis")); row.Add(desc); cx += cols[1].Item2;
            if (Str(r, "source") is { } src)
            {
                var spec = new Dictionary<string, object?> { ["type"] = "value", ["x"] = cx + 6, ["y"] = 4, ["w"] = cols[2].Item2 - 12, ["h"] = rowH - 8, ["source"] = src, ["size"] = 14, ["name"] = "Val_" + (Str(r, "tag") ?? i.ToString()) };
                if (Has(r, "decimals")) spec["decimals"] = Num(r, "decimals", 1);
                row.Add(ValueC(JsonSerializer.SerializeToElement(spec), 0, 0));
            }
            cx += cols[2].Item2;
            var unit = Text(Str(r, "unit") ?? "", 12, Muted, false, null); unit.Add(A("Canvas.Left", cx + 10), A("Canvas.Top", (rowH - 16) / 2)); row.Add(unit); cx += cols[3].Item2;
            if (hasStatus && Str(r, "state") is { } st)
                row.Add(StatusC(JsonSerializer.SerializeToElement(new { type = "status", x = cx + 6, y = 5, w = cols[4].Item2 - 12, h = rowH - 10, source = st, size = 12, name = "St_" + (Str(r, "tag") ?? i.ToString()) }), 0, 0));
            stack.Add(row);
            i++;
        }
        return stack;
    }

    // ---------------- raw XAML ----------------
    public IEnumerable<XElement> Xaml(string fragment)
    {
        var root = _doc.Root;
        var decls = string.Join(" ", root.Attributes().Where(a => a.IsNamespaceDeclaration).Select(a => $"{(a.Name.Namespace == XNamespace.None ? "xmlns" : "xmlns:" + a.Name.LocalName)}=\"{System.Security.SecurityElement.Escape(a.Value)}\""));
        foreach (var kv in KnownPrefixes)
            if (!decls.Contains("xmlns:" + kv.Key + "=")) decls += $" xmlns:{kv.Key}=\"{kv.Value.NamespaceName}\"";
        var wrapper = XElement.Parse($"<Wrapper {decls}>{fragment}</Wrapper>");
        var els = wrapper.Elements().ToList();
        foreach (var e in els) e.Remove();
        // make names unique
        foreach (var e in els.SelectMany(x => x.DescendantsAndSelf()))
            if (e.Attribute("Name") is { } n && _names.Contains(n.Value)) { var nn = Unique(n.Value); Notes.Add($"renamed {n.Value} -> {nn}"); n.Value = nn; }
            else if (e.Attribute("Name") is { } n2) _names.Add(n2.Value);
        return els;
    }

    // ---------------- TrendWorX / AlarmWorX viewers (XAML = real GraphWorX 10.97/11 output) ----------------
    static readonly string[] PenColors = { "#FFFF0000", "#FF276AAD", "#FF2E9E44", "#FFF79646", "#FF7030A0", "#FF00A3A3", "#FF6E6F72", "#FFC00000" };
    static string Esc(string v) => System.Security.SecurityElement.Escape(v);
    string Fv() { var v = _doc.FileVersion(); return v == "" ? "" : $" FileVersion=\"{v}\""; }

    IEnumerable<XElement> TrendC(JsonElement s, double ox, double oy)
    {
        var pens = new System.Text.StringBuilder();
        int i = 0;
        if (s.TryGetProperty("pens", out var ps) && ps.ValueKind == JsonValueKind.Array)
            foreach (var p in ps.EnumerateArray())
            {
                var src = Req(p, "source");
                var col = Str(p, "color") ?? PenColors[i++ % PenColors.Length];
                // hh: pens read history (usagetype=2); realtime points plot live
                var cp = src.StartsWith("hh:", StringComparison.OrdinalIgnoreCase) ? " ConnectionParameters=\"version=2;usagetype=2;\"" : "";
                var range = Has(p, "min") && Has(p, "max") ? $" RangeMinimumMode=\"Manual\" RangeMaximumMode=\"Manual\" ManualRangeMinimumTag=\"{F(Num(p, "min", 0))}\" ManualRangeMaximumTag=\"{F(Num(p, "max", 100))}\"" : "";
                if (Str(p, "unit") is { Length: > 0 } u) range += $" Units=\"{Esc(u)}\"";
                pens.Append($"<it:TwxChartPen DataSource=\"{Esc(src)}\"{cp} Description=\"{Esc(Str(p, "label") ?? src)}\" Stroke=\"{col}\"{range} />");
            }
        if (pens.Length == 0) throw new ArgumentException("trend needs pens=[{source}]");
        var mins = (int)Num(s, "minutes", 60);
        var (align, val) = mins % 1440 == 0 ? ("Day", mins / 1440) : mins % 60 == 0 ? ("Hour", mins / 60) : ("Minute", mins);
        var title = Esc(Str(s, "title") ?? "Trend");
        var x = $@"<it:TwxViewControl{Fv()} FontFamily=""Segoe UI"" FontSize=""12"" Width=""{F(Num(s, "w", 1200))}"" Height=""{F(Num(s, "h", 500))}"" AllowDrop=""True"" Canvas.Left=""{F(Num(s, "x", 0) + ox)}"" Canvas.Top=""{F(Num(s, "y", 0) + oy)}"">
  <it:TwxViewControl.Items>
    <iwc:MultipleTabItem IsSelected=""True"" Header=""{title}"">
      <it:TwxChartComponent LegendHeaderBorder=""#FFAAAAAA"" LegendHeaderForeground=""#FF000000"" LegendHeaderBackground=""#FFDDDDDD"" LegendActiveSelectionBackground=""#883399FF"" LegendActiveSelectionForeground=""#FFFFFFFF"" LegendInactiveSelectionBackground=""#88EEEEEE"" LegendInactiveSelectionForeground=""#FF333333"" LegendRowBackground=""{{x:Null}}"" LegendRowForeground=""#FF000000"" LegendBackground=""#FFFFFFFF"" VerticalGridLines=""#FFDDDDDD"" HorizontalGridLines=""#FFDDDDDD"" Title=""{title}"" ChartBackground=""#FFFFFFFF"" ChartInnerBackground=""#FFFFFFFF"" ChartInnerBorder=""#FF6E6F72"" SplitterColor=""#FFF2F2F2"" CursorStroke=""#883399FF"" SecondCursorStroke=""#88F79646"" GridXStroke=""#FFAAAAAA"" GridYStroke=""#FFAAAAAA"" SummaryTrendPeriodAlignment=""Minute"" SummaryTrendPeriodValue=""15"" UncertainQualityPlotMode=""Plot"" BadQualityPlotMode=""Plot"" SummaryCursorStroke=""#88444444"" SummaryCursorFill=""#88CCCCCC"" ShowSummaryScrollbar=""False"" TrendPeriodAlignment=""{align}"" TrendPeriodValue=""{val}"" RefreshRateAlignment=""Second"" SamplingIntervalAlignment=""Second"" HistoryRefreshRateAlignment=""Second"" HistoryRefreshRateValue=""5"" ZoomFill=""#883399FF"" FontStyle=""Normal"" FontWeight=""Normal"">
        <it:TwxChartComponent.DescriptionColumn><it:TwxLegendColumn Width=""220"" /></it:TwxChartComponent.DescriptionColumn>
        <it:TwxChartComponent.Series><it:TwxSeries><it:TwxSeries.Pens>{pens}</it:TwxSeries.Pens></it:TwxSeries></it:TwxChartComponent.Series>
      </it:TwxChartComponent>
    </iwc:MultipleTabItem>
  </it:TwxViewControl.Items>
</it:TwxViewControl>";
        var els = Xaml(x).ToList();
        els[0].Add(A("Name", Unique(Str(s, "name") ?? "Trend_" + (Str(s, "title") ?? "1"))));
        return els;
    }

    IEnumerable<XElement> AlarmsC(JsonElement s, double ox, double oy)
    {
        var src = Str(s, "source") ?? "ae:";
        var key = (Math.Abs(src.GetHashCode()) % 90000000 + 10000000).ToString(CultureInfo.InvariantCulture);
        string Col(string k, string text, int idx, double w = 0, bool vis = true) =>
            $@"<iad:AwxColumn Key=""{k}"" Index=""{idx}""{(vis ? "" : @" IsVisible=""False""")} Format=""{{x:Null}}"" Text=""{text}""{(w > 0 ? $@" Width=""{F(w)}""" : "")} />";
        var x = $@"<ia:AwxViewControl{Fv()} FontFamily=""Segoe UI"" FontSize=""12"" Width=""{F(Num(s, "w", 1800))}"" Height=""{F(Num(s, "h", 400))}"" Canvas.Left=""{F(Num(s, "x", 0) + ox)}"" Canvas.Top=""{F(Num(s, "y", 0) + oy)}"">
  <ia:AwxViewControl.SubscriptionsRepository>
    <iac:AlarmSubscription TimeZone=""{{x:Null}}"" Key=""{key}"" Name=""{Esc(Str(s, "title") ?? src)}"">
      <iac:AlarmSubscription.Fields>
        <iac:EventField GroupMap=""9"" GroupKey="""" EventName=""BaseEventType"" Name=""EventId"" ConversionBuiltInType=""Byte"" BuiltInType=""Byte"" IsArray=""True"" />
        <iac:EventField GroupMap=""10"" GroupKey="""" EventName=""BaseEventType"" Name=""EventType"" />
        <iac:EventField GroupMap=""8"" GroupKey="""" EventName=""BaseEventType"" Name=""EventClass"" ConversionBuiltInType=""UInt32"" BuiltInType=""UInt32"" />
        <iac:EventField GroupMap=""13"" GroupKey="""" EventName=""BaseEventType"" Name=""SourceName"" />
        <iac:EventField GroupMap=""11"" GroupKey="""" EventName=""BaseEventType"" Name=""Message"" />
        <iac:EventField GroupMap=""12"" GroupKey="""" EventName=""BaseEventType"" Name=""Severity"" ConversionBuiltInType=""UInt16"" BuiltInType=""UInt16"" />
        <iac:EventField GroupMap=""1"" GroupKey="""" EventName=""BaseConditionType"" Name=""AckRequired"" ConversionBuiltInType=""Boolean"" BuiltInType=""Boolean"" />
        <iac:EventField GroupMap=""2"" GroupKey="""" EventName=""BaseConditionType"" Name=""ActiveTime"" ConversionBuiltInType=""DateTime"" BuiltInType=""DateTime"" />
        <iac:EventField GroupMap=""3"" GroupKey="""" EventName=""BaseConditionType"" Name=""ConditionName"" />
        <iac:EventField GroupMap=""4"" GroupKey="""" EventName=""BaseConditionType"" Name=""NewState"" ConversionBuiltInType=""UInt32"" BuiltInType=""UInt32"" />
        <iac:EventField GroupMap=""6"" GroupKey="""" EventName=""BaseConditionType"" Name=""StatusCode"" ConversionBuiltInType=""StatusCode"" BuiltInType=""StatusCode"" />
        <iac:EventField GroupMap=""5"" GroupKey="""" EventName=""BaseConditionType"" Name=""OriginalSource"" />
        <iac:EventField GroupMap=""7"" GroupKey="""" EventName=""BaseConditionType"" Name=""SubConditionName"" />
        <iac:EventField GroupKey="""" EventName=""AlmsBaseType"" Name=""Area"" IsArray=""True"" />
      </iac:AlarmSubscription.Fields>
      <iac:AlarmSubscription.Points><iac:EventPoint DisplayName=""{Esc(src)}"" Tag=""{Esc(src)}"" /></iac:AlarmSubscription.Points>
    </iac:AlarmSubscription>
  </ia:AwxViewControl.SubscriptionsRepository>
  <ia:AwxViewControl.Items>
    <iwc:MultipleTabItem IsSelected=""True"" Header=""{Esc(Str(s, "title") ?? "Alarms")}"">
      <iad:AwxGridView HeaderBackground=""#FF404040"" HeaderMouseOverBackground=""#FF6E6F72"" HeaderSelectedBackground=""#FF6E6F72"" SelectionMode=""Extended"" SubscriptionID=""{key}"">
        <iad:AwxGridView.Details>
          <s:String>Total Alarms: {{Total}} - Active: {{Active}} - Unacked: {{NotAcked}}</s:String>
        </iad:AwxGridView.Details>
        <iad:AwxGridView.Columns>
          {Col("AckRequiredBaseConditionType", "Ack Required", 5, 100)}
          {Col("ActiveTimeBaseConditionType", "Time / Date", 0, 160)}
          {Col("ConditionNameBaseConditionType", "Condition", 6, 0, false)}
          {Col("NewStateBaseConditionType", "New State", 7, 0, false)}
          {Col("OriginalSourceBaseConditionType", "Tag", 8, 0, false)}
          {Col("StatusCodeBaseConditionType", "Quality", 9, 0, false)}
          {Col("SubConditionNameBaseConditionType", "Type", 3, 110)}
          {Col("EventClassBaseEventType", "Event Class", 10, 0, false)}
          {Col("EventIdBaseEventType", "Event ID", 11, 0, false)}
          {Col("EventTypeBaseEventType", "Event Type", 12, 0, false)}
          {Col("MessageBaseEventType", "Message", 4, 420)}
          {Col("SeverityBaseEventType", "Priority", 2, 70)}
          {Col("SourceNameBaseEventType", "Source", 1, 260)}
          {Col("AreaAlmsBaseType", "Area", 13, 0, false)}
        </iad:AwxGridView.Columns>
        <iad:AwxGridView.Sorts><iad:AwxSort PropertyName=""ActiveTimeBaseConditionType"" Direction=""Descending"" /></iad:AwxGridView.Sorts>
      </iad:AwxGridView>
    </iwc:MultipleTabItem>
  </ia:AwxViewControl.Items>
</ia:AwxViewControl>";
        var els = Xaml(x).ToList();
        els[0].Add(A("Name", Unique(Str(s, "name") ?? "Alarms_" + (Str(s, "title") ?? "1"))));
        return els;
    }

    // ---------------- GridWorX (db: = SQL stored procedures registered with gdx_register) ----------------
    static string Key(string src, string salt) => (Math.Abs((src + salt).GetHashCode()) % 90000000 + 10000000).ToString(CultureInfo.InvariantCulture);

    /// <summary>GridWorX table bound to a db: data object (layout taken from real project grids: GdxViewControl + GdxSubscription + GdxGridView).</summary>
    IEnumerable<XElement> DbGridC(JsonElement s, double ox, double oy)
    {
        var src = Req(s, "source");
        var key = Key(src, Str(s, "name") ?? "");
        if (!s.TryGetProperty("columns", out var cols) || cols.ValueKind != JsonValueKind.Array || cols.GetArrayLength() == 0)
            throw new ArgumentException("dbgrid needs \"columns\": [{key, text?, type?, w?, format?, align?}] (gdx_register lists an SP's columns)");
        var fields = new StringBuilder(); var columns = new StringBuilder(); int i = 0;
        string? firstKey = null;
        foreach (var c in cols.EnumerateArray())
        {
            var k = c.ValueKind == JsonValueKind.String ? c.GetString()! : Req(c, "key");
            firstKey ??= k;
            var bt = c.ValueKind == JsonValueKind.Object ? Str(c, "type") : null;
            fields.Append($@"<igd:GdxDataField Key=""{Esc(k)}""{(bt != null ? $@" BuiltInType=""{Esc(bt)}""" : "")} />");
            double w = c.ValueKind == JsonValueKind.Object ? Num(c, "w", 0) : 0;
            var fmt = c.ValueKind == JsonValueKind.Object ? Str(c, "format") : null;
            fmt ??= bt == "DateTime" ? "dd-MM-yyyy HH:mm" : null;
            var align = c.ValueKind == JsonValueKind.Object ? Str(c, "align") : null;
            bool vis = c.ValueKind != JsonValueKind.Object || !c.TryGetProperty("visible", out var vv) || vv.ValueKind != JsonValueKind.False;
            var text = c.ValueKind == JsonValueKind.Object ? Str(c, "text") ?? k : k;
            columns.Append($@"<ig:GdxColumn Key=""{Esc(k)}""{(i > 0 ? $@" Index=""{i}""" : "")} Format=""{(fmt == null ? "{x:Null}" : Esc(fmt))}"" Text=""{Esc(text)}""{(align != null ? $@" TextAlignment=""{Cap(align)}""" : "")}{(w > 0 ? $@" Width=""{F(w)}""" : @" IsStar=""True""")}{(vis ? "" : @" IsVisible=""False""")} />");
            i++;
        }
        string events = "";
        if (s.TryGetProperty("rowClick", out var rc) && rc.ValueKind == JsonValueKind.Object)
        {
            var alias = Req(rc, "alias").TrimStart('#');
            var col = Str(rc, "column") ?? firstKey!;
            // {}{{x="#A="+tostring({{Col}})+";"}} — tostring() so numeric columns work too
            events = $@"<ig:GdxGridView.ControlEventsConfiguration>
            <icm:ControlEventModel Name=""RowClick"">
              <icm:ControlEventModel.Actions>
                <icm:ControlCommandActionModel Name=""Command"">
                  <icm:ControlCommandActionModel.Command>
                    <iccm:SetGlobalAliasCommandModel GlobalAliases=""{{}}{{{{x=&quot;#{Esc(alias)}=&quot;+tostring({{{{{Esc(col)}}}}})+&quot;;&quot;}}}}"" />
                  </icm:ControlCommandActionModel.Command>
                </icm:ControlCommandActionModel>
              </icm:ControlEventModel.Actions>
            </icm:ControlEventModel>
          </ig:GdxGridView.ControlEventsConfiguration>";
        }
        var x = $@"<ig:GdxViewControl{Fv()} FontFamily=""Segoe UI"" FontSize=""{F(Num(s, "size", 13))}"" Width=""{F(Num(s, "w", 900))}"" Height=""{F(Num(s, "h", 400))}"" Canvas.Left=""{F(Num(s, "x", 0) + ox)}"" Canvas.Top=""{F(Num(s, "y", 0) + oy)}"">
  <ig:GdxViewControl.SubscriptionsRepository>
    <igd:GdxSubscription Key=""{key}"" Name=""{Esc(Str(s, "title") ?? "Data")}"">
      <igd:GdxSubscription.Fields>{fields}</igd:GdxSubscription.Fields>
      <igd:GdxSubscription.Tags><s:String>{Esc(src)}</s:String></igd:GdxSubscription.Tags>
    </igd:GdxSubscription>
  </ig:GdxViewControl.SubscriptionsRepository>
  <ig:GdxViewControl.Items>
    <iwc:MultipleTabItem IsSelected=""True"" Header=""{Esc(Str(s, "title") ?? "Tab")}"">
      <ig:GdxGridView HeaderBackground=""{Str(s, "headerColor") ?? "#FF404040"}"" HeaderForeground=""#FFFFFFFF"" HeaderBorderBrush=""#FFFFFFFF"" HeaderFontSize=""{F(Num(s, "size", 13))}"" HeaderSelectedBackground=""#FF6E6F72"" HeaderMouseOverBackground=""#FF6E6F72"" HorizontalGridLineBrush=""#FFE0E0E0"" VerticalGridLineBrush=""#FFE0E0E0"" AllowGrouping=""False"" AllowSorting=""{(Bool(s, "sorting") ? "True" : "False")}"" AllowColumnReorder=""False"" AllowColumnResize=""True"" ShowPopup=""False"" ShowHeaderFilters=""False"" SubscriptionID=""{key}"" AllowPaging=""False"" RowHeight=""{F(Num(s, "rowHeight", 30))}"" SelectEntireRow=""True"" BorderBrush=""#FFD0D0D0"" Background=""#FFFFFFFF""{(events != "" ? @" EnableControlEvents=""True""" : "")} Uid=""local:GdxView_1"">
        <ig:GdxGridView.Columns>{columns}</ig:GdxGridView.Columns>
        {events}
      </ig:GdxGridView>
    </iwc:MultipleTabItem>
  </ig:GdxViewControl.Items>
</ig:GdxViewControl>";
        var els = Xaml(x).ToList();
        els[0].Add(A("Name", Unique(Str(s, "name") ?? "Grid_" + SafeName(Str(s, "title") ?? "1"))));
        return els;
    }

    static readonly string[] SeriesColors = { "#FFFF0000", "#FF6E6F72", "#FF404040", "#FFF4A6A6", "#FFB0B0B0", "#FF8B0000" };

    /// <summary>GridWorX chart (GdxChartView): X = key column, one series per value column, all from the same db: data object.</summary>
    IEnumerable<XElement> DbChartC(JsonElement s, double ox, double oy)
    {
        var src = Req(s, "source");
        var keyCol = Req(s, "key");
        if (!s.TryGetProperty("series", out var ser) || ser.ValueKind != JsonValueKind.Array || ser.GetArrayLength() == 0)
            throw new ArgumentException("dbchart needs \"series\": [{value, title?, plot?: Bars|Line|Area|Spline, color?}]");
        var sb = new StringBuilder(); int i = 0;
        var allCols = new List<string> { keyCol };
        foreach (var e in ser.EnumerateArray()) allCols.Add(e.ValueKind == JsonValueKind.String ? e.GetString()! : Req(e, "value"));
        foreach (var e in ser.EnumerateArray())
        {
            var v = e.ValueKind == JsonValueKind.String ? e.GetString()! : Req(e, "value");
            var title = e.ValueKind == JsonValueKind.Object ? Str(e, "title") ?? v : v;
            var plot = e.ValueKind == JsonValueKind.Object ? Str(e, "plot") ?? Str(s, "plot") ?? "Bars" : Str(s, "plot") ?? "Bars";
            var col = e.ValueKind == JsonValueKind.Object ? Str(e, "color") ?? SeriesColors[i % SeriesColors.Length] : SeriesColors[i % SeriesColors.Length];
            sb.Append($@"<ig:GdxSeries Title=""{Esc(title)}"" KeyBinding=""{Esc(keyCol)}"" ValueBinding=""{Esc(v)}"" Index=""{i}"" PlotType=""{Cap(plot)}"" Tag=""{Esc(src)}"" MarkerFill=""{col}"" MarkerStroke=""{col}"" Fill=""{col}"" Stroke=""{col}""{(Bool(s, "labels") ? @" ShowLabels=""True""" : "")}>
  <ig:GdxSeries.AvailableColumns>{string.Concat(allCols.Select(c => $"<s:String>{Esc(c)}</s:String>"))}</ig:GdxSeries.AvailableColumns>
</ig:GdxSeries>");
            i++;
        }
        var x = $@"<ig:GdxViewControl{Fv()} FontFamily=""Segoe UI"" FontSize=""12"" Width=""{F(Num(s, "w", 900))}"" Height=""{F(Num(s, "h", 400))}"" Canvas.Left=""{F(Num(s, "x", 0) + ox)}"" Canvas.Top=""{F(Num(s, "y", 0) + oy)}"">
  <ig:GdxViewControl.Items>
    <iwc:MultipleTabItem IsSelected=""True"" Header=""{Esc(Str(s, "title") ?? "Tab")}"">
      <ig:GdxChartView ChartMode=""{(Str(s, "mode")?.ToLowerInvariant() == "stack" ? "Stack" : "Cluster")}"" TickMode=""OnTicksPadded"" EnableTrackball=""True"" GridLinesBrush=""#FFD8D8D8"" ShowLegend=""{(i > 1 || Bool(s, "legend") ? "True" : "False")}"" LegendLocation=""Top"" EnableSmartLabels=""True"" HorizontalLabelDegrees=""0"" CursorBackground=""#FFFFFFFF"" CursorFontSize=""14"" BorderThickness=""0,0,0,0"" Background=""#FFFFFFFF"" FontSize=""12"" Uid=""local:GdxView_1"">
        <ig:GdxChartView.Series>{sb}</ig:GdxChartView.Series>
      </ig:GdxChartView>
    </iwc:MultipleTabItem>
  </ig:GdxViewControl.Items>
</ig:GdxViewControl>";
        var els = Xaml(x).ToList();
        els[0].Add(A("Name", Unique(Str(s, "name") ?? "Chart_" + SafeName(Str(s, "title") ?? "1"))));
        return els;
    }

    // ---------------- helpers ----------------
    static XAttribute A(XName n, object v) => new(n, v is double d ? F(d) : v is bool b ? (b ? "True" : "False") : v.ToString()!);
    static string F(double d) => Math.Round(d, 2).ToString(CultureInfo.InvariantCulture);
    static string Cap(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..].ToLowerInvariant();

    static XElement Rect(double w, double h, string fill, string? stroke, double sw, double r)
    {
        var e = new XElement(Wpf + "Rectangle", A("Width", w), A("Height", h), A("Fill", fill));
        if (r > 0) e.Add(A("RadiusX", r), A("RadiusY", r));
        if (stroke != null) e.Add(A("Stroke", stroke), A("StrokeThickness", sw));
        return e;
    }

    static XElement Text(string text, double size, string color, bool bold, string? font)
    {
        var t = new XElement(Wpf + "TextBlock", A("Text", text), A("FontFamily", font ?? Font), A("FontSize", size), A("Foreground", color));
        if (bold) t.Add(A("FontWeight", "Bold"));
        return t;
    }

    static XElement BtnLabel(string text, double w, double h, double fs, string fg) =>
        new(Wpf + "Label", A("Width", w), A("Height", h), A("Padding", "0"), A("HorizontalContentAlignment", "Center"), A("VerticalContentAlignment", "Center"),
            A("Foreground", fg), A("FontFamily", Font), A("FontSize", fs), A("FontWeight", "Bold"), new XElement(Wpf + "TextBlock", A("Text", text)));

    static XElement Shadow(double depth, double blur) =>
        new(Wpf + "Canvas.Effect", new XElement(Wpf + "DropShadowEffect", A("ShadowDepth", depth), A("Color", "#FF000000"), A("Direction", 315), A("Opacity", 1), A("BlurRadius", blur)));

    static XElement Glass(double d) =>
        new(Wpf + "Ellipse", A("Width", d), A("Height", d), A("IsHitTestVisible", "False"),
            new XElement(Wpf + "Ellipse.Fill",
                new XElement(Wpf + "RadialGradientBrush", A("GradientOrigin", "0.35,0.3"), A("Center", "0.4,0.35"), A("RadiusX", 0.65), A("RadiusY", 0.65),
                    Stop("#B0FFFFFF", 0), Stop("#00FFFFFF", 0.45), Stop("#00000000", 0.7), Stop("#70000000", 1))));

    static XElement Stop(string c, double o) => new(Wpf + "GradientStop", A("Color", c), A("Offset", o));

    static void Dyn(XElement target, params XElement[] dynamics)
    {
        var list = new XElement(Gwx + "GwxDynamicGroup.DynamicsList", dynamics);
        var dg = new XElement(Gwx + "GwxDynamicGroup.GwxDynamicGroup", new XElement(Gwx + "GwxDynamicGroup", list));
        // property elements go before content; keep Canvas.Effect first if present
        var effect = target.Elements().FirstOrDefault(e => e.Name.LocalName.EndsWith(".Effect"));
        if (effect != null) effect.AddAfterSelf(dg); else target.AddFirst(dg);
    }

    static XElement Pick(XElement command, params (string, string)[] attrs)
    {
        var p = new XElement(Gwx + "GwxPick", A("LeftMouseButton", "True"));
        foreach (var (k, v) in attrs) p.Add(A(k, v));
        p.Add(A("Control", "True"));
        p.Add(new XElement(Gwx + "GwxPick.CommandParameters", command));
        return p;
    }

    XElement HoverColor(string prop, string brush, int n) =>
        new(Gwx + "GwxColor", A("TargetPropertyName", prop), A("UseEndColor", "True"), A("EndBrush", brush), A("AnimationMode", "Discrete"),
            A("DataSource", _hoverTag), A("LowLimitSource", n), A("DataComparison", "EqualLowLimit"), A("Duration", 100));

    XElement Hide(int value, string comparison) =>
        new(Gwx + "GwxHide", A("AnimationMode", "Discrete"), A("DataSource", _hoverTag), A("LowLimitSource", value), A("DataComparison", comparison));

    static XElement Color(string prop, string brush, string src, string comparison) =>
        new(Gwx + "GwxColor", A("TargetPropertyName", prop), A("UseEndColor", "True"), A("EndBrush", brush), A("AnimationMode", "Discrete"),
            A("DataSource", src), A("DataComparison", comparison), A("Duration", 100));

    static XElement ColorEq(string prop, string brush, string src, int v)
    {
        var c = Color(prop, brush, src, "EqualLowLimit"); c.Add(A("LowLimitSource", v)); return c;
    }

    XElement Group(JsonElement s, double ox, double oy, string prefix, double w, double h)
    {
        var g = new XElement(Wpf + "Canvas");
        NameIt(g, s, prefix);
        Place(g, s, ox, oy);
        if (w > 0) g.Add(A("Width", w));
        if (h > 0) g.Add(A("Height", h));
        g.Add(A(Gwx + "GwxProperties.IsGroup", "True"));
        return g;
    }

    void Place(XElement e, JsonElement s, double ox, double oy)
    {
        e.Add(A("Canvas.Left", Num(s, "x", 0) + ox), A("Canvas.Top", Num(s, "y", 0) + oy));
        if (Str(s, "tooltip") is { } tt) e.Add(A("ToolTip", tt));
    }

    void NameIt(XElement e, JsonElement s, string prefix) =>
        e.Add(A("Name", Unique(Str(s, "name") ?? prefix + "_" + (Str(s, "label") ?? Str(s, "title") ?? Str(s, "text") ?? (_names.Count + 1).ToString()))));

    string Unique(string wanted) => _doc.UniqueName(wanted, _names);

    static bool Has(JsonElement s, string k) => s.ValueKind == JsonValueKind.Object && s.TryGetProperty(k, out var v) && v.ValueKind != JsonValueKind.Null;
    static string? Str(JsonElement s, string k) => s.ValueKind == JsonValueKind.Object && s.TryGetProperty(k, out var v) && v.ValueKind != JsonValueKind.Null ? (v.ValueKind == JsonValueKind.String ? v.GetString() : v.GetRawText()) : null;
    static string Req(JsonElement s, string k) => Str(s, k) ?? throw new ArgumentException($"{Str(s, "type")} needs \"{k}\"");
    static double Num(JsonElement s, string k, double d) => s.ValueKind == JsonValueKind.Object && s.TryGetProperty(k, out var v)
        ? v.ValueKind == JsonValueKind.Number ? v.GetDouble() : double.TryParse(v.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var x) ? x : d : d;
    static bool Bool(JsonElement s, string k) => s.ValueKind == JsonValueKind.Object && s.TryGetProperty(k, out var v) && (v.ValueKind == JsonValueKind.True || (v.ValueKind == JsonValueKind.String && v.GetString() == "true"));
}
