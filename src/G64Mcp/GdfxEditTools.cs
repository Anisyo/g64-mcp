using System.ComponentModel;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace G64Mcp;

[McpServerToolType]
public static class GdfxEditTools
{
    static string J(object o) => JsonSerializer.Serialize(o, GdfxTools.Json);

    /// <summary>Save with backup, validate with XamlReaderEx, roll back on errors, optional preview.</summary>
    internal static async Task<IEnumerable<ContentBlock>> Commit(GdfxDoc doc, object summary, bool validate, bool preview, bool rollbackOnError, CancellationToken ct, List<string>? notes = null)
    {
        var existed = File.Exists(doc.Path);
        var (backup, _) = doc.Save();
        var result = new Dictionary<string, object?> { ["file"] = doc.Path, ["backup"] = backup, ["change"] = summary };
        if (notes is { Count: > 0 }) result["notes"] = notes;
        var editors = GdfxDoc.EditorProcesses().ToList();
        if (editors.Count > 0) result["warning"] = $"Editor running ({string.Join(", ", editors)}): if this display is open there, close it WITHOUT saving and reopen, or GraphWorX will overwrite this change.";

        LoadResult? v = null;
        if (validate || preview)
        {
            var png = preview ? Path.Combine(Path.GetTempPath(), "g64-mcp", Path.GetFileNameWithoutExtension(doc.Path) + ".png") : null;
            v = await WorkerHost.Run(preview ? "preview" : "validate", doc.Path, png, 1400, 90, ct);
            result["valid"] = v.Ok;
            if (v.Errors.Count > 0) result["errors"] = v.Errors;
            if (v.Warnings.Count > 0) result["loadWarnings"] = v.Warnings;
            if (!v.Ok && rollbackOnError)
            {
                if (backup != null) File.Copy(backup, doc.Path, true); else if (!existed) File.Delete(doc.Path);
                result["rolledBack"] = true;
                result["hint"] = "Nothing was kept. Fix the component spec / XAML and retry.";
            }
        }
        var blocks = new List<ContentBlock> { new TextContentBlock { Text = J(result) } };
        if (preview && v?.Png != null && File.Exists(v.Png) && v.Ok)
            blocks.Add(ImageContentBlock.FromBytes(await File.ReadAllBytesAsync(v.Png, ct), "image/png"));
        return blocks;
    }

    [McpServerTool(Name = "gdfx_new")]
    [Description("Create a new blank GraphWorX display (UTF-8 BOM, CRLF, all standard xmlns, GwxDocument with FileVersion copied from a sibling .gdfx in the folder, else the installed GENESIS64). Content goes into Canvas 'Body'. Then add components with gdfx_add.")]
    public static async Task<IEnumerable<ContentBlock>> New(
        [Description("Absolute path of the new .gdfx")] string path,
        int width = 1920, int height = 1080,
        [Description("Page background ARGB (MTT standard page = #FFDBE5F1)")] string background = "#FFDBE5F1",
        [Description("Override FileVersion (default: sibling file / installed version)")] string? fileVersion = null,
        [Description("Allow replacing an existing file (it is backed up first)")] bool overwrite = false,
        CancellationToken ct = default)
    {
        path = Path.GetFullPath(path);
        if (File.Exists(path) && !overwrite) throw new InvalidOperationException("File exists. Pass overwrite=true (a backup is kept) or pick another name.");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var fv = fileVersion ?? GdfxDoc.PickFileVersion(Path.GetDirectoryName(path)!);
        var xml = BlankXml(width, height, background, fv);
        var doc = GdfxDoc.FromText(path, xml);
        if (File.Exists(path)) { GdfxDoc.Backup(path); }
        return await Commit(doc, new { created = true, fileVersion = fv, size = $"{width}x{height}" }, true, false, true, ct);
    }

    internal static string BlankXml(int width, int height, string background, string fv) => $"""
<?xml version="1.0" encoding="utf-8"?>
<Canvas Background="{background}" Width="{width}" Height="{height}" Focusable="False" xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" xmlns:iwm="clr-namespace:Ico.Windows.Media;assembly=IcoWPF" xmlns:gwx="clr-namespace:Ico.Gwx;assembly=GwxRuntimeCore" xmlns:gwxcmd="clr-namespace:Ico.Gwx;assembly=GwxRuntimeCoreCommands" xmlns:icc="clr-namespace:Ico.Commanding.Commands;assembly=IcoCommands" xmlns:s="clr-namespace:System;assembly=mscorlib">
  <gwx:GwxDocument.GwxDocument>
    <gwx:GwxDocument FileVersion="{fv}" IsScalable="True" PreferredStretch="Fill" ScanRate="500" ZoomEnabled="False">
      <gwx:GwxDocument.RuntimeWindowProperties>
        <gwx:GwxWindowProperties WindowState="Maximized" WidthString="100%" HeightString="100%" RibbonVisible="True" />
      </gwx:GwxDocument.RuntimeWindowProperties>
    </gwx:GwxDocument>
  </gwx:GwxDocument.GwxDocument>
  <Canvas Name="Body" Width="{width}" Height="{height}">
  </Canvas>
</Canvas>
""";

    [McpServerTool(Name = "gdfx_add")]
    [Description("Add MTT standard components to a display (see gdfx_components for every type and its fields). components = JSON array, e.g. " +
        "[{\"type\":\"card\",\"x\":40,\"y\":40,\"w\":360,\"h\":200,\"title\":\"P-101\",\"children\":[{\"type\":\"lamp\",\"x\":16,\"y\":52,\"source\":\"ac:Plant/P101/STATE\",\"mode\":\"state\"}]}," +
        "{\"type\":\"button\",\"x\":40,\"y\":260,\"label\":\"START\",\"palette\":\"GREEN\",\"action\":{\"write\":\"ac:Plant/P101/CMD_START\",\"value\":\"1\"}}]. " +
        "Backs up, validates with GraphWorX's reader and rolls back on any load error. preview=true returns a rendered image.")]
    public static async Task<IEnumerable<ContentBlock>> Add(
        [Description("Absolute path of the .gdfx")] string path,
        [Description("JSON array of component specs")] JsonElement components,
        [Description("Name of the Canvas/Layer to add into (default: 'Body', else last layer, else root)")] string? parent = null,
        bool validate = true, bool preview = false, bool rollbackOnError = true,
        CancellationToken ct = default)
    {
        var doc = GdfxDoc.Open(path);
        var lib = new Components(doc);
        var container = doc.Container(parent);
        var specs = components.ValueKind == JsonValueKind.String ? JsonDocument.Parse(components.GetString()!).RootElement : components;
        if (specs.ValueKind == JsonValueKind.Object) specs = JsonSerializer.SerializeToElement(new[] { specs });
        var added = new List<string>();
        foreach (var spec in specs.EnumerateArray())
            foreach (var el in lib.Build(spec))
            {
                doc.EnsureNamespaces(el);
                doc.AppendPretty(container, el);
                added.Add($"{el.Name.LocalName}:{(string?)el.Attribute("Name")}");
            }
        return await Commit(doc, new { parent = (string?)container.Attribute("Name") ?? container.Name.LocalName, added }, validate, preview, rollbackOnError, ct, lib.Notes);
    }

    [McpServerTool(Name = "gdfx_set")]
    [Description("Change or remove objects by Name: set attributes (e.g. {\"Canvas.Left\":\"120\",\"Fill\":\"#FF15803D\"}, empty value = remove attribute; prefixed names like \"gwx:GwxProperties.Locked\" allowed), " +
        "or remove=true to delete the object, or move to another parent. Also sets attributes on a dynamic inside the object: target=\"GwxProcessPoint\" (first match) e.g. to change DataSource.")]
    public static async Task<IEnumerable<ContentBlock>> Set(
        [Description("Absolute path of the .gdfx")] string path,
        [Description("Name of the object(s); comma-separated for several")] string names,
        [Description("Attributes to set as a JSON object")] Dictionary<string, string>? attributes = null,
        [Description("Apply attributes to the first descendant with this element name instead (e.g. GwxProcessPoint, GwxColor, LoadDisplayCommand)")] string? target = null,
        bool remove = false,
        [Description("Move the object(s) into this named Canvas/Layer")] string? moveTo = null,
        bool validate = true, bool preview = false, CancellationToken ct = default)
    {
        var doc = GdfxDoc.Open(path);
        var changed = new List<string>();
        foreach (var name in names.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var el = doc.FindByName(name) ?? throw new ArgumentException($"No object named '{name}'.");
            if (remove) { el.Remove(); changed.Add($"removed {name}"); continue; }
            if (moveTo != null) { var dest = doc.Container(moveTo); el.Remove(); dest.Add(el); changed.Add($"moved {name} -> {moveTo}"); }
            var t = target == null ? el : el.Descendants().FirstOrDefault(d => d.Name.LocalName == target) ?? throw new ArgumentException($"'{name}' has no {target}.");
            foreach (var (k, v) in attributes ?? new())
            {
                XName xn = k.Contains(':') ? (doc.Root.GetNamespaceOfPrefix(k.Split(':')[0]) ?? throw new ArgumentException("unknown prefix " + k)) + k.Split(':', 2)[1] : k;
                t.SetAttributeValue(xn, string.IsNullOrEmpty(v) ? null : v);
                changed.Add($"{name}{(target != null ? "/" + target : "")}.{k}={(string.IsNullOrEmpty(v) ? "(removed)" : v)}");
            }
        }
        return await Commit(doc, changed, validate, preview, true, ct);
    }

    [McpServerTool(Name = "gdfx_replace")]
    [Description("Regex find/replace in attribute values across .gdfx files (tag renames, alias renames, display file names, colours). dryRun=true (default) only lists what would change. Thumbnails/CloneData are skipped. Each changed file is backed up and validated; a file that fails validation is rolled back.")]
    public static async Task<string> Replace(
        [Description("Files and/or folders")] string[] paths,
        [Description(".NET regex")] string pattern,
        [Description("Replacement ($1 etc. allowed)")] string replacement,
        [Description("Only attributes whose name matches this regex (e.g. 'DataSource|PointName')")] string? attributeFilter = null,
        bool recursive = false, bool dryRun = true, bool ignoreCase = false, CancellationToken ct = default)
    {
        var rx = new Regex(pattern, ignoreCase ? RegexOptions.IgnoreCase : RegexOptions.None);
        var af = attributeFilter == null ? null : new Regex(attributeFilter, RegexOptions.IgnoreCase);
        var files = paths.SelectMany(p => Directory.Exists(p) ? Directory.EnumerateFiles(p, "*.gdfx", recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly) : new[] { p }).ToList();
        var report = new List<object>();
        foreach (var f in files)
        {
            var doc = GdfxDoc.Open(f);
            var changes = new List<object>();
            foreach (var e in doc.Root.DescendantsAndSelf())
                foreach (var a in e.Attributes())
                {
                    if (a.IsNamespaceDeclaration || a.Name.LocalName is "Thumbnail" or "CloneData" || a.Value.Length > 20000) continue;
                    if (af != null && !af.IsMatch(a.Name.LocalName)) continue;
                    if (!rx.IsMatch(a.Value)) continue;
                    var nv = rx.Replace(a.Value, replacement);
                    if (changes.Count < 50) changes.Add(new { element = e.Name.LocalName, attribute = a.Name.LocalName, from = a.Value, to = nv });
                    if (!dryRun) a.Value = nv;
                }
            if (changes.Count == 0) continue;
            if (dryRun) { report.Add(new { file = f, changes }); continue; }
            var (backup, _) = doc.Save();
            var v = await WorkerHost.Run("validate", doc.Path, null, 0, 60, ct);
            if (!v.Ok && backup != null) File.Copy(backup, doc.Path, true);
            report.Add(new { file = f, changes = changes.Count, backup, valid = v.Ok, rolledBack = !v.Ok, errors = v.Errors });
        }
        return J(new { dryRun, filesScanned = files.Count, filesChanged = report.Count, report });
    }

    [McpServerTool(Name = "gdfx_backups")]
    [Description("List the automatic backups of a display (in <folder>\\_g64bak), or restore one (restore = backup file path; the current file is backed up first).")]
    public static string Backups(string path, string? restore = null)
    {
        path = Path.GetFullPath(path);
        var dir = Path.Combine(Path.GetDirectoryName(path)!, "_g64bak");
        if (restore != null)
        {
            if (File.Exists(path)) GdfxDoc.Backup(path);
            File.Copy(restore, path, true);
            return J(new { restored = restore, to = path });
        }
        var list = Directory.Exists(dir)
            ? Directory.EnumerateFiles(dir, Path.GetFileNameWithoutExtension(path) + ".*.gdfx").OrderByDescending(x => x).Select(x => new { file = x, kb = new FileInfo(x).Length / 1024 }).ToList<object>()
            : new List<object>();
        return J(new { file = path, backups = list });
    }

    [McpServerTool(Name = "gdfx_components", ReadOnly = true, Idempotent = true)]
    [Description("Catalog of the MTT component library used by gdfx_add: every type with its fields, palettes and status colours.")]
    public static string Catalog() => J(new
    {
        common = "x, y (px, relative to parent/card), name (optional, made unique), tooltip",
        types = new Dictionary<string, string>
        {
            ["text"] = "text, size=14, color, bold, w+align(left|center|right), wrap, font",
            ["rect"] = "w, h, fill, stroke, strokeWidth, radius",
            ["ellipse"] = "w, h, fill, stroke",
            ["line"] = "x1,y1,x2,y2, stroke, width",
            ["value"] = "source (tag or x= expression), decimals, unit, w=140, h=36, size=18, style=box(dark+cyan, read-only)|plain|entry, entry=true → white box with blue rounded frame, click-type-Enter writes",
            ["button"] = "label, action, palette, style=command|normal (default: command for write/toggle/set, else normal), confirm (text; default for command writes), w=140, h=44, size=15. " +
                         "action = {nav:file.gdfx, target?, aliases?} | {popup:file.gdfx, aliases:'#Dev=P101;', w, h, title} | {write:tag, value:'1'} | {toggle:tag, values:['1','0']} | " +
                         "{set:tag, valueType:String|Int32|Double|Boolean.., value} (use for strings) | {alias:'#Area=A1;'} | {close:true} | {back:true} | {login:true}. " +
                         "COMMAND = shadow + hover + press-down + confirm; NORMAL = flat + hover. Hover tag = localsim::<PAGE>_HOVER:Int64 (auto-numbered).",
            ["lamp"] = "source, size=24, mode=bool(on/off/flash/dim)|state(0-9 machine states, or custom states[]). Black outline + glass overlay.",
            ["status"] = "source (state number), w=120, h=28 → pill badge with state colour + CASE text; states[] = [{v,text,lamp,badge,badgeText,flashDim,badgeDim}] to override",
            ["bar"] = "source, min='0', max='100' (number or tag), orientation=vertical|horizontal, w, h, fill, back",
            ["trend"] = "TrendWorX chart: w, h, title, minutes (time span, default 60), pens=[{source: 'hh:\\Configuration\\<folder>:<tag>' (history) or any realtime point, label, unit, color, min, max}]",
            ["alarms"] = "AlarmWorX viewer (realtime, ack): w, h, source = alarm area e.g. 'ae:/Project/Area' (default all: 'ae:'), title",
            ["clock"] = "mode=TimeOnly|DateOnly|TimeAndDate|DateAndTime, format (e.g. 'HH:mm:ss'), size, color",
            ["dbgrid"] = "GridWorX table: source = db:Conn.Sp<@p=..> (gdx_register gives it), columns [{key, text?, type? Int32|Double|DateTime|Boolean, w?, format?, align?, visible?}], rowClick? {alias, column} sets #alias on row click, headerColor, rowHeight, size, sorting",
            ["dbchart"] = "GridWorX chart: source = db:Conn.Sp<..>, key = X column, series [{value, title?, plot? Bars|Line|Area|Spline, color?}], plot (default for all), mode Cluster (default)|Stack, legend, labels",
            ["card"] = "w=360, h=220, title, titleFill, children[] (coords relative to the card; title bar is 36 px)",
            ["group"] = "children[] (relative coords), w, h",
            ["nav"] = "items[{label,file,target?,palette?}], w=160, h=44, gap=8, orientation=horizontal|vertical, target, palette=BLUE",
            ["table"] = "rows[{tag,desc,source,unit,decimals?,state?}], rowH=36 → StackPanel: header + zebra rows (TAG/DESCRIPTION/VALUE/UNIT[/STATUS])",
            ["xaml"] = "xaml = raw XAML fragment using the display's prefixes (gwx:, gwxcmd:, icc:, s: ...); Names made unique",
        },
        palettes = Components.Palettes,
        states = Components.DefaultStates.Select(s => new { s.V, s.Text, s.Lamp, s.Badge }),
        rules = new[]
        {
            "RUN green / STOP red by default; projects that use RUN red / STOP green (pass states[]).",
            "Strings to localsim or GridWorX params: use action.set with valueType, not write.",
            "Expressions: nest IF only in ELSE; avoid ||.",
            "Every edit is validated with GraphWorX's reader and rolled back on error.",
        },
    });
}
