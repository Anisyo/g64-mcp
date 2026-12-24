using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Win32;
using ModelContextProtocol.Server;

namespace G64Mcp;

public sealed class WbProfile
{
    public string Server { get; set; } = "";
    public string Database { get; set; } = "IcoUnifiedConfig";
    public string? User { get; set; }
    public string? Password { get; set; }
    public bool AllowWrite { get; set; }
    public string? Note { get; set; }
    /// <summary>v11 (default, providers of this PC) or v10 (.NET Framework worker g64-wb48.exe + WbDir)</summary>
    public string Version { get; set; } = "v11";
    /// <summary>Folder with the GENESIS64 provider DLLs (v10: copy of the server's Components folder)</summary>
    public string? WbDir { get; set; }
    /// <summary>Windows Credential Manager target holding the SQL login (cmdkey /generic:TARGET /user:U /pass:P)</summary>
    public string? CredTarget { get; set; }
    /// <summary>true: CredTarget is a Windows account on the SQL server's machine; the worker runs "netonly" with it and uses Windows auth</summary>
    public bool NetOnly { get; set; }
    /// <summary>sql_exec / db_build may write to DATA databases on this server (never the ICONICS config DB)</summary>
    public bool SqlWrite { get; set; }
    internal WbProfile WithDb(string db) { var c = (WbProfile)MemberwiseClone(); c.Database = db; return c; }
}

[McpServerToolType]
public static class WbTools
{
    static string J(object o) => JsonSerializer.Serialize(o, GdfxTools.Json);
    static readonly string AppDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "g64-mcp");
    static readonly string DataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "g64-mcp");
    static string ProfilesFile => Path.Combine(AppDir, "profiles.json");

    // ---------------- profiles ----------------
    static Dictionary<string, WbProfile> LoadProfiles()
    {
        if (File.Exists(ProfilesFile))
            return JsonSerializer.Deserialize<Dictionary<string, WbProfile>>(File.ReadAllText(ProfilesFile), GdfxTools.Json) ?? new();
        // first run: seed from the local SQL instances (read-only live DB, writable *_MCPTEST copy if present)
        var seed = new Dictionary<string, WbProfile>();
        try
        {
            using var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Microsoft SQL Server\Instance Names\SQL");
            var inst = k?.GetValueNames().FirstOrDefault();
            if (inst != null)
            {
                var server = inst == "MSSQLSERVER" ? "(local)" : $"(local)\\{inst}";
                seed["local"] = new WbProfile { Server = server, Database = "@active", AllowWrite = false, Note = "live config on this PC = the DB each module's runtime uses (FwxServer.config.json), read-only" };
                seed["local-test"] = new WbProfile { Server = server, Database = "IcoUnifiedConfig_MCPTEST", AllowWrite = true, Note = "test copy, writable" };
            }
        }
        catch { }
        SaveProfiles(seed);
        return seed;
    }

    static void SaveProfiles(Dictionary<string, WbProfile> p)
    {
        Directory.CreateDirectory(AppDir);
        File.WriteAllText(ProfilesFile, JsonSerializer.Serialize(p, GdfxTools.Json));
    }

    internal static WbProfile Profile(string name) =>
        LoadProfiles().TryGetValue(name, out var p) ? p : throw new ArgumentException($"No profile '{name}'. Profiles: {string.Join(", ", LoadProfiles().Keys)}. Add one with wb_profile.");

    // provider key → FwxServer.config.json DatabaseConfiguration key (which DB each module's runtime reads)
    static readonly Dictionary<string, string> FwxKey = new(StringComparer.OrdinalIgnoreCase)
    {
        ["gdx"] = "GRIDWORX", ["gas"] = "GASENGINE", ["assets"] = "ASSETCATALOG", ["frameworx"] = "FWXSERVER", ["alarms"] = "ALMS", ["alarms-ac"] = "ALMS",
        ["hh"] = "HHLOG", ["hh-ac"] = "HHLOG", ["melsec"] = "MELCO", ["modbus"] = "MODBUS", ["opcua"] = "OPCUA", ["bacnet"] = "BACNETSC", ["snmp"] = "SNMP64",
        ["iot"] = "IOT", ["udm"] = "DATAMANAGER", ["triggers"] = "TRIGGER", ["alerts"] = "ALERT", ["reports"] = "RWX64", ["scheduler"] = "SCHEDULEWORX",
        ["webservices"] = "ICOWEBSERVICES", ["alarm-logger"] = "ALML", ["security"] = "SECURITY", ["files"] = "FILE", ["hmi"] = "MOBILEHMI",
        ["bi"] = "BI", ["fdd"] = "ASSETCATALOG", ["bwx"] = "BWX64", ["cfswa"] = "CFSWA", ["las"] = "LASENGINE", ["mgx"] = "MERGEWORX", ["rcp"] = "RECIPES", ["prof"] = "PROF",
    };

    /// <summary>"@active" = the database the local FrameWorX runtime uses for this module (ProgramData\ICONICS\&lt;ver&gt;\Servers\FwxServer.config.json).</summary>
    /// <summary>g64 provider key -> Workbench ProviderID (IcoSetup.ADMIN_WbApplications.ProviderID)</summary>
    internal static readonly Dictionary<string, string> WbId = new(StringComparer.OrdinalIgnoreCase)
    {
        ["gdx"] = "GDXSVR", ["assets"] = "ASSETCATALOG", ["alarms"] = "ALMS", ["alarms-ac"] = "ALMSAC", ["alarm-logger"] = "ALML", ["alerts"] = "ALERT",
        ["hh"] = "HH", ["hh-ac"] = "HHAC", ["mgx"] = "MGX", ["melsec"] = "MELCO", ["opcua"] = "OPCUA", ["modbus"] = "MODBUS", ["bacnet"] = "BACNETSC",
        ["snmp"] = "SNMP", ["iot"] = "IOT", ["webservices"] = "WS", ["cfswa"] = "CFSWA", ["udm"] = "UDM", ["triggers"] = "TRG", ["reports"] = "RWX",
        ["scheduler"] = "SCHWX", ["gas"] = "GAS", ["las"] = "LAS", ["rcp"] = "RCP", ["prof"] = "PROF", ["frameworx"] = "FWX", ["security"] = "SEC",
        ["hmi"] = "MHMI", ["files"] = "FILE", ["bi"] = "BI", ["fdd"] = "FDD", ["bwx"] = "BWX",
    };

    /// <summary>Set by gdx_register / db_build / io_build so their inner wb_apply calls inherit allowInactiveProject.</summary>
    internal static readonly AsyncLocal<bool> AllowInactiveScope = new();

    internal sealed record ActiveProject(string Name, Dictionary<string, string> Catalogs, string[] Projects);

    static readonly Dictionary<string, (DateTime at, ActiveProject? ap)> ActiveCache = new();

    /// <summary>The project that is ACTIVE in Workbench (IcoSetup.ADMIN_WbAppProjectsRoot.ActiveProjectID) and the config DB of each module in it.
    /// v11 only (v10 has no IcoSetup project list) -> null. Cached 10 s.</summary>
    internal static ActiveProject? WorkbenchActive(WbProfile p)
    {
        if (p.Version == "v10") return null;
        lock (ActiveCache) if (ActiveCache.TryGetValue(p.Server, out var c) && (DateTime.UtcNow - c.at).TotalSeconds < 10) return c.ap;
        ActiveProject? ap = null;
        try
        {
            var conn = Conn(p.WithDb("IcoSetup"));
            var res = Worker(new JsonObject
            {
                ["op"] = "sql", ["conn"] = conn, ["rollback"] = true, ["maxRows"] = 500,
                ["batches"] = new JsonArray(
                    "SELECT p.Name, a.ProviderID, a.Catalog FROM ADMIN_WbAppProjectsRoot r JOIN ADMIN_WbAppProjects p ON p.ID = r.ActiveProjectID JOIN ADMIN_WbApplications a ON a.ParentID = p.ID",
                    "SELECT Name FROM ADMIN_WbAppProjects ORDER BY ID"),
            }, 60, CancellationToken.None).GetAwaiter().GetResult();
            var b = res["batches"]!.AsArray();
            var rows = b[0]?["resultSets"]?[0]?["rows"]?.AsArray();
            if (rows is { Count: > 0 })
                ap = new ActiveProject(rows[0]![0]!.GetValue<string>(),
                    rows.GroupBy(r => r![1]!.GetValue<string>(), StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First()![2]!.GetValue<string>(), StringComparer.OrdinalIgnoreCase),
                    b[1]?["resultSets"]?[0]?["rows"]?.AsArray().Select(r => r![0]!.GetValue<string>()).ToArray() ?? Array.Empty<string>());
        }
        catch { ap = null; }
        lock (ActiveCache) ActiveCache[p.Server] = (DateTime.UtcNow, ap);
        return ap;
    }

    /// <summary>Config DB of this provider in the active Workbench project (null = unknown).</summary>
    internal static string? ActiveDb(WbProfile p, string? provider)
    {
        var ap = WorkbenchActive(p);
        if (ap == null) return null;
        if (provider != null && WbId.TryGetValue(provider, out var id) && ap.Catalogs.TryGetValue(id, out var db)) return db;
        return ap.Catalogs.TryGetValue("FWX", out var f) ? f : ap.Catalogs.Values.FirstOrDefault(v => !v.Equals("IcoSetup", StringComparison.OrdinalIgnoreCase));
    }

    internal static string Db(WbProfile p, string? provider)
    {
        bool runtimeOnly = string.Equals(p.Database, "@runtime", StringComparison.OrdinalIgnoreCase);
        if (!runtimeOnly && !string.Equals(p.Database, "@active", StringComparison.OrdinalIgnoreCase)) return p.Database;
        if (!runtimeOnly && ActiveDb(p, provider) is { } wbDb) return wbDb; // the project ACTIVE IN WORKBENCH wins
        var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "ICONICS");
        var cfg = Directory.Exists(root) ? Directory.GetDirectories(root).OrderByDescending(d => double.TryParse(Path.GetFileName(d), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : 0)
            .Select(d => Path.Combine(d, "Servers", "FwxServer.config.json")).FirstOrDefault(File.Exists) : null;
        if (cfg == null) throw new InvalidOperationException("@active: no FwxServer.config.json on this PC; set the database name explicitly");
        var key = provider != null && FwxKey.TryGetValue(provider, out var k) ? k : "FWXSERVER";
        var m = System.Text.RegularExpressions.Regex.Match(File.ReadAllText(cfg), "\"" + key + "\"\\s*:\\s*\\{\\s*\"DataLinkFile\"\\s*:\\s*\"[^\"]*?initial catalog=([^;\"]+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        return m.Success ? m.Groups[1].Value : "IcoUnifiedConfig";
    }

    internal static JsonObject Conn(WbProfile p, string? provider = null)
    {
        var db = Db(p, provider);
        string user = p.User ?? "", pw = p.Password ?? "";
        if (p.CredTarget is { Length: > 0 } nt && p.NetOnly)
            return new() { ["server"] = p.Server, ["database"] = db, ["user"] = "", ["password"] = "", ["version"] = p.Version, ["wbDir"] = p.WbDir, ["netOnly"] = nt };
        if (p.CredTarget is { Length: > 0 } t2)
        {
            var t = t2;
            var c = WinCred.Read(t) ?? throw new InvalidOperationException($"Credential '{t}' not in Windows Credential Manager. Run: cmdkey /generic:{t} /user:<sqlUser> /pass");
            user = c.user; pw = c.password;
        }
        return new() { ["server"] = p.Server, ["database"] = db, ["user"] = user, ["password"] = pw, ["version"] = p.Version, ["wbDir"] = p.WbDir };
    }

    [McpServerTool(Name = "wb_active", ReadOnly = true, Idempotent = true)]
    [Description("Which project is ACTIVE in Workbench right now (v11: IcoSetup) and the config DB of every module in it, plus the DB each runtime module uses (FwxServer.config.json). " +
        "CALL THIS BEFORE CREATING ANYTHING in Workbench and tell the user the active project + DB you are about to write to.")]
    public static string Active(string profile = "local")
    {
        var p = Profile(profile);
        var ap = WorkbenchActive(p) ?? throw new InvalidOperationException("No active-project info (v10, or IcoSetup not reachable on " + p.Server + ").");
        var runtime = new Dictionary<string, string?>();
        foreach (var (key, fwx) in FwxKey)
        {
            try { runtime[key] = Db(p.WithDb("@runtime"), key); } catch { }
        }
        return J(new
        {
            server = p.Server, activeProject = ap.Name, projects = ap.Projects,
            modules = WbId.Where(kv => ap.Catalogs.ContainsKey(kv.Value)).ToDictionary(kv => kv.Key, kv => new { workbench = ap.Catalogs[kv.Value], runtime = runtime.GetValueOrDefault(kv.Key) }),
            mismatch = WbId.Where(kv => ap.Catalogs.ContainsKey(kv.Value) && runtime.GetValueOrDefault(kv.Key) is { } r && !r.Equals(ap.Catalogs[kv.Value], StringComparison.OrdinalIgnoreCase)).Select(kv => kv.Key),
        });
    }

    [McpServerTool(Name = "wb_profile")]
    [Description("Manage Workbench config-DB connection profiles (stored in %APPDATA%\\g64-mcp\\profiles.json). action=list|set|delete. " +
        "allowWrite=false (default) makes the profile read-only; writes to a live customer DB need allowWrite=true set explicitly by the user.")]
    public static string ProfileTool(string action = "list", string? name = null, string? server = null, string? database = null,
        string? user = null, string? password = null, bool? allowWrite = null, string? note = null,
        [Description("v11 (default) or v10")] string? version = null,
        [Description("Folder with the provider DLLs (needed for v10: copy of GENESIS64\\Components from the v10 server)")] string? wbDir = null,
        [Description("SQL login from Windows Credential Manager instead of user/password (user runs: cmdkey /generic:<target> /user:<u> /pass)")] string? credTarget = null,
        [Description("true = credTarget holds a WINDOWS account of the SQL machine (workgroup): run the worker netonly with it and use Windows auth")] bool? netOnly = null,
        [Description("true = sql_exec/db_build may create/alter tables and SPs in DATA databases on this server (the ICONICS config DB is always refused)")] bool? sqlWrite = null)
    {
        var all = LoadProfiles();
        switch (action)
        {
            case "set":
                if (name == null) throw new ArgumentException("name required");
                var p = all.TryGetValue(name, out var e) ? e : new WbProfile();
                if (server != null) p.Server = server;
                if (database != null) p.Database = database;
                if (user != null) p.User = user == "" ? null : user;
                if (password != null) p.Password = password == "" ? null : password;
                if (allowWrite != null) p.AllowWrite = allowWrite.Value;
                if (note != null) p.Note = note;
                if (version != null) p.Version = version.ToLowerInvariant() is "v10" or "10" ? "v10" : "v11";
                if (wbDir != null) p.WbDir = wbDir == "" ? null : wbDir;
                if (credTarget != null) p.CredTarget = credTarget == "" ? null : credTarget;
                if (netOnly != null) p.NetOnly = netOnly.Value;
                if (sqlWrite != null) p.SqlWrite = sqlWrite.Value;
                all[name] = p; SaveProfiles(all); break;
            case "delete":
                if (name != null) all.Remove(name); SaveProfiles(all); break;
        }
        return J(all.ToDictionary(k => k.Key, k => new { k.Value.Server, k.Value.Database, auth = k.Value.CredTarget != null ? (k.Value.NetOnly ? "windows-netonly:" : "credman:") + k.Value.CredTarget : k.Value.User == null ? "windows" : "sql:" + k.Value.User, k.Value.AllowWrite, k.Value.SqlWrite, k.Value.Note, k.Value.Version, k.Value.WbDir }));
    }

    // ---------------- worker ----------------
    internal static async Task<JsonObject> Worker(JsonObject req, int timeoutSec, CancellationToken ct)
    {
        var conn = req["conn"]!.AsObject();
        var v10 = conn["version"]?.GetValue<string>() == "v10";
        var exe = v10 ? Path.Combine(AppContext.BaseDirectory, "wb48", "g64-wb48.exe") : Environment.ProcessPath!;
        if (v10 && !File.Exists(exe)) throw new FileNotFoundException("v10 worker missing: " + exe);
        var psi = new ProcessStartInfo(exe, v10 ? "" : "--wb")
        {
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8, StandardInputEncoding = new UTF8Encoding(false),
        };
        if (conn["netOnly"]?.GetValue<string>() is { Length: > 0 } net) return await NetOnlyWorker(exe, v10, net, req, timeoutSec, ct);
        if (conn["wbDir"]?.GetValue<string>() is { Length: > 0 } wd) psi.Environment["G64_WB_DIR"] = wd;
        else if (v10) throw new InvalidOperationException("v10 profile needs wbDir (copy of the v10 server's GENESIS64\\Components folder). Set it with wb_profile.");
        using var p = Process.Start(psi)!;
        await p.StandardInput.WriteAsync(req.ToJsonString()); p.StandardInput.Close();
        var outTask = p.StandardOutput.ReadToEndAsync(ct); var errTask = p.StandardError.ReadToEndAsync(ct);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(timeoutSec));
        try { await p.WaitForExitAsync(cts.Token); }
        catch (OperationCanceledException) { try { p.Kill(true); } catch { } throw new TimeoutException($"Workbench worker timed out after {timeoutSec}s"); }
        var stdout = await outTask;
        var line = stdout.Split('\n').FirstOrDefault(l => l.StartsWith("@@WB "));
        if (line == null) throw new InvalidOperationException("Workbench worker gave no result. stderr: " + (await errTask)[..Math.Min(1500, (await errTask).Length)]);
        var res = JsonNode.Parse(line[5..])!.AsObject();
        if (res["ok"]?.GetValue<bool>() != true) throw new InvalidOperationException("Workbench: " + res["error"]);
        return res;
    }

    static async Task<JsonObject> NetOnlyWorker(string exe, bool v10, string credTarget, JsonObject req, int timeoutSec, CancellationToken ct)
    {
        var c = WinCred.Read(credTarget) ?? throw new InvalidOperationException($"Credential '{credTarget}' not in Windows Credential Manager.");
        var user = c.user; var domain = ".";
        if (user.Contains('\\')) { domain = user[..user.IndexOf('\\')]; user = user[(user.IndexOf('\\') + 1)..]; }
        else if (req["conn"]?["server"]?.GetValue<string>() is { } srv) domain = srv.Split(',', '\\')[0]; // local account on the server machine
        var tmp = Path.Combine(Path.GetTempPath(), "g64-mcp", "net-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmp);
        var reqFile = Path.Combine(tmp, "req.json"); var outFile = Path.Combine(tmp, "out.txt");
        await File.WriteAllTextAsync(reqFile, req.ToJsonString(), ct);
        try
        {
            var args = $"{(v10 ? "" : "--wb ")}--req \"{reqFile}\" --out \"{outFile}\"";
            var code = await NetOnly.Run(exe, args, domain, user, c.password, Path.GetDirectoryName(exe)!, timeoutSec, ct);
            if (!File.Exists(outFile)) throw new InvalidOperationException($"Workbench worker (netonly {domain}\\{user}) gave no result, exit {code}.");
            var res = JsonNode.Parse((await File.ReadAllTextAsync(outFile, ct))[5..])!.AsObject();
            if (res["ok"]?.GetValue<bool>() != true) throw new InvalidOperationException("Workbench: " + res["error"]);
            return res;
        }
        finally { try { Directory.Delete(tmp, true); } catch { } }
    }

    static string ProviderKeys => string.Join(", ", WbWorker.Providers.Select(p => p.Key));

    [McpServerTool(Name = "wb_scan", ReadOnly = true)]
    [Description("Developer: list every Workbench provider repository class found in the GENESIS64 folder (full type, dll, entities, storage version in this profile's DB).")]
    public static async Task<string> Scan(string profile = "local-test", [Description("true = don't touch the DB (list classes/entities only)")] bool noDb = false, CancellationToken ct = default) =>
        J(await Worker(new JsonObject { ["op"] = "scan", ["conn"] = Conn(Profile(profile)), ["noDb"] = noDb }, 600, ct));

    [McpServerTool(Name = "wb_providers", ReadOnly = true, Idempotent = true)]
    [Description("List the Workbench providers (modules) g64 can read/write: key, title, repository class.")]
    public static string Providers() => J(WbWorker.Providers.Select(p => new { p.Key, p.Title, menu = WbCatalog.Modules.FirstOrDefault(m => m.Key == p.Key)?.Menu, risk = WbCatalog.Modules.FirstOrDefault(m => m.Key == p.Key)?.Risk ?? "normal", repository = p.Type }));

    [McpServerTool(Name = "wb_info", ReadOnly = true)]
    [Description("Config DB overview through ICONICS's providers: storage version per module, entity types (table + CSV section name), roots, and optionally row counts.")]
    public static async Task<string> Info(string profile = "local", [Description("Provider keys; default all")] string[]? providers = null, bool counts = true, CancellationToken ct = default)
    {
        var prof = Profile(profile);
        var keys = providers ?? WbWorker.Providers.Select(p => p.Key).ToArray();
        JsonObject? r = null;
        // @active: modules can live in different DBs → one worker call per DB, results merged
        foreach (var grp in keys.GroupBy(k => Db(prof, k)))
        {
            var req = new JsonObject { ["op"] = "info", ["conn"] = Conn(prof, grp.First()), ["counts"] = counts, ["providers"] = new JsonArray(grp.Select(x => (JsonNode)x!).ToArray()) };
            var part = await Worker(req, 300, ct);
            foreach (var pr in part["providers"]!.AsArray()) pr!["database"] = grp.Key;
            if (r == null) r = part;
            else foreach (var pr in part["providers"]!.AsArray().ToList()) { part["providers"]!.AsArray().Remove(pr); r["providers"]!.AsArray().Add(pr); }
        }
        r ??= new JsonObject { ["providers"] = new JsonArray() };
        // compact: only entity types with rows, unless asking for one provider
        if (providers == null || providers.Length > 1)
            foreach (var pr in r["providers"]!.AsArray())
                if (pr!["entities"] is JsonArray ents)
                {
                    var keep = new JsonArray();
                    foreach (var e in ents.ToList()) if (e!["root"]!.GetValue<bool>() || (e["rows"] is JsonValue v && v.TryGetValue<int>(out var n) && n > 0)) keep.Add(e.DeepClone());
                    pr["entities"] = keep;
                }
        return r.ToJsonString(new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
    }

    [McpServerTool(Name = "wb_schema", ReadOnly = true)]
    [Description("Column schema of a provider's entity types straight from ICONICS's descriptors (works for empty tables): CSV section name, every property (name, db column, type, kind Id/Parent/Reference/Data, referenced entity). Use it to write wb_apply CSV for sections that have no rows yet.")]
    public static async Task<string> Schema(string provider, string profile = "local", [Description("Part of entity type / CSV section / table name")] string? entity = null, CancellationToken ct = default)
    {
        var req = new JsonObject { ["op"] = "schema", ["provider"] = provider, ["conn"] = Conn(Profile(profile), provider) };
        if (entity != null) req["entity"] = entity;
        var r = await Worker(req, 120, ct);
        return r.ToJsonString(new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
    }

    [McpServerTool(Name = "wb_list", ReadOnly = true)]
    [Description("Read configured items of one provider (e.g. gdx connections/data objects/commands, gas aliases, assets equipment/properties, alarms sources). entity = part of the entity type, table or CSV section name; filter = regex over the row JSON.")]
    public static async Task<string> List(string provider, string profile = "local", string? entity = null, string? filter = null, int max = 100, CancellationToken ct = default)
    {
        var req = new JsonObject { ["op"] = "list", ["provider"] = provider, ["conn"] = Conn(Profile(profile), provider), ["max"] = max };
        if (entity != null) req["entity"] = entity;
        if (filter != null) req["filter"] = filter;
        var r = await Worker(req, 300, ct);
        // drop empty entity types
        if (r["entities"] is JsonObject eo) foreach (var k in eo.Select(x => x.Key).ToList()) if (eo[k]!["count"]!.GetValue<int>() == 0) eo.Remove(k);
        return r.ToJsonString(new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
    }

    internal static async Task<(string dir, List<(string root, string file)> files, JsonArray raw)> Export(string profile, string provider, string dir, CancellationToken ct)
    {
        var r = await Worker(new JsonObject { ["op"] = "export", ["provider"] = provider, ["conn"] = Conn(Profile(profile), provider), ["outDir"] = dir }, 600, ct);
        var arr = r["files"]!.AsArray();
        var files = arr.Where(f => f!["file"] != null && f["bytes"]?.GetValue<long>() > 0).Select(f => (f!["root"]!.GetValue<string>(), f["file"]!.GetValue<string>())).ToList();
        return (dir, files, arr);
    }

    internal static Task<(string dir, List<(string root, string file)> files, JsonArray raw)> ExportInternal(string profile, string provider, CancellationToken ct) =>
        Export(profile, provider, NewDir("lookup", profile, provider), ct);

    internal static string NewDir(string kind, string profile, string provider) =>
        Path.Combine(DataDir, kind, SafeFs(profile), provider, DateTime.Now.ToString("yyyyMMdd-HHmmss"));

    static string SafeFs(string s) => string.Concat(s.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));

    [McpServerTool(Name = "wb_export", ReadOnly = true)]
    [Description("Export one provider exactly like Workbench Export (UTF-16 CSV per root) to %LOCALAPPDATA%\\g64-mcp\\exports\\... Returns the files and a section summary (type, columns, row count). Read the CSV files to see full content.")]
    public static async Task<string> ExportTool(string provider, string profile = "local", [Description("Output folder (default: app data exports)")] string? outDir = null, CancellationToken ct = default)
    {
        var (dir, files, raw) = await Export(profile, provider, outDir ?? NewDir("exports", profile, provider), ct);
        var summary = files.Select(f =>
        {
            var csv = IcoCsv.Load(f.file);
            return new { f.root, f.file, sections = csv.Sections.Where(s => s.Type != "VersionTable").Select(s => new { s.Type, rows = s.Rows.Count, columns = string.Join(",", s.Header) }) };
        });
        return J(new { dir, files = summary, skipped = raw.Where(f => f!["file"] == null || f["bytes"]?.GetValue<long>() == 0).Select(f => f!.ToJsonString()) });
    }

    [McpServerTool(Name = "wb_apply")]
    [Description("Add/update/remove Workbench items safely. csv = only the sections and rows you want (any subset of columns, header row required), e.g.\n" +
        "#Ico.GridWorX.BusinessEntities.DbDataObject\n{LocationPath},Name,Description,RefreshRate,RefreshType,Type,AssociatedDataSourceID\n\\SQL Server Connections\\Plant,Energy_Daily,daily kWh,60,2,0,\n" +
        "Flow: export current config → merge (match by {LocationPath}+Name) → diff. dryRun=true (default) stops there and shows the diff. dryRun=false (profile must allowWrite): snapshot saved, merged FULL file imported through ICONICS's importer (never a minimal file), then re-exported and verified. " +
        "remove = keys '\\Path\\Name' to delete, with everything under them (ImportModes=Delete). Use wb_export first to copy exact column names/values.")]
    public static async Task<string> Apply(string provider, string profile, [Description("Patch CSV (UTF-8 text)")] string? csv = null,
        [Description("Root for sections that don't exist yet (see wb_info roots)")] string? root = null,
        [Description("Items to delete: '\\LocationPath\\Name' or '{LocationPath}|Name'")] string[]? remove = null,
        bool dryRun = true,
        [Description("Required (true) to write Security or FrameWorX (risk high: a wrong change can lock users out or stop the server)")] bool confirmRisky = false,
        [Description("Writes are refused when the target DB is not the project ACTIVE in Workbench (except *_MCPTEST test copies). true = write anyway (only if the user asked for that inactive project)")] bool allowInactiveProject = false,
        CancellationToken ct = default)
    {
        var prof = Profile(profile);
        if (!dryRun && !confirmRisky && WbCatalog.Modules.Any(m => m.Key == provider && m.Risk == "high"))
            throw new InvalidOperationException($"'{provider}' is a high-risk module (see wb_guide). Show the dry-run diff to the user and pass confirmRisky=true only after they approve.");
        if (!dryRun && !prof.AllowWrite) throw new InvalidOperationException($"Profile '{profile}' is read-only ({Db(prof, provider)}). Ask the user before enabling writes: wb_profile action=set name={profile} allowWrite=true.");
        allowInactiveProject |= AllowInactiveScope.Value;
        var targetDb = Db(prof, provider);
        var wbActive = WorkbenchActive(prof);
        var activeDb = ActiveDb(prof, provider);
        bool isTestDb = targetDb.EndsWith("_MCPTEST", StringComparison.OrdinalIgnoreCase);
        if (!dryRun && activeDb != null && !isTestDb && !allowInactiveProject && !activeDb.Equals(targetDb, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"Target DB '{targetDb}' is NOT the project active in Workbench ('{wbActive!.Name}' -> {provider} in '{activeDb}'). " +
                "Tell the user which project is active and ask whether to write there (use a profile with database @active or that DB), or pass allowInactiveProject=true only if they want the inactive project.");
        var snapDir = NewDir("snapshots", profile, provider);
        var (_, files, _) = await Export(profile, provider, snapDir, ct);
        var csvs = files.ToDictionary(f => f.root, f => IcoCsv.Load(f.file));
        var touched = new HashSet<string>(); var changes = new List<IcoCsv.Change>(); var deletes = new Dictionary<string, IcoCsv>(); var touchedTypes = new Dictionary<string, HashSet<string>>();

        if (!string.IsNullOrWhiteSpace(csv))
        {
            var patch = IcoCsv.Parse(csv.Replace("\r\n", "\n").Replace("\n", "\r\n"));
            if (patch.Sections.Count == 0) throw new ArgumentException("csv has no '#Type' section");
            foreach (var sec in patch.Sections.Where(s => s.Type != "VersionTable"))
            {
                var hit = csvs.FirstOrDefault(kv => kv.Value.Find(sec.Type) != null);
                string r = hit.Key ?? root ?? (csvs.Count == 1 ? csvs.Keys.First() : throw new ArgumentException($"Section #{sec.Type} not in the current export; pass root (one of: {string.Join(", ", csvs.Keys)}, or an empty root from wb_info)."));
                if (!csvs.ContainsKey(r))
                {
                    // empty root: build a file with a VersionTable copied from another root of this provider
                    var vt = csvs.Values.Select(c => c.VersionTable).FirstOrDefault(v => v != null) ?? await VersionTableFor(profile, provider, ct);
                    var nf = new IcoCsv(); nf.Sections.Add(vt); csvs[r] = nf;
                }
                changes.AddRange(csvs[r].Merge(sec));
                touched.Add(r);
                (touchedTypes.TryGetValue(r, out var tt) ? tt : touchedTypes[r] = new()).Add(sec.Type);
            }
        }
        foreach (var key in remove ?? Array.Empty<string>())
        {
            var hitAny = false;
            foreach (var (r, c) in csvs)
            {
                if (!deletes.TryGetValue(r, out var del)) { del = new IcoCsv(); if (c.VersionTable != null) del.Sections.Add(c.VersionTable); deletes[r] = del; }
                var rm = c.Remove(key, del);
                if (rm.Count > 0) { changes.AddRange(rm); touched.Add(r); hitAny = true; }
            }
            if (!hitAny) changes.Add(new IcoCsv.Change("?", key, "not found", null));
        }
        var diff = changes.Where(c => c.Kind != "unchanged").ToList();
        var result = new Dictionary<string, object?>
        {
            ["profile"] = profile, ["database"] = targetDb, ["provider"] = provider, ["dryRun"] = dryRun,
            ["workbenchActiveProject"] = wbActive == null ? "unknown (v10 / no IcoSetup)" : $"{wbActive.Name} ({provider} -> {activeDb})",
            ["targetIsActiveProject"] = activeDb == null ? null : activeDb.Equals(targetDb, StringComparison.OrdinalIgnoreCase),
            ["summary"] = diff.GroupBy(c => c.Kind).ToDictionary(g => g.Key, g => g.Count()),
            ["changes"] = diff.Take(200).Select(c => new { c.Type, c.Key, c.Kind, c.Columns }),
            ["unchanged"] = changes.Count(c => c.Kind == "unchanged"),
            ["snapshot"] = snapDir,
        };
        if (dryRun || diff.Count == 0 || diff.All(c => c.Kind == "not found")) { result["note"] = dryRun ? "dry run: nothing written" : "nothing to change"; return J(result); }

        var importDir = Path.Combine(snapDir, "_import"); Directory.CreateDirectory(importDir);
        var imported = new List<object>();
        foreach (var r in touched)
        {
            var path = Path.Combine(importDir, r + ".csv");
            if (r == "_top" && touchedTypes.TryGetValue(r, out var types))
            {
                // root-less providers (MELSEC): import only the sections we changed (+ VersionTable), not the provider's system tables
                var part = new IcoCsv();
                part.Sections.AddRange(csvs[r].Sections.Where(x => types.Contains(x.Type)));
                if (csvs[r].VersionTable is { } v) part.Sections.Add(v);
                part.Save(path);
            }
            else csvs[r].Save(path);
            await Import(prof, provider, r, path, "CreateAndUpdate", ct);
            var entry = new Dictionary<string, object?> { ["root"] = r, ["file"] = path };
            if (deletes.TryGetValue(r, out var del) && del.Sections.Any(s => s.Type != "VersionTable" && s.Rows.Count > 0))
            {
                var dpath = Path.Combine(importDir, r + ".delete.csv");
                del.Save(dpath);
                await Import(prof, provider, r, dpath, "Delete", ct);
                entry["deleteFile"] = dpath;
            }
            imported.Add(entry);
        }
        // verify
        var (_, after, _) = await Export(profile, provider, NewDir("verify", profile, provider), ct);
        var afterCsv = after.ToDictionary(f => f.root, f => IcoCsv.Load(f.file));
        var failed = new List<string>();
        foreach (var c in diff)
        {
            // Names like "GdxCommand: 998" are ids that ICONICS reassigns on import -> match by location only
            var idLike = System.Text.RegularExpressions.Regex.IsMatch(c.Key, @"\|\w+: -?\d+$");
            var loc = c.Key.Split('|')[0];
            var present = afterCsv.Values.Any(f => f.Find(c.Type) is { } s && s.Rows.Any(row => idLike
                ? s.Key(row).Split('|')[0].Equals(loc, StringComparison.OrdinalIgnoreCase)
                : s.Key(row).Equals(c.Key, StringComparison.OrdinalIgnoreCase)));
            if (c.Kind == "remove" ? present : (c.Kind is "add" or "update") && !present) failed.Add($"{c.Kind} {c.Key}");
        }
        result["imported"] = imported;
        result["verified"] = failed.Count == 0;
        if (failed.Count > 0) result["verifyFailed"] = failed;
        result["undo"] = $"wb_restore provider={provider} profile={profile} snapshot={snapDir}";
        return J(result);
    }

    [McpServerTool(Name = "wb_restore")]
    [Description("Restore a provider to a snapshot taken by wb_apply: items added since are deleted (ImportModes=Delete), then the snapshot is imported over the rest. Profile must allowWrite.")]
    public static async Task<string> Restore(string provider, string profile, string snapshot, CancellationToken ct = default)
    {
        var prof = Profile(profile);
        if (!prof.AllowWrite) throw new InvalidOperationException($"Profile '{profile}' is read-only.");
        var files = Directory.EnumerateFiles(snapshot, "*.csv").Where(f => !f.Contains("_import")).ToList();
        if (files.Count == 0) throw new ArgumentException("no CSV files in snapshot");
        var before = NewDir("snapshots", profile, provider);
        var (_, cur, _) = await Export(profile, provider, before, ct);
        var done = new List<object>();
        foreach (var f in files)
        {
            var root = Path.GetFileNameWithoutExtension(f);
            int removed = 0;
            var curFile = cur.FirstOrDefault(c => c.root == root).file;
            if (curFile != null)
            {
                var del = IcoCsv.NewSince(IcoCsv.Load(curFile), IcoCsv.Load(f));
                removed = del.Sections.Where(s => s.Type != "VersionTable").Sum(s => s.Rows.Count);
                if (removed > 0)
                {
                    var dpath = Path.Combine(before, root + ".delete.csv");
                    del.Save(dpath);
                    await Import(prof, provider, root, dpath, "Delete", ct);
                }
            }
            await Import(prof, provider, root, f, "CreateAndUpdate", ct, deleteNonExistent: true);
            done.Add(new { root, removedItems = removed });
        }
        // roots that were EMPTY when the snapshot was taken have no file in it (export skips empty roots): everything under them now is new → delete
        var snapRoots = files.Select(f => Path.GetFileNameWithoutExtension(f)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var (root, curFile) in cur.Where(c => !snapRoots.Contains(c.root)).Select(c => (c.root, c.file)))
        {
            var del = IcoCsv.NewSince(IcoCsv.Load(curFile), new IcoCsv());
            var removed = del.Sections.Where(x => x.Type != "VersionTable").Sum(x => x.Rows.Count);
            if (removed == 0) continue;
            if (del.VersionTable == null && IcoCsv.Load(curFile).VersionTable is { } vt) del.Sections.Add(vt);
            var dpath = Path.Combine(before, root + ".delete.csv");
            del.Save(dpath);
            await Import(prof, provider, root, dpath, "Delete", ct);
            done.Add(new { root, removedItems = removed, note = "root was empty in the snapshot" });
        }
        return J(new { restored = snapshot, provider, profile, beforeRestoreSnapshot = before, roots = done });
    }

    /// <summary>VersionTable for a provider with nothing to export: IEVersion from another provider's export, SupportedVersion from this provider.</summary>
    static async Task<IcoCsv.Section> VersionTableFor(string profile, string provider, CancellationToken ct)
    {
        var info = await Worker(new JsonObject { ["op"] = "info", ["conn"] = Conn(Profile(profile), provider), ["providers"] = new JsonArray(provider), ["counts"] = false }, 120, ct);
        var sv = info["providers"]![0]!["supportedVersion"]?.GetValue<string>() ?? throw new InvalidOperationException("no supported version for " + provider);
        IcoCsv.Section? vt = null;
        // IEVersion (export-engine version) is the same for every provider of one install: take it from the first provider that has data
        foreach (var donor in new[] { "frameworx", "gas", "security", "assets", "alarms", "hh", "gdx", "udm" }.Where(d => d != provider))
        {
            try
            {
                var (_, files, _) = await ExportInternal(profile, donor, ct);
                vt = files.Select(f => IcoCsv.Load(f.file).VersionTable).FirstOrDefault(v => v != null);
            }
            catch { }
            if (vt != null) break;
        }
        if (vt == null) throw new InvalidOperationException("no VersionTable template (every donor provider is empty)");
        var n = new IcoCsv.Section { Type = vt.Type, Header = new List<string>(vt.Header) };
        var row = new List<string>(vt.Rows[0]);
        if (vt.Col("SupportedVersion") is int c and >= 0) row[c] = sv;
        if (vt.Col("Description") is int d and >= 0) row[d] = "";
        n.Rows.Add(row);
        return n;
    }

    static Task<JsonObject> Import(WbProfile prof, string provider, string root, string file, string mode, CancellationToken ct, bool deleteNonExistent = false) =>
        Worker(new JsonObject
        {
            ["op"] = "import", ["provider"] = provider, ["conn"] = Conn(prof, provider), ["allowWrite"] = prof.AllowWrite, ["mode"] = mode,
            ["deleteNonExistent"] = deleteNonExistent,
            ["files"] = new JsonArray(new JsonObject { ["root"] = root, ["file"] = file }),
        }, 900, ct);

    [McpServerTool(Name = "wb_snapshots", ReadOnly = true)]
    [Description("List snapshots kept by wb_apply/wb_restore for a profile/provider (newest first).")]
    public static string Snapshots(string provider, string profile = "local")
    {
        var d = Path.Combine(DataDir, "snapshots", SafeFs(profile), provider);
        return J(Directory.Exists(d) ? Directory.EnumerateDirectories(d).OrderByDescending(x => x).Take(30).ToList() : new List<string>());
    }
}
