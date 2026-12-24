using System.Collections;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace G64Mcp;

/// <summary>
/// Child-process worker for Workbench configuration (IcoUnifiedConfig) through ICONICS's own provider repositories
/// (Ico.Config.Storage.DbConfigurationLogic subclasses in Services\Workbench_Server). Never writes SQL directly.
/// Request JSON on stdin, result line "@@WB {json}" on stdout.
/// </summary>
public static class WbWorker
{
    public sealed record Provider(string Key, string Dll, string Type, string Title);

    public static readonly Provider[] Providers =
    {
        new("gdx", "IcoGdxConfiguration.dll", "Ico.Gdx.Configuration.v1.GdxRepository", "GridWorX (DB connections, data sources/manipulators)"),
        new("gas", "IcoGasConfiguration.dll", "Ico.Gas.Configuration.v1.GasRepository", "Global Aliasing (aliases, themes)"),
        new("assets", "IcoAssetCatalogConfiguration.dll", "Ico.AssetCatalog.Configuration.v1.AcRepository", "AssetWorX (equipment tree, classes, properties = ac: points)"),
        new("frameworx", "IcoFwxConfiguration.dll", "Ico.Fwx.Configuration.v2.FwxRepository", "FrameWorX (network, nodes, platform services)"),
        new("alarms", "AlmsConfiguration.dll", "Ico.Alms.Configuration.v1.AlmsRepository", "AlarmWorX server (alarm areas, sources, types)"),
        new("alarms-ac", "AlmsConfiguration.dll", "Ico.Alms.Configuration.v1.AlmsAcRepository", "Alarm definitions on asset equipment"),
        new("hh", "HHConfiguration.dll", "Ico.HH.Configuration.v1.HHRepository", "Hyper Historian (groups, tags)"),
        new("hh-ac", "HHConfiguration.dll", "Ico.HH.Configuration.v1.HhacRepository", "Hyper Historian tags on asset equipment"),
        new("melsec", "MelConfiguration.dll", "Melco.Configuration.v1.MelcoRepository", "Mitsubishi MELSEC connector (devices, tags)"),
        new("modbus", "IcoModbusConfiguration.dll", "Ico.Modbus.Configuration.v2.ModbusRepository", "Modbus connector"),
        new("opcua", "IcoOpcUaConfiguration.dll", "Ico.OpcUa.Configuration.v1.OpcUaRepository", "OPC UA connector"),
        new("bacnet", "IcoBacConfiguration.dll", "Ico.Bac.Configuration.v2.BacRepository", "BACnet connector"),
        new("snmp", "IcoSnmpConfiguration.dll", "Ico.Snmp.Configuration.v2.SnmpRepository", "SNMP connector"),
        new("iot", "IcoIotConfiguration.dll", "Ico.Iot.Configuration.v2.IotRepository", "IoT / MQTT"),
        new("udm", "IcoUdmConfiguration.dll", "Ico.Udm.Configuration.v1.UdmRepository", "Unified Data Manager (data points, expressions)"),
        new("triggers", "IcoTrgConfiguration.dll", "Ico.Trg.Configuration.v1.TrgRepository", "Triggers / schedules"),
        new("alerts", "IcoAlertConfiguration.dll", "Ico.Alert.Configuration.v1.AlertRepository", "AlertWorX"),
        new("reports", "IcoRwxConfiguration.dll", "Ico.Rwx.Configuration.v1.RwxRepository", "ReportWorX"),
        new("scheduler", "IcoSchwxConfiguration.dll", "Ico.Schwx.Configuration.v1.SchwxRepository", "ScheduleWorX"),
        new("webservices", "IcoWsConfiguration.dll", "Ico.Ws.Configuration.v1.WsRepository", "Web Services connector"),
        new("alarm-logger", "AlmlConfiguration.dll", "Ico.Alml.Configuration.v1.AlmlRepository", "Alarm Logger"),
        new("security", "IcoSecurityConfiguration.dll", "Ico.Security.Configuration.v1.SecurityRepository", "Security (users, groups, ACLs)"),
        new("files", "IcoFileConfiguration.dll", "Ico.File.Configuration.v1.FileRepository", "Project Files (files stored in the project DB)"),
        new("hmi", "IcoHmiConfiguration.dll", "Ico.Hmi.Configuration.v1.HmiRepository", "MobileHMI (tiles, layouts, devices)"),
        new("bi", "IcoBiConfiguration.dll", "Ico.Bi.Configuration.v1.BiRepository", "BI Server (data flows, data models for KPIWorX)"),
        new("fdd", "IcoFaConfiguration.dll", "Ico.Fa.Configuration.v1.FddSettingsRepository", "FDDWorX (fault detection rules on assets)"),
        new("bwx", "IcoBwxConfiguration.dll", "Ico.Bwx.Configuration.v1.BwxRepository", "BridgeWorX (data bridging workflows)"),
        new("cfswa", "IcoCfsWaConfiguration.dll", "Ico.CfsWa.Configuration.v1.CfsWaRepository", "CFSWorX (workforce users/groups for notifications)"),
        new("las", "IcoLasConfiguration.dll", "Ico.Las.Configuration.v1.LasRepository", "Language aliasing + unit conversion"),
        new("mgx", "IcoMgxConfiguration.dll", "Ico.Mgx.Configuration.v1.MgxRepository", "MergeWorX (merged historical tags)"),
        new("rcp", "IcoRcpConfiguration.dll", "Ico.Rcp.Configuration.v1.RcpRepository", "Recipes"),
        new("prof", "IcoProfConfiguration.dll", "Ico.Fwx.UserProfiles.Configuration.v1.ProfRepository", "User profiles (per-user client settings)"),
    };

    static readonly HashSet<string> SkipProps = new() { "EntityType", "Error", "HasErrors", "HasValidationErrors", "Item" };

    public static int Entry(string[]? args = null)
    {
        // file mode (used when the worker runs with other network credentials, where stdio pipes are not available):
        //   --req <request.json> --out <result.txt>
        args ??= Array.Empty<string>();
        string? reqFile = null, outFile = null;
        for (int i = 0; i + 1 < args.Length; i++) { if (args[i] == "--req") reqFile = args[i + 1]; if (args[i] == "--out") outFile = args[i + 1]; }
        var req = JsonNode.Parse(reqFile != null ? File.ReadAllText(reqFile) : Console.In.ReadToEnd())!.AsObject();
        JsonObject res;
        try { res = Run(req); }
        catch (Exception ex)
        {
            var b = ex is TargetInvocationException t && t.InnerException != null ? t.InnerException : ex;
            var be = b.GetBaseException();
            res = new JsonObject { ["ok"] = false, ["error"] = be.Message, ["type"] = be.GetType().Name, ["stack"] = (be.StackTrace ?? "").Length > 2000 ? be.StackTrace!.Substring(0, 2000) : be.StackTrace };
        }
        if (outFile != null) File.WriteAllText(outFile, "@@WB " + res.ToJsonString());
        else { Console.Out.WriteLine("@@WB " + res.ToJsonString()); Console.Out.Flush(); }
        return 0;
    }

    static string _dir = "";

    static void Boot()
    {
#if NETFRAMEWORK
        _dir = Environment.GetEnvironmentVariable("G64_WB_DIR")
            ?? throw new InvalidOperationException("G64_WB_DIR not set (folder with the GENESIS64 v10 Workbench provider DLLs).");
#else
        _dir = Environment.GetEnvironmentVariable("G64_WB_DIR")
            ?? Ico.Detect().FirstOrDefault(i => i.UsableHere)?.WorkbenchServerDir
            ?? throw new InvalidOperationException("No GENESIS64 v11 Workbench_Server folder found on this PC.");
        var sni = Path.Combine(_dir, "runtimes", "win-x64", "native", "Microsoft.Data.SqlClient.SNI.dll");
        if (File.Exists(sni)) NativeLibrary.Load(sni);
#endif
        var sqlWin = Path.Combine(_dir, "runtimes", "win", "lib", "net9.0", "Microsoft.Data.SqlClient.dll");
        AppDomain.CurrentDomain.AssemblyResolve += (_, e) =>
        {
            var name = new AssemblyName(e.Name).Name!;
            if (name == "Microsoft.Data.SqlClient" && File.Exists(sqlWin)) return Assembly.LoadFrom(sqlWin);
            foreach (var d in Dirs())
            {
                var p = Path.Combine(d, name + ".dll");
                if (File.Exists(p)) return Assembly.LoadFrom(p);
            }
            return null;
        };
        if (File.Exists(sqlWin)) Assembly.LoadFrom(sqlWin);
        foreach (var n in new[] { "IcoConfigCommon", "IcoConfigStorage" })
            if (Dirs().Select(d => Path.Combine(d, n + ".dll")).FirstOrDefault(File.Exists) is { } p) Assembly.LoadFrom(p);
    }

    // v11: one folder; v10: providers may sit in sub-folders of Components → search one level down too
    static List<string>? _dirs;
    static List<string> Dirs() => _dirs ??= new[] { _dir }.Concat(Directory.Exists(_dir) ? Directory.GetDirectories(_dir) : Array.Empty<string>()).ToList();

    static object Connection(JsonObject c, Type target)
    {
        var cs = $"Server={c["server"]};Database={c["database"]};Connect Timeout=15;Application Name=g64-mcp;";
        cs += c["user"] is { } u && u.GetValue<string>() != "" ? $"User ID={u};Password={c["password"]};" : "Integrated Security=true;";
        var md = Type.GetType("Microsoft.Data.SqlClient.SqlConnection, Microsoft.Data.SqlClient", false);
        if (md != null && target.IsAssignableFrom(md)) return Activator.CreateInstance(md, cs + "TrustServerCertificate=true;")!;
#if NETFRAMEWORK
        return new System.Data.SqlClient.SqlConnection(cs); // v10 (.NET Framework) providers
#else
        throw new InvalidOperationException($"Connection type {target} not supported by this worker (v10 needs g64-wb48.exe)");
#endif
    }

    static Type FindRepoType(Provider p)
    {
        var simple = p.Type.Substring(p.Type.LastIndexOf('.') + 1);
        foreach (var d in Dirs())
        {
            var f = Path.Combine(d, p.Dll);
            if (File.Exists(f) && Assembly.LoadFrom(f).GetType(p.Type, false) is { } t) return t;
        }
        // other versions put the class in another namespace/dll: scan *Configuration*.dll for the same class name
        foreach (var d in Dirs())
            foreach (var f in Directory.GetFiles(d, "*Configuration*.dll"))
            {
                Type[] types; try { types = Assembly.LoadFrom(f).GetTypes(); } catch (ReflectionTypeLoadException ex) { types = ex.Types.Where(x => x != null).ToArray()!; } catch { continue; }
                if (types.FirstOrDefault(x => x.Name == simple && !x.IsAbstract) is { } t) return t;
            }
        throw new InvalidOperationException($"{p.Type} not found under {_dir}");
    }

    static object Repo(string key, JsonObject conn)
    {
        var p = Providers.FirstOrDefault(x => x.Key == key) ?? throw new ArgumentException("unknown provider " + key);
        var repo = Activator.CreateInstance(FindRepoType(p))!;
        var cp = repo.GetType().GetProperty("Connection")!;
        cp.SetValue(repo, Connection(conn, cp.PropertyType));
        return repo;
    }

    static IEnumerable<dynamic> Descriptors(object repo) => ((IEnumerable)((dynamic)repo).Descriptors).Cast<dynamic>();

    static List<object> ReadAll(object repo, object entityType)
    {
        IEnumerable r = ((dynamic)repo).ReadAll((dynamic)entityType, null, null, CancellationToken.None, null);
        return r.Cast<object>().ToList();
    }

    /// <summary>Run SQL batches on a DATA database (never used for the ICONICS config DB: the host checks that).
    /// rollback=true runs everything in one transaction that is always rolled back (read-only probe).</summary>
    static JsonObject Sql(JsonObject req, JsonObject conn)
    {
        var cn = (System.Data.Common.DbConnection)Connection(conn, typeof(System.Data.Common.DbConnection));
        cn.Open();
        bool rollback = req["rollback"]?.GetValue<bool>() ?? false, stop = req["stopOnError"]?.GetValue<bool>() ?? true;
        int maxRows = req["maxRows"]?.GetValue<int>() ?? 200, timeout = req["timeout"]?.GetValue<int>() ?? 120;
        var tx = rollback ? cn.BeginTransaction() : null;
        var outB = new JsonArray(); bool anyErr = false;
        try
        {
            int i = 0;
            foreach (var bn in req["batches"]!.AsArray())
            {
                var b = bn!.GetValue<string>();
                var bo = new JsonObject { ["batch"] = i++ };
                try
                {
                    using var cmd = cn.CreateCommand();
                    cmd.Transaction = tx; cmd.CommandText = b; cmd.CommandTimeout = timeout;
                    using var rd = cmd.ExecuteReader();
                    var sets = new JsonArray();
                    do
                    {
                        if (rd.FieldCount == 0) continue;
                        var cols = new JsonArray(); var types = new JsonArray();
                        for (int c = 0; c < rd.FieldCount; c++) { cols.Add(rd.GetName(c)); types.Add(rd.GetDataTypeName(c)); }
                        var rows = new JsonArray(); int n = 0;
                        while (rd.Read())
                        {
                            if (n++ >= maxRows) continue;
                            var row = new JsonArray();
                            for (int c = 0; c < rd.FieldCount; c++) row.Add(JVal(rd.IsDBNull(c) ? null : rd.GetValue(c)));
                            rows.Add(row);
                        }
                        sets.Add(new JsonObject { ["columns"] = cols, ["types"] = types, ["rows"] = rows, ["rowCount"] = n, ["truncated"] = n > maxRows });
                    } while (rd.NextResult());
                    rd.Close();
                    if (sets.Count > 0) bo["resultSets"] = sets;
                    if (rd.RecordsAffected >= 0) bo["recordsAffected"] = rd.RecordsAffected;
                }
                catch (Exception ex) { bo["error"] = ex.GetBaseException().Message; anyErr = true; }
                outB.Add(bo);
                if (anyErr && stop) break;
            }
        }
        finally { try { tx?.Rollback(); } catch { } cn.Close(); }
        return new JsonObject { ["ok"] = true, ["hadError"] = anyErr, ["rolledBack"] = rollback, ["batches"] = outB };
    }

    static JsonNode? JVal(object? v) => v switch
    {
        null => null,
        string s => s,
        bool b => b,
        int or short or long or byte => JsonValue.Create(Convert.ToInt64(v)),
        decimal m => JsonValue.Create(m),
        double or float => JsonValue.Create(Convert.ToDouble(v)),
        DateTime d => d.ToString("yyyy-MM-ddTHH:mm:ss.fff"),
        DateTimeOffset o => o.ToString("o"),
        TimeSpan t => t.ToString(),
        byte[] bytes => "0x" + BitConverter.ToString(bytes, 0, Math.Min(bytes.Length, 64)).Replace("-", "") + (bytes.Length > 64 ? "…" : ""),
        _ => v.ToString(),
    };

    static JsonObject Run(JsonObject req)
    {
        if (req["conn"]?["wbDir"]?.GetValue<string>() is { Length: > 0 } wd) Environment.SetEnvironmentVariable("G64_WB_DIR", wd);
        Boot();
        var op = req["op"]!.GetValue<string>();
        var conn = req["conn"]!.AsObject();
        switch (op)
        {
            case "sql": return Sql(req, conn);
            case "members":
            {
                object repo = Repo(req["provider"]!.GetValue<string>(), conn);
                foreach (var hop in (req["path"]?.GetValue<string>() ?? "").Split(new[] { '.' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    var pi = repo.GetType().GetProperty(hop, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)!;
                    repo = pi.GetValue(repo)!;
                }
                var o = new JsonObject();
                if (repo is IEnumerable items && repo is not string) o["items"] = new JsonArray(items.Cast<object>().Take(200).Select(x => (JsonNode)(x?.ToString() ?? "null")).ToArray());
                for (var t = repo.GetType(); t != null && t != typeof(object); t = t.BaseType)
                    o[t.FullName!] = new JsonArray(t.GetMembers(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                        .Where(m => m is PropertyInfo || m is MethodInfo mi && !mi.IsSpecialName).Select(m =>
                        {
                            string extra = "";
                            if (m is PropertyInfo pi && pi.GetIndexParameters().Length == 0)
                                try { var v = pi.GetValue(repo); extra = v is IEnumerable en && v is not string ? $" = <{en.Cast<object>().Count()}>" : $" = {v}"; } catch { }
                            return (JsonNode)$"{m.MemberType} {m.Name}{(m is MethodInfo mm ? "(" + string.Join(",", mm.GetParameters().Select(x => x.ParameterType.Name)) + ")" : "")}{extra}";
                        }).ToArray());
                return o;
            }
            case "scan":
            {
                // every provider repository in the Workbench folder: concrete class with a Connection property + Descriptors
                var arr = new JsonArray();
                foreach (var d in Dirs())
                    foreach (var f in Directory.GetFiles(d, "*Configuration*.dll"))
                    {
                        Type[] types; try { types = Assembly.LoadFrom(f).GetTypes(); } catch (ReflectionTypeLoadException ex) { types = ex.Types.Where(x => x != null).ToArray()!; } catch { continue; }
                        foreach (var t in types.Where(x => x.IsClass && !x.IsAbstract && x.Name.EndsWith("Repository") && x.GetProperty("Connection") != null && x.GetProperty("Descriptors") != null))
                        {
                            var o = new JsonObject { ["dll"] = Path.GetFileName(f), ["type"] = t.FullName };
                            try
                            {
                                var repo = Activator.CreateInstance(t)!;
                                var cp = t.GetProperty("Connection")!; cp.SetValue(repo, Connection(conn, cp.PropertyType));
                                o["entities"] = new JsonArray(Descriptors(repo).Select(x => (JsonNode)new JsonObject { ["entity"] = x.EntityType.ToString(), ["table"] = (string?)x.DbName, ["root"] = (bool)x.IsVirtual }).ToArray());
                                if (req["noDb"]?.GetValue<bool>() != true)
                                {
                                    var args = new object?[] { null };
                                    o["storageVersion"] = (bool)t.GetMethod("TryReadStorageVersion")!.Invoke(repo, args)! ? args[0]?.ToString() : null;
                                }
                            }
                            catch (Exception ex) { o["error"] = (ex is TargetInvocationException ti && ti.InnerException != null ? ti.InnerException : ex).GetBaseException().Message; }
                            arr.Add(o);
                        }
                    }
                return new JsonObject { ["ok"] = true, ["repos"] = arr };
            }
            case "info":
            {
                var keys = req["providers"] is JsonArray arr ? arr.Select(x => x!.GetValue<string>()).ToArray() : Providers.Select(p => p.Key).ToArray();
                bool counts = req["counts"]?.GetValue<bool>() ?? false;
                var outArr = new JsonArray();
                foreach (var k in keys)
                {
                    var o = new JsonObject { ["provider"] = k };
                    try
                    {
                        object repo = Repo(k, conn);
                        object? v = null; var args = new object?[] { null };
                        bool ok = (bool)repo.GetType().GetMethod("TryReadStorageVersion")!.Invoke(repo, args);
                        o["storageVersion"] = ok ? args[0]?.ToString() : null;
                        o["supportedVersion"] = ((dynamic)repo).GetSupportedVersion()?.ToString();
                        var ds = new JsonArray();
                        foreach (var d in Descriptors(repo))
                        {
                            var dj = new JsonObject { ["entity"] = d.EntityType.ToString(), ["table"] = (string?)d.DbName, ["csvType"] = (string?)d.ImportExportTypeName, ["root"] = (bool)d.IsVirtual };
                            if (counts && !(bool)d.IsVirtual) { try { dj["rows"] = ReadAll(repo, d.EntityType).Count; } catch (Exception ex) { dj["rows"] = "ERR " + ex.GetBaseException().Message; } }
                            ds.Add(dj);
                        }
                        o["entities"] = ds;
                        _ = v;
                    }
                    catch (Exception ex) { o["error"] = (ex is TargetInvocationException t && t.InnerException != null ? t.InnerException : ex).GetBaseException().Message; }
                    outArr.Add(o);
                }
                return new JsonObject { ["ok"] = true, ["providers"] = outArr };
            }
            case "list":
            {
                object repo = Repo(req["provider"]!.GetValue<string>(), conn);
                var want = req["entity"]?.GetValue<string>();
                int max = req["max"]?.GetValue<int>() ?? 200;
                var filter = req["filter"]?.GetValue<string>() is { } f ? new System.Text.RegularExpressions.Regex(f, System.Text.RegularExpressions.RegexOptions.IgnoreCase) : null;
                var result = new JsonObject { ["ok"] = true };
                var ents = new JsonObject();
                // key -> (name, parentKey) over all entity types, to give every row its tree path
                var cache = new Dictionary<string, List<object>>();
                var node = new Dictionary<string, (string name, string? parent)>();
                foreach (var d0 in Descriptors(repo).Where(d => !(bool)d.IsVirtual))
                {
                    List<object> l; try { l = ReadAll(repo, (object)d0.EntityType); } catch { continue; }
                    cache[(string)d0.EntityType.ToString()] = l;
                    foreach (var e in l)
                    {
                        var t = e.GetType();
                        var k = t.GetProperty("Key")?.GetValue(e)?.ToString(); if (k == null) continue;
                        node[k] = (t.GetProperty("Name")?.GetValue(e)?.ToString() ?? k, t.GetProperty("ParentKey")?.GetValue(e)?.ToString());
                    }
                }
                string PathOf(string? k)
                {
                    var parts = new List<string>(); int guard = 0;
                    while (k != null && node.TryGetValue(k, out var n) && guard++ < 64) { parts.Add(n.name); k = n.parent; }
                    parts.Reverse(); return "\\" + string.Join("\\", parts);
                }
                foreach (var d in Descriptors(repo))
                {
                    if ((bool)d.IsVirtual) continue;
                    string et = d.EntityType.ToString(); string? tb = d.DbName; string? csv = d.ImportExportTypeName;
                    if (want != null && !new[] { et, tb ?? "", csv ?? "" }.Any(x => x.IndexOf(want, StringComparison.OrdinalIgnoreCase) >= 0)) continue;
                    var rows = new JsonArray(); int total = 0;
                    foreach (var e in cache.TryGetValue(et, out var cl) ? cl : ReadAll(repo, (object)d.EntityType))
                    {
                        var row = new JsonObject { ["_path"] = PathOf(e.GetType().GetProperty("Key")?.GetValue(e)?.ToString()) };
                        foreach (var p in e.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
                        {
                            if (SkipProps.Contains(p.Name) || p.GetIndexParameters().Length > 0) continue;
                            object? v; try { v = p.GetValue(e); } catch { continue; }
                            var s = v switch { null => null, string str => str, byte[] b => $"<{b.Length} bytes>", IEnumerable en and not string => $"<{en.Cast<object>().Count()} items>", _ => v.ToString() };
                            if (s != null && s.Length > 400) s = s.Substring(0, 400) + "…";
                            row[p.Name] = s;
                        }
                        if (filter != null && !filter.IsMatch(row.ToJsonString())) continue;
                        total++;
                        if (rows.Count < max) rows.Add(row);
                    }
                    ents[et] = new JsonObject { ["table"] = tb, ["csvType"] = csv, ["count"] = total, ["rows"] = rows };
                }
                result["entities"] = ents;
                return result;
            }
            case "export":
            {
                object repo = Repo(req["provider"]!.GetValue<string>(), conn);
                var outDir = req["outDir"]!.GetValue<string>();
                Directory.CreateDirectory(outDir);
                var files = new JsonArray();
                var rootKeys = RootKeys(repo);
                if (rootKeys.Count == 0) // root-less providers (MELSEC): Workbench uses Root = (TypeName null, Id -1)
                    rootKeys["_top"] = FindType("Ico.Config.EntityUniqueKey").GetConstructor(new[] { typeof(string), typeof(int) })!.Invoke(new object?[] { null, -1 });
                foreach (var (rootType, key) in rootKeys)
                {
                    var file = Path.Combine(outDir, rootType + ".csv");
                    try
                    {
                        if (key == null) { files.Add(new JsonObject { ["root"] = rootType, ["skipped"] = "empty (no items under this root)" }); continue; }
                        var opt = NewOptions("Ico.Config.Tasks.ExportOptions");
                        Set(opt, "Format", "Csv"); Set(opt, "Delimiter", ','); Set(opt, "SourceParentKey", key); Set(opt, "ChildrenOnly", true);
                        using (var fs = File.Create(file)) ((dynamic)repo).Export(fs, (dynamic)opt, CancellationToken.None, null);
                        files.Add(new JsonObject { ["root"] = rootType, ["key"] = key.ToString(), ["file"] = file, ["bytes"] = new FileInfo(file).Length });
                    }
                    catch (Exception ex)
                    {
                        if (File.Exists(file) && new FileInfo(file).Length == 0) File.Delete(file);
                        files.Add(new JsonObject { ["root"] = rootType, ["error"] = (ex is TargetInvocationException t && t.InnerException != null ? t.InnerException : ex).GetBaseException().Message });
                    }
                }
                return new JsonObject { ["ok"] = true, ["files"] = files };
            }
            case "import":
            {
                if (req["allowWrite"]?.GetValue<bool>() != true) throw new InvalidOperationException("write not allowed for this profile");
                object repo = Repo(req["provider"]!.GetValue<string>(), conn);
                var roots = RootKeys(repo);
                var done = new JsonArray();
                foreach (var f in req["files"]!.AsArray())
                {
                    var root = f!["root"]!.GetValue<string>(); var file = f["file"]!.GetValue<string>();
                    if (root == "_top") roots[root] = null;
                    if (!roots.TryGetValue(root, out var rk)) throw new ArgumentException($"root {root} not in provider (have: {string.Join(", ", roots.Keys)})");
                    if (root != "_top") rk ??= RootKey(Descriptors(repo).First(d => (string)d.EntityType.ToString() == root).EntityType, f["key"]?.GetValue<int>() ?? -1);
                    var opt = NewOptions("Ico.Config.Tasks.ImportOptions");
                    Set(opt, "Format", "Csv"); Set(opt, "Delimiter", ',');
                    Set(opt, "ImportModes", req["mode"]?.GetValue<string>() ?? "CreateAndUpdate");
                    // root-less providers (MELSEC): Workbench imports with Root = (TypeName null, Id -1)
                    rk ??= FindType("Ico.Config.EntityUniqueKey").GetConstructor(new[] { typeof(string), typeof(int) })!.Invoke(new object?[] { null, -1 });
                    Set(opt, "TargetParentKey", rk);
                    Set(opt, "SupportedVersion", (object)((dynamic)repo).GetSupportedVersion());
                    Set(opt, "DeleteNonExistentItems", req["deleteNonExistent"]?.GetValue<bool>() ?? false);
                    Set(opt, "AllowPartialImport", false);
                    int vr = 0; string desc = "";
                    using (var fs = File.OpenRead(file))
                    {
                        var args = new object?[] { fs, opt, vr, desc };
                        repo.GetType().GetMethod("CheckImportVersion")!.Invoke(repo, args);
                        vr = (int)args[2]!; desc = (string?)args[3] ?? "";
                    }
                    var msgs = new List<string>();
                    object? progress = null;
                    var imp = repo.GetType().GetMethods().First(m => m.Name == "Import" && m.GetParameters().Length == 4 && m.GetParameters()[0].ParameterType == typeof(Stream[]));
                    var pt = imp.GetParameters()[3].ParameterType;
                    if (pt.IsGenericType && pt.GetGenericArguments()[0] is { IsValueType: false } argT)
                    {
                        progress = Activator.CreateInstance(typeof(SyncProgress<>).MakeGenericType(argT), new Action<object?>(o => { lock (msgs) msgs.Add(Describe(o)); }));
                    }
                    try
                    {
                        using var fs = File.OpenRead(file);
                        imp.Invoke(repo, new object?[] { new Stream[] { fs }, opt, CancellationToken.None, progress });
                    }
                    catch (Exception ex)
                    {
                        var e = ex is TargetInvocationException { InnerException: { } ie } ? ie : ex;
                        var detail = new List<string>();
                        for (var x = e; x != null; x = x.InnerException) detail.Add(Describe(x));
                        var errs = msgs.SelectMany(m => System.Text.RegularExpressions.Regex.Matches(m, @"Type=(Error|Warning), Text=(.*?)\}(?=\]|, \{)", System.Text.RegularExpressions.RegexOptions.Singleline).Cast<System.Text.RegularExpressions.Match>().Select(x => x.Groups[1].Value + ": " + x.Groups[2].Value)).Distinct().OrderBy(x => x.StartsWith("Warning") ? 1 : 0).ToList();
                        throw new InvalidOperationException(e.Message + " | " + string.Join(" | ", detail.Skip(1).Concat(errs.Count > 0 ? errs : msgs.Skip(Math.Max(0, msgs.Count - 2))).Distinct().Take(25)));
                    }
                    done.Add(new JsonObject { ["root"] = root, ["file"] = file, ["versionCheck"] = vr, ["versionInfo"] = desc });
                }
                return new JsonObject { ["ok"] = true, ["imported"] = done };
            }
            case "schema":
            {
                object repo = Repo(req["provider"]!.GetValue<string>(), conn);
                var want = req["entity"]?.GetValue<string>();
                var ents = new JsonArray();
                foreach (var d in Descriptors(repo))
                {
                    string et = d.EntityType.ToString(); string? csv = d.ImportExportTypeName;
                    if (want != null && !new[] { et, csv ?? "", (string?)d.DbName ?? "" }.Any(x => x.IndexOf(want, StringComparison.OrdinalIgnoreCase) >= 0)) continue;
                    var props = new JsonArray();
                    foreach (var p in (IEnumerable)d.Properties)
                    {
                        dynamic dp = p;
                        string kind = dp.Kind.ToString();
                        props.Add(new JsonObject
                        {
                            ["name"] = string.IsNullOrEmpty((string)dp.NetName) ? (string)dp.DbName : (string)dp.NetName,
                            ["db"] = (string)dp.DbName, ["type"] = dp.DbType.ToString(), ["kind"] = kind,
                            ["ref"] = dp.ReferencedEntityType?.ToString(),
                        });
                    }
                    ents.Add(new JsonObject { ["entity"] = et, ["csvType"] = csv, ["table"] = (string?)d.DbName, ["root"] = (bool)d.IsVirtual,
                        ["nameColumn"] = (string?)d.ImportExportName, ["properties"] = props });
                }
                return new JsonObject { ["ok"] = true, ["entities"] = ents };
            }
            default: throw new ArgumentException("unknown op " + op);
        }
    }

    /// <summary>Root type → key, taken from ParentKey of existing entities (ids differ per root); null when the root is empty.</summary>
    static Dictionary<string, object?> RootKeys(object repo)
    {
        var roots = Descriptors(repo).Where(d => (bool)d.IsVirtual).Select(d => (string)d.EntityType.ToString()).ToList();
        var map = roots.ToDictionary(r => r, r => (object?)null);
        foreach (var d in Descriptors(repo).Where(d => !(bool)d.IsVirtual))
        {
            if (map.Values.All(v => v != null)) break;
            List<object> ents; try { ents = ReadAll(repo, (object)d.EntityType); } catch { continue; }
            foreach (var e in ents)
            {
                var pk = e.GetType().GetProperty("ParentKey")?.GetValue(e);
                if (pk == null) continue;
                var s = pk.ToString()!; var t = s.Split(':')[0].Trim();
                if (map.ContainsKey(t) && map[t] == null) map[t] = pk;
            }
        }
        if (roots.Count == 0) return map; // root-less provider -> caller uses (null,-1)
        // real-table top rows (SnmpRoot, RwxReportRoot, BwxWorkflowRoot, AlertSettingsRoot …): no parent, not under a virtual root -> export/import under their own key
        foreach (var d in Descriptors(repo).Where(d => !(bool)d.IsVirtual && d.EntityType.ToString().EndsWith("Root")))
        {
            List<object> ents; try { ents = ReadAll(repo, (object)d.EntityType); } catch { continue; }
            foreach (var e in ents)
            {
                var pk = e.GetType().GetProperty("ParentKey")?.GetValue(e);
                var ps = pk?.ToString();
                if (!string.IsNullOrEmpty(ps) && !ps!.Replace(" ", "").EndsWith(":-1")) continue;
                var k = e.GetType().GetProperty("Key")?.GetValue(e);
                var et = d.EntityType.ToString();
                if (k != null && !map.ContainsKey(et)) map[et] = k;
            }
        }
        return map;
    }

    static object RootKey(object entityType, int id)
    {
        var kt = FindType("Ico.Config.EntityUniqueKey");
        var ctor = kt.GetConstructors().First(c => c.GetParameters().Length == 2 && c.GetParameters()[0].ParameterType.IsInstanceOfType(entityType));
        return ctor.Invoke(new[] { entityType, (object)id });
    }

    sealed class SyncProgress<T> : IProgress<T>
    {
        readonly Action<object?> _a; public SyncProgress(Action<object?> a) => _a = a;
        public void Report(T value) => _a(value);
    }

    /// <summary>Readable text of a progress report / exception: ToString plus its public scalar and list properties.</summary>
    static string Describe(object? o)
    {
        if (o == null) return "null";
        var parts = new List<string>();
        if (o is Exception ex) parts.Add(ex.GetType().Name + ": " + ex.Message);
        else { var ts = o.ToString(); if (ts != o.GetType().FullName) parts.Add(ts ?? ""); }
        foreach (var p in o.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (p.GetIndexParameters().Length > 0 || p.Name is "StackTrace" or "TargetSite" or "Source" or "HResult" or "HelpLink" or "InnerException" or "Message" or "Data") continue;
            object? v; try { v = p.GetValue(o); } catch { continue; }
            if (v == null) continue;
            if (v is string or ValueType) { var sv = v.ToString(); if (!string.IsNullOrEmpty(sv) && sv != "0" && sv != "False") parts.Add($"{p.Name}={sv}"); }
            else if (v is IEnumerable en) { var items = en.Cast<object>().Take(10).Select(i => i is null or string or ValueType ? i?.ToString() : "{" + Describe(i) + "}").ToList(); if (items.Count > 0) parts.Add($"{p.Name}=[{string.Join("; ", items)}]"); }
        }
        return string.Join(", ", parts);
    }

    static object NewOptions(string type) => Activator.CreateInstance(FindType(type))!;

    static Type FindType(string full) =>
        AppDomain.CurrentDomain.GetAssemblies().Select(a => { try { return a.GetType(full); } catch { return null; } }).FirstOrDefault(t => t != null)
        ?? throw new TypeLoadException("type not found: " + full);

    static void Set(object o, string prop, object? value)
    {
        var p = o.GetType().GetProperty(prop)!;
        if (value is string s && p.PropertyType.IsEnum) value = Enum.Parse(p.PropertyType, s);
        p.SetValue(o, value);
    }
}
