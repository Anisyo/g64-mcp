using System.ComponentModel;
using System.Text.Json;
using System.Text.RegularExpressions;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace G64Mcp;

[McpServerToolType]
public static class GdfxTools
{
    internal static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = false,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };
    static string J(object o) => JsonSerializer.Serialize(o, Json);

    static List<string> ExpandFiles(IEnumerable<string> paths, bool recursive)
    {
        var files = new List<string>();
        foreach (var p in paths)
        {
            if (Directory.Exists(p))
                files.AddRange(Directory.EnumerateFiles(p, "*.gdfx", recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly).Order());
            else if (File.Exists(p)) files.Add(Path.GetFullPath(p));
            else throw new FileNotFoundException("Not found: " + p);
        }
        return files;
    }

    [McpServerTool(Name = "g64_detect", ReadOnly = true, Idempotent = true)]
    [Description("List GENESIS64 installs on this PC (version, runtime, GraphWorX and Workbench_Server folders) and which one this server can load.")]
    public static string Detect() => J(new { installs = Ico.Detect(), server = "g64-mcp 0.1.0", runtime = Environment.Version.ToString() });

    [McpServerTool(Name = "gdfx_inspect", ReadOnly = true, Idempotent = true)]
    [Description("Summarise a GraphWorX .gdfx without loading ICONICS: FileVersion, size, layers, object types, points/tags used (DataSource + {{expression}} parts), global aliases <#..#>, local aliases <<..>>, linked displays, named objects, script presence. details=true lists everything.")]
    public static string Inspect(
        [Description("Absolute path of the .gdfx file")] string path,
        [Description("List all points, types and named objects instead of the top ones")] bool details = false)
        => J(GdfxInspector.Inspect(path, details));

    [McpServerTool(Name = "gdfx_find", ReadOnly = true, Idempotent = true)]
    [Description("Search element names and attribute values of .gdfx files (a file or a folder) with a regex, e.g. a tag path, alias or display name. Returns file, line, element, owning named object, attribute and value.")]
    public static string Find(
        [Description("Folder or .gdfx file")] string path,
        [Description(".NET regex, case-insensitive")] string pattern,
        [Description("Search sub-folders")] bool recursive = true,
        [Description("Max hits in total")] int max = 200)
    {
        var rx = new Regex(pattern, RegexOptions.IgnoreCase);
        var hits = new List<object>();
        var files = ExpandFiles(new[] { path }, recursive);
        foreach (var f in files)
        {
            hits.AddRange(GdfxInspector.Find(f, rx, max - hits.Count));
            if (hits.Count >= max) break;
        }
        return J(new { filesScanned = files.Count, hits = hits.Count, truncated = hits.Count >= max, results = hits });
    }

    [McpServerTool(Name = "gdfx_validate", ReadOnly = true, Idempotent = true)]
    [Description("Load .gdfx files with GraphWorX's own reader (XamlReaderEx), each in its own process with a timeout. Returns the same errors GraphWorX shows as 'Load Complete with Error(s)'. Accepts files and/or folders. Run this after every edit, before handing a display over.")]
    public static async Task<string> Validate(
        [Description("Files and/or folders")] string[] paths,
        [Description("Search sub-folders of folders")] bool recursive = false,
        [Description("Per-file timeout in seconds")] int timeoutSec = 60,
        [Description("Files loaded in parallel")] int parallel = 4,
        CancellationToken ct = default)
    {
        var files = ExpandFiles(paths, recursive);
        var results = new LoadResult[files.Count];
        await Parallel.ForEachAsync(Enumerable.Range(0, files.Count), new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, parallel), CancellationToken = ct },
            async (i, c) => results[i] = await WorkerHost.Run("validate", files[i], null, 0, timeoutSec, c));
        return J(new
        {
            files = files.Count,
            passed = results.Count(r => r.Ok),
            failed = results.Count(r => !r.Ok),
            results = results.Select(r => new { file = r.File, ok = r.Ok, root = r.Root, ms = r.Ms, errors = r.Errors, warnings = r.Warnings }),
        });
    }

    [McpServerTool(Name = "gdfx_preview", ReadOnly = true)]
    [Description("Render a .gdfx offline to PNG (GraphWorX reader + WPF render, no live data: values show as placeholders). Returns the image so you can check layout, plus load errors. Use after creating or editing a display.")]
    public static async Task<IEnumerable<ContentBlock>> Preview(
        [Description("Absolute path of the .gdfx file")] string path,
        [Description("Max width of the returned image in px (smaller = cheaper)")] int maxWidth = 1600,
        [Description("Where to save the PNG; default = %TEMP%\\g64-mcp\\<name>.png")] string? outPng = null,
        [Description("Timeout in seconds")] int timeoutSec = 90,
        CancellationToken ct = default)
    {
        var full = Path.GetFullPath(path);
        outPng ??= Path.Combine(Path.GetTempPath(), "g64-mcp", Path.GetFileNameWithoutExtension(full) + ".png");
        var r = await WorkerHost.Run("preview", full, outPng, maxWidth, timeoutSec, ct);
        var blocks = new List<ContentBlock>
        {
            new TextContentBlock { Text = J(new { file = r.File, ok = r.Ok, png = r.Png, size = $"{r.Width}x{r.Height}", errors = r.Errors, warnings = r.Warnings }) },
        };
        if (r.Png != null && File.Exists(r.Png))
            blocks.Add(ImageContentBlock.FromBytes(await File.ReadAllBytesAsync(r.Png, ct), "image/png"));
        return blocks;
    }
}
