using System.ComponentModel;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ModelContextProtocol.Server;

namespace G64Mcp;

/// <summary>
/// SQL data side of a SCADA project: tables + stored procedures in a DATA database (sql_query / sql_exec),
/// GridWorX registration of those SPs in Workbench (gdx_register), and the whole chain incl. a GraphWorX page (db_build).
/// </summary>
[McpServerToolType]
public static class DbTools
{
    static string J(object o) => JsonSerializer.Serialize(o, GdfxTools.Json);
    static readonly string DataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "g64-mcp");
    const string GdxRoot = @"\SQL Server Connections";

    // ---------------- SQL plumbing ----------------
    static JsonObject DataConn(string profile, string database)
    {
        var c = WbTools.Conn(WbTools.Profile(profile));
        c["database"] = database;
        return c;
    }

    internal static List<string> Batches(string sql) =>
        Regex.Split(sql.Replace("\r\n", "\n"), @"^[ \t]*GO[ \t]*(?:--[^\n]*)?$", RegexOptions.Multiline | RegexOptions.IgnoreCase)
            .Select(b => b.Trim()).Where(b => b.Length > 0 && !Regex.IsMatch(b, @"^(\s*--[^\n]*\n?)*\s*$")).ToList();

    static async Task<JsonObject> Run(string profile, string database, IEnumerable<string> batches, bool rollback, int maxRows, CancellationToken ct, bool stopOnError = true, int timeout = 120)
    {
        var req = new JsonObject
        {
            ["op"] = "sql", ["conn"] = DataConn(profile, database), ["batches"] = new JsonArray(batches.Select(b => (JsonNode)b!).ToArray()),
            ["rollback"] = rollback, ["maxRows"] = maxRows, ["stopOnError"] = stopOnError, ["timeout"] = timeout,
        };
        return await WbTools.Worker(req, timeout + 60, ct);
    }

    static string Lit(string s) => "N'" + s.Replace("'", "''") + "'";

    static async Task<List<JsonArray>> Rows(string profile, string database, string sql, CancellationToken ct)
    {
        var r = await Run(profile, database, new[] { sql }, true, 100000, ct);
        var b = r["batches"]![0]!;
        if (b["error"] is { } e) throw new InvalidOperationException($"SQL ({database}): {e}");
        return b["resultSets"]?[0]?["rows"]?.AsArray().Select(x => x!.AsArray()).ToList() ?? new();
    }

    /// <summary>The ICONICS configuration DB must never be touched with raw SQL.</summary>
    static async Task GuardNotConfig(string profile, string database, CancellationToken ct)
    {
        var rows = await Rows(profile, database, "SELECT COUNT(*) FROM sys.tables WHERE name IN ('IDSequences','GDX_Connections','GDX_DataObjects','AC_Equipment')", ct);
        if (rows.Count > 0 && rows[0][0]!.GetValue<long>() > 0)
            throw new InvalidOperationException($"'{database}' is an ICONICS configuration database: raw SQL is refused there. Change Workbench config with wb_apply / gdx_register.");
    }

    // ---------------- sql_query ----------------
    [McpServerTool(Name = "sql_query", ReadOnly = true)]
    [Description("Run SQL on a DATA database read-only: every batch runs inside one transaction that is always rolled back. " +
        "Use it to look at tables, test an SP (EXEC dbo.sp_x @year=2026), or check results before registering. Batches are split on GO lines.")]
    public static async Task<string> Query(
        [Description("SQL text")] string sql,
        [Description("Data database name (e.g. Plant_SCADA)")] string database,
        [Description("Profile for server + login (wb_profile)")] string profile = "local",
        int maxRows = 200, CancellationToken ct = default)
    {
        var r = await Run(profile, database, Batches(sql), true, maxRows, ct, false);
        return J(new { database, profile, rolledBack = true, batches = r["batches"] });
    }

    // ---------------- sql_exec ----------------
    static readonly Regex ModuleRx = new(@"\b(CREATE\s+OR\s+ALTER|CREATE|ALTER|DROP)\s+(PROC(?:EDURE)?|FUNCTION|VIEW|TRIGGER|TABLE)\s+(?:IF\s+EXISTS\s+)?((?:\[[^\]]+\]|[\w#]+)(?:\s*\.\s*(?:\[[^\]]+\]|\w+))?)", RegexOptions.IgnoreCase);

    static string StripComments(string sql) => Regex.Replace(Regex.Replace(sql, @"/\*.*?\*/", " ", RegexOptions.Singleline), @"--[^\n]*", " ");

    static string ObjName(string raw)
    {
        var parts = raw.Split('.').Select(p => p.Trim().Trim('[', ']')).ToList();
        return parts.Count == 1 ? "dbo." + parts[0] : parts[0] + "." + parts[1];
    }

    [McpServerTool(Name = "sql_exec")]
    [Description("Create/alter tables, stored procedures, functions and views in a DATA database (split on GO). " +
        "Safety: the profile needs sqlWrite=true; ICONICS config databases are refused; DROP TABLE / TRUNCATE / DELETE without WHERE need force=true; DROP DATABASE is refused. " +
        "Before running, every procedure/function/view/trigger the script changes or drops is scripted out to a restore.sql (objects that did not exist get DROP IF EXISTS), returned as 'undo' (run it with sql_exec file=...). " +
        "createDatabase=true creates the database first if it does not exist. dryRun=true only reports what would run.")]
    public static async Task<string> Exec(
        [Description("Data database name")] string database,
        [Description("SQL text (or use file)")] string? sql = null,
        [Description(".sql file(s) to run in order")] string[]? files = null,
        [Description("Profile for server + login; must have sqlWrite=true")] string profile = "local-test",
        bool createDatabase = false, bool force = false, bool dryRun = false, CancellationToken ct = default)
    {
        var r = await ExecInternal(database, sql, files, profile, createDatabase, force, dryRun, ct);
        return J(r);
    }

    internal static async Task<Dictionary<string, object?>> ExecInternal(string database, string? sql, string[]? files, string profile, bool createDatabase, bool force, bool dryRun, CancellationToken ct)
    {
        var prof = WbTools.Profile(profile);
        var text = new StringBuilder();
        if (sql != null) text.Append(sql).Append("\nGO\n");
        foreach (var f in files ?? Array.Empty<string>()) text.Append(File.ReadAllText(f)).Append("\nGO\n");
        var all = text.ToString();
        if (all.Trim().Length == 0) throw new ArgumentException("give sql or files");
        var bare = StripComments(all);
        if (Regex.IsMatch(bare, @"\bDROP\s+DATABASE\b", RegexOptions.IgnoreCase)) throw new InvalidOperationException("DROP DATABASE is refused.");
        var danger = new List<string>();
        foreach (Match m in Regex.Matches(bare, @"\b(DROP\s+TABLE|TRUNCATE\s+TABLE|DROP\s+SCHEMA)\b[^;\n]*", RegexOptions.IgnoreCase)) danger.Add(m.Value.Trim());
        foreach (Match m in Regex.Matches(bare, @"\bDELETE\s+(?:FROM\s+)?[\w\.\[\]#]+\s*(?:;|$)", RegexOptions.IgnoreCase | RegexOptions.Multiline)) danger.Add(m.Value.Trim() + " (no WHERE)");
        // a DROP TABLE right after CREATE of the same temp table (#x) is harmless
        danger.RemoveAll(d => d.Contains('#'));
        var batches = Batches(all);
        var res = new Dictionary<string, object?> { ["profile"] = profile, ["server"] = prof.Server, ["database"] = database, ["batches"] = batches.Count, ["dryRun"] = dryRun };
        if (danger.Count > 0 && !force) { res["refused"] = "destructive statements need force=true"; res["statements"] = danger; return res; }

        var mods = ModuleRx.Matches(bare).Select(m => (verb: Regex.Replace(m.Groups[1].Value.ToUpperInvariant(), @"\s+", " "), kind: m.Groups[2].Value.ToUpperInvariant().StartsWith("PROC") ? "PROCEDURE" : m.Groups[2].Value.ToUpperInvariant(), name: ObjName(m.Groups[3].Value)))
            .Where(m => !m.name.Contains('#')).GroupBy(m => m.name, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).ToList();
        res["objects"] = mods.Select(m => $"{m.verb} {m.kind} {m.name}").ToList();
        if (dryRun) { res["note"] = "dry run: nothing executed"; return res; }
        if (!prof.SqlWrite) throw new InvalidOperationException($"Profile '{profile}' has sqlWrite=false. Ask the user, then: wb_profile action=set name={profile} sqlWrite=true.");

        // database
        var exists = await Rows(profile, "master", $"SELECT DB_ID({Lit(database)})", ct);
        if (exists.Count == 0 || exists[0][0] == null)
        {
            if (!createDatabase) throw new InvalidOperationException($"Database '{database}' does not exist on {prof.Server}. Pass createDatabase=true to create it.");
            var c = await Run(profile, "master", new[] { $"CREATE DATABASE [{database.Replace("]", "]]")}]" }, false, 10, ct);
            if (c["hadError"]!.GetValue<bool>()) throw new InvalidOperationException("CREATE DATABASE failed: " + c["batches"]![0]!["error"]);
            res["createdDatabase"] = true;
        }
        await GuardNotConfig(profile, database, ct);

        // snapshot: definitions of modules the script changes, DROP IF EXISTS for ones it creates
        var snapDir = Path.Combine(DataDir, "snapshots", "sql", profile.Replace('\\', '_'), database, DateTime.Now.ToString("yyyyMMdd-HHmmss"));
        if (mods.Count > 0)
        {
            var q = string.Join("\nUNION ALL ", mods.Select(m => $"SELECT {Lit(m.name)}, OBJECT_ID({Lit(m.name)}), OBJECT_DEFINITION(OBJECT_ID({Lit(m.name)}))"));
            var defs = await Rows(profile, database, q, ct);
            var restore = new StringBuilder($"-- g64 sql_exec snapshot {DateTime.Now:yyyy-MM-dd HH:mm:ss} of [{database}] before the change\n");
            var notes = new List<string>();
            foreach (var m in mods)
            {
                var row = defs.FirstOrDefault(d => string.Equals(d[0]!.GetValue<string>(), m.name, StringComparison.OrdinalIgnoreCase));
                bool existed = row?[1] != null;
                var def = row?[2]?.GetValue<string>();
                if (m.kind == "TABLE")
                {
                    if (!existed) restore.Append($"DROP TABLE IF EXISTS {m.name};\nGO\n");
                    else if (m.verb != "CREATE") notes.Add($"table {m.name} existed: its data/schema is NOT in the snapshot");
                    continue;
                }
                if (!existed) { restore.Append($"DROP {m.kind} IF EXISTS {m.name};\nGO\n"); continue; }
                if (def == null) { notes.Add($"{m.name}: definition not readable (encrypted?)"); continue; }
                restore.Append(Regex.Replace(def.Trim(), @"^\s*CREATE\s+(OR\s+ALTER\s+)?", "CREATE OR ALTER ", RegexOptions.IgnoreCase)).Append("\nGO\n");
            }
            Directory.CreateDirectory(snapDir);
            File.WriteAllText(Path.Combine(snapDir, "restore.sql"), restore.ToString(), new UTF8Encoding(true));
            File.WriteAllText(Path.Combine(snapDir, "applied.sql"), all, new UTF8Encoding(true));
            res["undo"] = $"sql_exec database={database} profile={profile} files=[\"{Path.Combine(snapDir, "restore.sql")}\"]";
            if (notes.Count > 0) res["snapshotNotes"] = notes;
        }

        var run = await Run(profile, database, batches, false, 50, ct);
        var outB = run["batches"]!.AsArray();
        res["ok"] = !run["hadError"]!.GetValue<bool>();
        res["executed"] = outB.Count;
        var errs = outB.Where(b => b!["error"] != null).Select(b => new { batch = b!["batch"]!.GetValue<int>(), error = b["error"]!.GetValue<string>(), sql = Head(batches[b["batch"]!.GetValue<int>()]) }).ToList();
        if (errs.Count > 0) { res["errors"] = errs; res["stoppedAt"] = errs[0].batch; }
        var sets = outB.Where(b => b!["resultSets"] != null).Select(b => new { batch = b!["batch"]!.GetValue<int>(), resultSets = b["resultSets"] }).Take(5).ToList();
        if (sets.Count > 0) res["results"] = sets;
        return res;
    }

    static string Head(string s) { var l = s.Split('\n').Select(x => x.Trim()).FirstOrDefault(x => x.Length > 0 && !x.StartsWith("--")) ?? ""; return l.Length > 120 ? l[..120] + "…" : l; }

    // ---------------- describe ----------------
    internal sealed record Par(string Name, string SqlType, int Ado, int MaxLen, bool Output);
    internal sealed record Col(string Name, string SqlType, int Ado, int Length, string? BuiltIn);
    internal sealed record SpInfo(string Name, string Schema, List<Par> Params, List<Col> Cols, string? DescribeError, List<string> Warnings);

    /// <summary>SQL type → (ADOType, Length in bytes) as Workbench writes them.</summary>
    static (int ado, int len) Ado(string typeName, int maxLength, int precision)
    {
        var t = typeName.Split('(')[0].Trim().ToLowerInvariant();
        int L(int ml) => ml < 0 ? int.MaxValue : ml;
        return t switch
        {
            "nvarchar" or "nchar" or "sysname" => (130, L(maxLength)),
            "ntext" or "xml" => (130, int.MaxValue),
            "varchar" or "char" => (129, L(maxLength)),
            "text" => (129, int.MaxValue),
            "decimal" or "numeric" => (14, precision <= 9 ? 5 : precision <= 19 ? 9 : precision <= 28 ? 13 : 17),
            "money" or "smallmoney" => (6, 8),
            "int" => (3, 4), "smallint" => (2, 2), "tinyint" => (17, 1), "bigint" => (20, 8), "bit" => (11, 1),
            "float" => (5, 8), "real" => (4, 4),
            "datetime" or "smalldatetime" or "datetime2" => (7, 8), "datetimeoffset" => (7, 8),
            "date" => (133, 3), "time" => (145, 5),
            "uniqueidentifier" => (72, 16),
            "varbinary" or "binary" or "image" or "timestamp" or "rowversion" => (128, L(maxLength)),
            _ => (130, L(maxLength)),
        };
    }

    static string? BuiltIn(int ado) => ado switch
    {
        3 or 2 or 17 => "Int32", 20 => "Int64", 5 or 4 => "Double", 14 or 6 => "Decimal", 7 or 133 => "DateTime", 11 => "Boolean", 145 => "TimeSpan", _ => null,
    };
    internal static bool IsNumeric(int ado) => ado is 2 or 3 or 4 or 5 or 6 or 14 or 17 or 20;
    internal static bool IsText(int ado) => ado is 129 or 130 or 72;

    internal static async Task<List<SpInfo>> Describe(string profile, string database, IEnumerable<string> names, CancellationToken ct)
    {
        var list = new List<SpInfo>();
        foreach (var raw in names)
        {
            var full = ObjName(raw);
            var schema = full.Split('.')[0]; var name = full.Split('.')[1];
            var pars = (await Rows(profile, database,
                $"SELECT p.name, TYPE_NAME(p.user_type_id), p.max_length, p.precision, p.is_output FROM sys.parameters p WHERE p.object_id = OBJECT_ID({Lit(full)}) AND p.parameter_id > 0 ORDER BY p.parameter_id", ct))
                .Select(r =>
                {
                    var (a, _) = Ado(r[1]!.GetValue<string>(), (int)r[2]!.GetValue<long>(), (int)r[3]!.GetValue<long>());
                    int ml = (int)r[2]!.GetValue<long>();
                    int max = a == 130 ? (ml < 0 ? 0 : ml / 2) : a == 129 ? Math.Max(0, ml) : 0;
                    return new Par(r[0]!.GetValue<string>(), r[1]!.GetValue<string>(), a, max, r[4]!.GetValue<bool>());
                }).ToList();
            var obj = await Rows(profile, database, $"SELECT OBJECT_ID({Lit(full)}), (SELECT type FROM sys.objects WHERE object_id = OBJECT_ID({Lit(full)}))", ct);
            if (obj.Count == 0 || obj[0][0] == null) { list.Add(new SpInfo(name, schema, pars, new(), $"{full} not found in {database}", new())); continue; }
            var cols = new List<Col>(); string? err = null; var warn = new List<string>();
            var r = await Run(profile, database, new[] { $"EXEC sp_describe_first_result_set {Lit("EXEC " + full)}" }, true, 1000, ct, false);
            var b = r["batches"]![0]!;
            if (b["error"] is { } e) err = e.GetValue<string>();
            else if (b["resultSets"]?[0] is { } set)
            {
                var hdr = set["columns"]!.AsArray().Select(x => x!.GetValue<string>()).ToList();
                int iN = hdr.IndexOf("name"), iT = hdr.IndexOf("system_type_name"), iL = hdr.IndexOf("max_length"), iP = hdr.IndexOf("precision"), iH = hdr.IndexOf("is_hidden");
                foreach (var row in set["rows"]!.AsArray().Select(x => x!.AsArray()))
                {
                    if (row[iH]?.GetValue<bool>() == true) continue;
                    var nm = row[iN]?.GetValue<string>();
                    var st = row[iT]!.GetValue<string>();
                    if (string.IsNullOrEmpty(nm)) { warn.Add("a result column has no name: give every column an alias"); continue; }
                    var (a, l) = Ado(st, (int)row[iL]!.GetValue<long>(), (int)row[iP]!.GetValue<long>());
                    if (a == 14) warn.Add($"{nm} is {st}: GraphWorX ignores DecimalPlaces on DECIMAL — return FLOAT for screen values");
                    if (st.StartsWith("datetime2", StringComparison.OrdinalIgnoreCase)) warn.Add($"{nm} is datetime2: return DATETIME for screens");
                    cols.Add(new Col(nm, st, a, l, BuiltIn(a)));
                }
            }
            if (err == null && cols.Count == 0 && obj[0][1]?.GetValue<string>()?.Trim() == "P" && !name.StartsWith("sp_cfg_", StringComparison.OrdinalIgnoreCase))
                warn.Add("no result set found (SP returns nothing?)");
            list.Add(new SpInfo(name, schema, pars, cols, err, warn));
        }
        return list;
    }

    static async Task<List<string>> ResolveNames(string profile, string database, IEnumerable<string> patterns, CancellationToken ct)
    {
        var res = new List<string>();
        foreach (var p in patterns)
        {
            var name = p.Split(':')[0].Trim();
            if (!name.Contains('*') && !name.Contains('%')) { res.Add(name); continue; }
            var like = name.Replace("[", "[[]").Replace("_", "[_]").Replace("*", "%");
            var rows = await Rows(profile, database, $"SELECT s.name + '.' + o.name FROM sys.objects o JOIN sys.schemas s ON s.schema_id = o.schema_id WHERE o.type IN ('P') AND o.name LIKE {Lit(like.Contains('.') ? like.Split('.')[1] : like)} ORDER BY o.name", ct);
            res.AddRange(rows.Select(r => r[0]!.GetValue<string>()));
        }
        return res.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    // ---------------- gdx_register ----------------
    internal sealed record Reg(string Sp, int Refresh, bool Manipulator);

    static Reg ParseReg(string s, Dictionary<string, Reg> explicitMap)
    {
        var parts = s.Split(':');
        var name = ObjName(parts[0].Trim()).Split('.')[1];
        int refresh = parts.Length > 1 && int.TryParse(parts[1], out var r) ? r : 60;
        bool dm = parts.Length > 2 ? parts[2].Trim().ToLowerInvariant() is "dm" or "manipulator" or "write"
            : name.StartsWith("sp_cfg_", StringComparison.OrdinalIgnoreCase) || name.StartsWith("sp_set_", StringComparison.OrdinalIgnoreCase) || name.StartsWith("sp_write_", StringComparison.OrdinalIgnoreCase);
        return explicitMap.TryGetValue(name, out var e) ? e : new Reg(name, refresh, dm);
    }

    [McpServerTool(Name = "gdx_register")]
    [Description("Register stored procedures of a DATA database in GridWorX (Workbench > Data Connectivity > Databases), the same as Workbench's 'read the procedure': " +
        "parameters (@RETURN_VALUE + inputs) and result columns are read from SQL (sys.parameters + sp_describe_first_result_set), " +
        "the connection is created if missing (connection string copied from an existing GridWorX connection with Initial Catalog changed, else built), " +
        "data objects/commands/parameters/schema columns are upserted and parameters/columns the SP no longer has are removed. " +
        "sps: 'sp_name', 'sp_name:300' (refresh s), 'sp_name:60:dm' (data manipulator = write SP; sp_cfg_*/sp_set_*/sp_write_* are manipulators by default), wildcards 'sp_page_*'. " +
        "Writes through wb_apply (snapshot, ICONICS import, verify); dryRun=true (default) shows the diff. Returns a ready db: tag per SP.")]
    public static async Task<string> Register(
        [Description("Data database holding the SPs")] string database,
        [Description("GridWorX connection name = the db: prefix (db:<connection>.<sp>)")] string connection,
        [Description("SP names / patterns")] string[] sps,
        [Description("Workbench profile (config DB, needs allowWrite to write)")] string profile = "local-test",
        [Description("Profile used to read the SPs (server + login of the data DB); default = profile")] string? sqlProfile = null,
        [Description("Connection string for a NEW connection (default: copied from an existing one, Initial Catalog = database)")] string? connectionString = null,
        [Description("Remove data objects under this connection that are not in sps")] bool prune = false,
        bool dryRun = true, [Description("Write even though the target DB is not the project active in Workbench (only if the user asked for that project)")] bool allowInactiveProject = false, CancellationToken ct = default)
    {
        WbTools.AllowInactiveScope.Value = allowInactiveProject;
        var r = await RegisterInternal(database, connection, sps, profile, sqlProfile, connectionString, prune, dryRun, ct);
        return J(r.result);
    }

    internal static async Task<(Dictionary<string, object?> result, List<SpInfo> infos, List<Reg> regs)> RegisterInternal(string database, string connection, string[] sps, string profile, string? sqlProfile, string? connectionString, bool prune, bool dryRun, CancellationToken ct, Dictionary<string, Reg>? explicitMap = null)
    {
        sqlProfile ??= profile;
        explicitMap ??= new(StringComparer.OrdinalIgnoreCase);
        var names = await ResolveNames(sqlProfile, database, sps, ct);
        if (names.Count == 0) throw new ArgumentException("no SP matched " + string.Join(", ", sps));
        var regs = names.Select(n => ParseReg(sps.FirstOrDefault(s => s.Split(':')[0].Trim().Equals(n, StringComparison.OrdinalIgnoreCase)) is { } given && given.Contains(':') ? n + given[given.IndexOf(':')..] : n, explicitMap)).ToList();
        var infos = await Describe(sqlProfile, database, regs.Select(x => x.Sp), ct);
        var missing = infos.Where(i => i.DescribeError?.Contains("not found") == true).Select(i => i.Name).ToList();
        if (missing.Count > 0) throw new ArgumentException($"not found in {database}: {string.Join(", ", missing)}");

        // current GridWorX config
        var (_, files, _) = await WbTools.Export(profile, "gdx", WbTools.NewDir("lookup", profile, "gdx"), ct);
        var cur = files.Select(f => IcoCsv.Load(f.file)).ToList();
        IcoCsv.Section? Sec(string t) => cur.Select(c => c.Find("Ico.GridWorX.BusinessEntities." + t)).FirstOrDefault(s => s != null);
        var conns = Sec("DbConnection"); var cmds = Sec("DbCommand"); var pdefs = Sec("DbParameterDef"); var scols = Sec("DbSchemaColumn"); var objs = Sec("DbDataObject");
        string V(IcoCsv.Section s, List<string> row, string col) => s.Col(col) is int i and >= 0 && i < row.Count ? row[i] : "";
        var connPath = GdxRoot + "\\" + connection;
        bool connExists = conns?.Rows.Any(r => V(conns, r, "Name").Equals(connection, StringComparison.OrdinalIgnoreCase) && V(conns, r, "{LocationPath}").TrimStart('\\').Equals(GdxRoot.TrimStart('\\'), StringComparison.OrdinalIgnoreCase)) == true;
        var notes = new List<string>();

        var sb = new StringBuilder();
        void Section(string type, string header, IEnumerable<string[]> rows)
        {
            var rl = rows.ToList(); if (rl.Count == 0) return;
            sb.Append('#').Append("Ico.GridWorX.BusinessEntities.").Append(type).Append("\r\n").Append(header).Append("\r\n");
            foreach (var r in rl) sb.Append(string.Join(",", r.Select(Q))).Append("\r\n");
            sb.Append("\r\n");
        }
        if (!connExists || connectionString != null)
        {
            var prof = WbTools.Profile(profile);
            var cs = connectionString;
            if (cs == null)
            {
                var tmpl = conns?.Rows.Select(r => V(conns, r, "ConnectionString")).FirstOrDefault(s => Regex.IsMatch(s, "Initial Catalog=", RegexOptions.IgnoreCase));
                if (tmpl != null) { cs = Regex.Replace(tmpl, @"Initial Catalog=[^;]*", "Initial Catalog=" + database, RegexOptions.IgnoreCase); notes.Add("connection string copied from an existing GridWorX connection (Initial Catalog changed)"); }
                else
                {
                    var sqlP = WbTools.Profile(sqlProfile);
                    var server = sqlP.Server;
                    bool local = Regex.IsMatch(server, @"^(\(local\)|\.|localhost|127\.0\.0\.1)", RegexOptions.IgnoreCase) || server.StartsWith(Environment.MachineName, StringComparison.OrdinalIgnoreCase);
                    var ds = local ? server : "(local)";
                    if (!local) notes.Add($"Data Source set to (local): the SQL server {server} is assumed to be the GENESIS64 server itself — pass connectionString if not");
                    var provider = prof.Version == "v10" ? "SQLNCLI11.1" : "MSOLEDBSQL";
                    cs = $"Data Source={ds}; Initial Catalog={database}; Integrated Security=SSPI; Provider={provider}; TrustServerCertificate=True";
                    notes.Add("Integrated Security: the FrameWorX service account needs a login on that SQL server with access to " + database);
                }
            }
            Section("DbConnection", "{LocationPath},Name,ConnectionString,ConnectionTimeout,Description,ServerType", new[] { new[] { GdxRoot, connection, cs!, "60", "", "0" } });
        }

        var objRows = new List<string[]>(); var cmdRows = new List<string[]>(); var parRows = new List<string[]>(); var colRows = new List<string[]>();
        var remove = new List<string>();
        foreach (var (reg, info) in regs.Zip(infos))
        {
            var objPath = connPath + "\\" + reg.Sp;
            int qtype = reg.Manipulator ? 4 : 0, type = reg.Manipulator ? 1 : 0;
            objRows.Add(new[] { connPath, reg.Sp, "", reg.Refresh.ToString(CultureInfo.InvariantCulture), "0", type.ToString(), "" });
            bool Under(IcoCsv.Section s, List<string> row, string path) => V(s, row, "{LocationPath}").TrimStart('\\').Equals(path.TrimStart('\\'), StringComparison.OrdinalIgnoreCase);
            var oldCmd = cmds?.Rows.FirstOrDefault(r => Under(cmds, r, objPath));
            var cmdName = oldCmd != null ? V(cmds!, oldCmd, "Name") : "GdxCommand: 1";
            cmdRows.Add(new[] { objPath, qtype.ToString(), $"{info.Schema}.{reg.Sp}", reg.Manipulator ? "60" : "10", "4", "", "2", cmdName });
            var ppath = objPath + "\\" + qtype;
            var want = new List<string[]> { new[] { ppath, "@RETURN_VALUE", "3", "", "6", "False", "False", "0", "1", "-1" } };
            int ord = 2;
            foreach (var p in info.Params) want.Add(new[] { ppath, p.Name, p.Ado.ToString(), "", p.Output ? "3" : "1", "False", "False", p.MaxLen.ToString(), (ord++).ToString(), "-1" });
            parRows.AddRange(want);
            var wantCols = reg.Manipulator ? new List<string[]>() : info.Cols.Select((c, i) => new[] { ppath, c.Name, c.Ado.ToString(), "0", "False", "False", "False", "True", c.Length.ToString(), (i + 1).ToString() }).ToList();
            colRows.AddRange(wantCols);
            // stale rows (SP changed): parameters / columns the SP no longer has, anything under the other QueryType
            foreach (var (sec, keep) in new[] { (pdefs, want), (scols, wantCols) })
                if (sec != null)
                    foreach (var row in sec.Rows.Where(r => V(sec, r, "{LocationPath}").TrimStart('\\').StartsWith(objPath.TrimStart('\\') + "\\", StringComparison.OrdinalIgnoreCase)))
                        if (!Under(sec, row, ppath) || !keep.Any(k => k[1].Equals(V(sec, row, "Name"), StringComparison.Ordinal)))
                            remove.Add(V(sec, row, "{LocationPath}") + "|" + V(sec, row, "Name"));
        }
        if (prune && objs != null)
            foreach (var row in objs.Rows.Where(r => V(objs, r, "{LocationPath}").TrimStart('\\').Equals(connPath.TrimStart('\\'), StringComparison.OrdinalIgnoreCase)))
                if (!regs.Any(g => g.Sp.Equals(V(objs, row, "Name"), StringComparison.OrdinalIgnoreCase)))
                    remove.Add(V(objs, row, "{LocationPath}") + "|" + V(objs, row, "Name"));

        Section("DbDataObject", "{LocationPath},Name,Description,RefreshRate,RefreshType,Type,AssociatedDataSourceID", objRows);
        Section("DbCommand", "{LocationPath},QueryType,CommandText,CommandTimeout,CommandType,ConfigurationBlob,ConfigurationType,Name", cmdRows);
        Section("DbParameterDef", "{LocationPath},Name,ADOType,Description,Direction,FixedLength,IsLong,MaxLength,Ordinal,SourceColumnOrdinal", parRows);
        Section("DbSchemaColumn", "{LocationPath},Name,ADOType,ColumnFlags,IsFixedLength,IsLong,IsPrimaryKey,IsWritable,Length,Ordinal", colRows);

        var apply = JsonNode.Parse(await WbTools.Apply("gdx", profile, sb.ToString(), root: "GdxConnectionsRoot", remove: remove.Count > 0 ? remove.ToArray() : null, dryRun: dryRun, ct: ct))!.AsObject();
        var result = new Dictionary<string, object?>
        {
            ["profile"] = profile, ["configDb"] = apply["database"]?.GetValue<string>(), ["dataDb"] = database, ["connection"] = connection, ["newConnection"] = !connExists,
            ["dryRun"] = dryRun, ["summary"] = apply["summary"], ["verified"] = apply["verified"], ["verifyFailed"] = apply["verifyFailed"], ["undo"] = apply["undo"],
            ["objects"] = regs.Zip(infos).Select(x => new
            {
                sp = x.First.Sp, kind = x.First.Manipulator ? "manipulator" : "source", refresh = x.First.Refresh,
                parameters = x.Second.Params.Select(p => $"{p.Name} {p.SqlType}"),
                columns = x.First.Manipulator ? null : x.Second.Cols.Select(c => $"{c.Name} {c.SqlType}"),
                tag = TagFor(connection, x.First, x.Second, null) + (x.First.Manipulator ? ".@@Execute" : x.Second.Cols.Count > 0 ? $"[{x.Second.Cols[0].Name}][0]" : ""),
                warnings = x.Second.Warnings.Count > 0 ? x.Second.Warnings : null, describeError = x.Second.DescribeError,
            }),
        };
        if (notes.Count > 0) result["notes"] = notes;
        if (apply["note"] is { } n) result["note"] = n.GetValue<string>();
        if (!dryRun) result["hint"] = "GridWorX picks up config changes after a short while; if a changed object stays '*' in runtime, restart the ICONICS FrameWorX Server service (elevated).";
        return (result, infos, regs);
    }

    static string Q(string f) => f.IndexOfAny(new[] { ',', '"', '\r', '\n' }) >= 0 ? "\"" + f.Replace("\"", "\"\"") + "\"" : f;

    /// <summary>db:Conn.Sp&lt;@a=1, @b='x'&gt; — strings/dates quoted, numbers bare (unset params are left out: GridWorX sends NULL).</summary>
    internal static string TagFor(string connection, Reg reg, SpInfo info, Dictionary<string, string>? values)
    {
        var ps = new List<string>();
        foreach (var p in info.Params)
        {
            string? v = null;
            if (values != null && (values.TryGetValue(p.Name, out var x) || values.TryGetValue(p.Name.TrimStart('@'), out x))) v = x;
            if (values == null) v = IsNumeric(p.Ado) ? "?" : "'?'";
            else if (v != null) v = IsNumeric(p.Ado) || p.Ado == 11 || (v.StartsWith("'") && v.EndsWith("'")) ? v : $"'{v}'";
            if (v != null) ps.Add($"{p.Name}={v}");
        }
        return $"db:{connection}.{reg.Sp}" + (ps.Count > 0 ? "<" + string.Join(", ", ps) + ">" : "");
    }

    // ---------------- db_build ----------------
    [McpServerTool(Name = "db_build")]
    [Description("Whole SQL → GridWorX → GraphWorX chain in one go: (1) run the SQL (tables + SPs) with sql_exec, (2) register the SPs in GridWorX with gdx_register, " +
        "(3) draw a GraphWorX page bound to them. objects = JSON array, one per SP: {sp, refresh?, kind?:'source'|'manipulator', widget?:'kpi'|'grid'|'chart'|'button'|'none', label?, confirm?, " +
        "params?:{\"@year\":\"2026\", \"@line\":\"<#Line#>\"}, title?, columns?:[names to show], key?: chart X column, values?: [chart Y columns], plot?: Bars|Line|Area|Spline, rowClick?:{alias:'Line', column:'Line_ID'}}. " +
        "Default widget: sp_page_* → kpi (1-row SP: one value box per column), sp_list_* → grid, sp_trend_* → chart, manipulators → none ('button' = write 1 to db:...<params>.@@Execute with a confirm). " +
        "Param values: numbers bare, text/dates quoted automatically; '<#Alias#>' works but an alias that is never set is sent literally (no rows) — give a default. " +
        "dryRun=true (default) runs nothing and reports the plan.")]
    public static async Task<string> Build(
        [Description("Data database")] string database,
        [Description("GridWorX connection name (db: prefix)")] string connection,
        [Description("JSON array of objects (see description)")] string objects,
        [Description("SQL text to run first (tables + SPs), optional")] string? sql = null,
        [Description(".sql files to run first, optional")] string[]? sqlFiles = null,
        [Description("Workbench profile (config DB)")] string profile = "local-test",
        [Description("Profile for the data SQL server (needs sqlWrite to run SQL); default = profile")] string? sqlProfile = null,
        bool createDatabase = false,
        [Description("Page file (.gdfx) to write; omit = no page")] string? displayFile = null,
        string? title = null,
        [Description("Display FileVersion (default: sibling .gdfx, else from the profile version)")] string? fileVersion = null,
        string? connectionString = null,
        [Description("Windows login that runs GridWorX (e.g. 'NT AUTHORITY\\NETWORK SERVICE' when IcoFwxServer runs as NetworkService): gets a user + GRANT EXECUTE on schema dbo")] string? grantExecuteTo = null,
        bool dryRun = true, [Description("Write even though the target DB is not the project active in Workbench (only if the user asked for that project)")] bool allowInactiveProject = false, CancellationToken ct = default)
    {
        WbTools.AllowInactiveScope.Value = allowInactiveProject;
        sqlProfile ??= profile;
        if (grantExecuteTo != null)
        {
            var l = grantExecuteTo.Replace("]", "]]");
            sql = (sql ?? "") + $"\nGO\nIF USER_ID(N'{grantExecuteTo.Replace("'", "''")}') IS NULL CREATE USER [{l}] FOR LOGIN [{l}];\nGRANT EXECUTE ON SCHEMA::dbo TO [{l}];\nGO\n";
        }
        var specs = JsonDocument.Parse(objects).RootElement.EnumerateArray().Select(e => e.Clone()).ToList();
        string? S(JsonElement e, string k) => e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        var result = new Dictionary<string, object?> { ["dryRun"] = dryRun };

        if (sql != null || sqlFiles is { Length: > 0 })
        {
            var ex = await ExecInternal(database, sql, sqlFiles, sqlProfile, createDatabase, false, dryRun, ct);
            result["sql"] = ex;
            if (ex.ContainsKey("refused") || ex.ContainsKey("errors")) { result["stopped"] = "SQL step failed"; return J(result); }
            if (dryRun) { result["note"] = "dry run: SQL not executed, so new SPs cannot be described yet — run with dryRun=false (the SQL, GridWorX and page steps all keep snapshots/backups)"; return J(result); }
        }

        var explicitMap = new Dictionary<string, Reg>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in specs)
        {
            var raw = S(e, "sp") ?? throw new ArgumentException("every object needs sp");
            var parsed = ParseReg(raw, new());
            var sp = parsed.Sp;
            var kind = S(e, "kind");
            bool dm = kind != null ? kind.StartsWith("m", StringComparison.OrdinalIgnoreCase) || kind == "dm" : parsed.Manipulator;
            explicitMap[sp] = new Reg(sp, e.TryGetProperty("refresh", out var rf) && rf.TryGetInt32(out var ri) ? ri : parsed.Refresh, dm);
        }
        var (reg, infos, regs) = await RegisterInternal(database, connection, specs.Select(e => S(e, "sp")!).ToArray(), profile, sqlProfile, connectionString, false, dryRun, ct, explicitMap);
        result["gridworx"] = reg;
        if (displayFile == null) return J(result);

        // ----- page -----
        const int W = 1920, H = 1080, L = 40, Top = 110;
        var comps = new List<object>
        {
            new { type = "rect", x = 0, y = 0, w = W, h = 80, fill = "#FF404040" },
            new { type = "rect", x = 0, y = 80, w = W, h = 4, fill = "#FFFF0000" },
            new { type = "text", x = 40, y = 18, text = title ?? Path.GetFileNameWithoutExtension(displayFile), size = 30, color = "#FFFFFFFF", bold = true },
            new { type = "text", x = 40, y = 54, text = $"{database} · db:{connection}", size = 13, color = "#FFD0D0D0" },
            new { type = "clock", x = W - 260, y = 24, mode = "DateAndTime", format = "dd-MM-yyyy  HH:mm:ss", size = 20, color = "#FFFFFFFF" },
        };
        var widgets = new List<object>();
        double y = Top;
        var bySp = regs.Zip(infos).ToDictionary(x => x.First.Sp, x => (reg: x.First, info: x.Second), StringComparer.OrdinalIgnoreCase);
        var blocks = new List<(string kind, JsonElement e, Reg r, SpInfo i)>();
        foreach (var e in specs)
        {
            var sp = ObjName(S(e, "sp")!.Split(':')[0]).Split('.')[1];
            var (r, i) = bySp[sp];
            var w = S(e, "widget")?.ToLowerInvariant() ?? (r.Manipulator ? "none" : sp.StartsWith("sp_page_", StringComparison.OrdinalIgnoreCase) ? "kpi"
                : sp.StartsWith("sp_trend_", StringComparison.OrdinalIgnoreCase) ? "chart" : "grid");
            if (w == "button") blocks.Add((w, e, r, i));
            else if (w != "none" && i.Cols.Count > 0) blocks.Add((w, e, r, i));
        }
        Dictionary<string, string>? Params(JsonElement e) => e.TryGetProperty("params", out var p) && p.ValueKind == JsonValueKind.Object
            ? p.EnumerateObject().ToDictionary(x => x.Name, x => x.Value.ValueKind == JsonValueKind.String ? x.Value.GetString()! : x.Value.GetRawText()) : new Dictionary<string, string>();
        List<Col> Pick(JsonElement e, SpInfo i) => e.TryGetProperty("columns", out var c) && c.ValueKind == JsonValueKind.Array
            ? c.EnumerateArray().Select(x => i.Cols.FirstOrDefault(k => k.Name.Equals(x.GetString(), StringComparison.OrdinalIgnoreCase)) ?? throw new ArgumentException($"{i.Name} has no column {x.GetString()}")).ToList() : i.Cols;

        // KPI cards: one card per page SP, value boxes in rows of 4
        foreach (var (kind, e, r, i) in blocks.Where(b => b.kind == "kpi"))
        {
            var tag = TagFor(connection, r, i, Params(e));
            var cols = Pick(e, i);
            int per = 4; double cw = (W - 2 * L - 3 * 20) / 4.0;
            int rows = (cols.Count + per - 1) / per;
            var kids = new List<object>();
            for (int k = 0; k < cols.Count; k++)
            {
                var c = cols[k]; double cx = 16 + (k % per) * (cw + 20) - (k % per) * 20 * 0, cy = 48 + (k / per) * 70;
                double colX = 16 + (k % per) * ((W - 2 * L - 32) / (double)per);
                kids.Add(new { type = "text", x = colX, y = cy, text = c.Name.Replace('_', ' '), size = 13, color = "#FF6E6F72" });
                var src = $"{tag}[{c.Name}][0]";
                kids.Add(IsNumeric(c.Ado)
                    ? new { type = "value", x = colX, y = cy + 20, w = 300, h = 36, size = 18, source = src, decimals = c.Ado is 2 or 3 or 17 or 20 ? 0 : 2, digitGrouping = true }
                    : (object)new { type = "value", x = colX, y = cy + 20, w = 300, h = 36, size = 16, source = src, style = "plain", align = "Left" });
            }
            double h = 48 + rows * 70 + 10;
            comps.Add(new { type = "card", x = L, y, w = W - 2 * L, h, title = S(e, "title") ?? i.Name, children = kids });
            y += h + 20;
        }
        // write SPs (data manipulators): one button each, writes 1 to <tag>.@@Execute
        var btns = blocks.Where(b => b.kind == "button").ToList();
        if (btns.Count > 0)
        {
            double bx = L;
            foreach (var (kind, e, r, i) in btns)
            {
                var label = S(e, "label") ?? S(e, "title") ?? i.Name.Replace("sp_cfg_", "").Replace('_', ' ').ToUpperInvariant();
                comps.Add(new { type = "button", x = bx, y, w = 220, h = 44, label, palette = "GREEN", action = new { write = TagFor(connection, r, i, Params(e)) + ".@@Execute", value = "1" }, confirm = S(e, "confirm") ?? $"{label} ?" });
                bx += 240;
            }
            y += 64;
        }
        // grids + charts: 2 columns
        var rest = blocks.Where(b => b.kind is "grid" or "chart").ToList();
        if (rest.Count > 0)
        {
            int cols = rest.Count == 1 ? 1 : 2, rowsN = (rest.Count + cols - 1) / cols;
            double cw = (W - 2 * L - (cols - 1) * 20) / (double)cols;
            double ch = Math.Max(320, (H - 20 - y - (rowsN - 1) * 20) / rowsN);
            int k = 0;
            foreach (var (kind, e, r, i) in rest)
            {
                double x0 = L + (k % cols) * (cw + 20), y0 = y + (k / cols) * (ch + 20); k++;
                var tag = TagFor(connection, r, i, Params(e));
                comps.Add(new { type = "rect", x = x0, y = y0, w = cw, h = ch, fill = "#FFFFFFFF", stroke = "#FFD0D0D0", radius = 4 });
                comps.Add(new { type = "text", x = x0 + 14, y = y0 + 10, text = S(e, "title") ?? i.Name, size = 16, color = "#FF404040", bold = true });
                if (kind == "grid")
                {
                    var gc = Pick(e, i).Select(c => (object)new { key = c.Name, text = c.Name.Replace('_', ' '), type = c.BuiltIn, align = IsNumeric(c.Ado) ? "Right" : "Left" }).ToList();
                    object? rc = e.TryGetProperty("rowClick", out var rcl) ? JsonSerializer.Deserialize<object>(rcl.GetRawText()) : null;
                    comps.Add(new { type = "dbgrid", x = x0 + 10, y = y0 + 40, w = cw - 20, h = ch - 50, source = tag, columns = gc, rowClick = rc });
                }
                else
                {
                    var key = S(e, "key") ?? i.Cols.FirstOrDefault(c => !IsNumeric(c.Ado))?.Name ?? i.Cols[0].Name;
                    var vals = e.TryGetProperty("values", out var vv) && vv.ValueKind == JsonValueKind.Array ? vv.EnumerateArray().Select(x => x.GetString()!).ToList()
                        : i.Cols.Where(c => IsNumeric(c.Ado) && c.Name != key).Take(4).Select(c => c.Name).ToList();
                    comps.Add(new { type = "dbchart", x = x0 + 10, y = y0 + 40, w = cw - 20, h = ch - 50, source = tag, key, series = vals.Select(v => (object)new { value = v, title = v.Replace('_', ' '), plot = S(e, "plot") ?? "Bars" }).ToList() });
                }
            }
            y += rowsN * (ch + 20);
        }
        var pageH = (int)Math.Max(H, y + 20);
        var fv = fileVersion ?? (Directory.Exists(Path.GetDirectoryName(Path.GetFullPath(displayFile))) && Directory.GetFiles(Path.GetDirectoryName(Path.GetFullPath(displayFile))!, "*.gdfx").Length > 0
            ? GdfxDoc.PickFileVersion(Path.GetDirectoryName(Path.GetFullPath(displayFile))!) : WbTools.Profile(profile).Version == "v10" ? "10.97.212.00" : GdfxDoc.PickFileVersion(Path.GetDirectoryName(Path.GetFullPath(displayFile))!));
        if (dryRun) { result["page"] = new { file = displayFile, size = $"{W}x{pageH}", widgets = blocks.Select(b => $"{b.kind} {b.r.Sp}") }; return J(result); }

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(displayFile))!);
        if (File.Exists(displayFile)) GdfxDoc.Backup(displayFile);
        var doc = GdfxDoc.FromText(displayFile, GdfxEditTools.BlankXml(W, pageH, "#FFDBE5F1", fv));
        var lib = new Components(doc);
        var body = doc.Container("Body");
        foreach (var spec in comps)
            foreach (var el in lib.Build(JsonSerializer.SerializeToElement(spec, GdfxTools.Json)))
            {
                doc.EnsureNamespaces(el);
                doc.AppendPretty(body, el);
            }
        var res = await GdfxEditTools.Commit(doc, new { generated = displayFile }, true, false, true, ct, lib.Notes);
        var node = JsonNode.Parse(res.OfType<ModelContextProtocol.Protocol.TextContentBlock>().First().Text)!;
        result["page"] = new { file = displayFile, fileVersion = fv, valid = node["valid"]?.GetValue<bool>(), errors = node["errors"], widgets = blocks.Select(b => $"{b.kind} {b.r.Sp}") };
        return J(result);
    }
}
