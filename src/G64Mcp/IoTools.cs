using System.ComponentModel;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using ClosedXML.Excel;
using ModelContextProtocol.Server;

namespace G64Mcp;

/// <summary>P6: IO list (Excel/CSV) → AssetWorX tree + AlarmWorX sources + Hyper Historian tags + GraphWorX pages, in one go.</summary>
[McpServerToolType]
public static class IoTools
{
    static string J(object o) => JsonSerializer.Serialize(o, GdfxTools.Json);
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public sealed class IoPoint
    {
        public int Row;
        public string Area = "", Equipment = "", Point = "", Description = "", Tag = "", Type = "AI", Unit = "";
        public string? Min, Max, HiHi, Hi, Lo, LoLo, AlarmOn, Severity, AlarmText;
        public string Plc = "", Address = "", MelType = "";
        public int Decimals = 1;
        public bool Historize, Writable;
        public bool Digital => Type is "DI" or "DO";
        public string Label => string.IsNullOrWhiteSpace(Description) ? Point : Description;
        public bool HasAlarm => Digital ? !string.IsNullOrWhiteSpace(AlarmOn) : new[] { HiHi, Hi, Lo, LoLo }.Any(v => !string.IsNullOrWhiteSpace(v));
    }

    static readonly string[] Columns =
    {
        "Area", "Equipment", "Point", "Description", "Tag", "PLC", "Address", "DataType", "Type", "Unit", "Decimals", "Min", "Max",
        "HiHi", "Hi", "Lo", "LoLo", "AlarmOn", "Severity", "AlarmText", "Historize", "Writable",
    };

    static readonly string[] Help =
    {
        "Area / group (page)", "Equipment / machine (card)", "Point name (no / \\ , chars)", "Text shown on screen", "Server point (ua:..., svrsim:..., ac:...). Leave empty to use PLC + Address",
        "MELSEC PLC name (sheet PLC) → g64 creates the MELSEC device/tag, Tag = mel:<PLC>:<Area>/<Equipment>/<Point>", "PLC device: D100, M10, X1F, D200.3 ...", "Bool, Int, DInt, Word, DWord, UInt, UDInt, Real, LReal, String (default: DI/DO Bool, AI/AO Real if Decimals>0 else Int)",
        "AI / AO / DI / DO", "kW, °C, bar ...", "0-4 (AI/AO)", "Bar/range min", "Bar/range max",
        "Alarm HiHi value", "Alarm Hi value", "Alarm Lo value", "Alarm LoLo value", "DI/DO: value that is the alarm (1/0)", "1-1000 (default 500; HiHi/LoLo +200)", "Alarm message (default = Description)", "Y = log in Hyper Historian", "Y = operator can write (AO entry box / DO buttons)",
    };

    // ---------------- template ----------------
    [McpServerTool(Name = "io_template")]
    [Description("Write the IO-list Excel template (sheet 'IO' + 'Help') with example rows. Fill it, then run io_build.")]
    public static string Template([Description("Absolute path of the .xlsx to create")] string path)
    {
        path = Path.GetFullPath(path);
        if (File.Exists(path)) throw new InvalidOperationException("File exists; pick another name.");
        using var wb = new XLWorkbook();
        var ws = wb.AddWorksheet("IO");
        for (int c = 0; c < Columns.Length; c++)
        {
            var h = ws.Cell(1, c + 1); h.Value = Columns[c];
            h.Style.Font.Bold = true; h.Style.Font.FontColor = XLColor.White; h.Style.Fill.BackgroundColor = XLColor.FromHtml("#404040");
            ws.Cell(2, c + 1).Value = Help[c]; ws.Cell(2, c + 1).Style.Font.Italic = true; ws.Cell(2, c + 1).Style.Font.FontColor = XLColor.FromHtml("#6E6F72");
        }
        object?[][] ex =
        {
            new object?[] { "Utility", "MDB-01", "kW", "Active power", "svrsim:sine double slow 0 500", null, null, null, "AI", "kW", 1, 0, 500, 480, 450, null, null, null, null, null, "Y", "N" },
            new object?[] { "Utility", "MDB-01", "kWh", "Energy", "svrsim:ramp double med 0 99999", null, null, null, "AI", "kWh", 0, null, null, null, null, null, null, null, null, null, "Y", "N" },
            new object?[] { "Utility", "MDB-01", "Trip", "ACB trip", "svrsim:square bool 0:30", null, null, null, "DI", "", null, null, null, null, null, null, null, 1, 800, "MDB-01 ACB trip", "Y", "N" },
            new object?[] { "Utility", "AirComp-01", "Pressure", "Air pressure", "svrsim:sine double slow 5 8", null, null, null, "AI", "bar", 2, 0, 10, null, null, 5.5, 5, null, null, null, "Y", "N" },
            new object?[] { "Utility", "AirComp-01", "SetPoint", "Pressure setpoint", "localsim::AC01_SP:Double", null, null, null, "AO", "bar", 1, 0, 10, null, null, null, null, null, null, null, "N", "Y" },
            new object?[] { "Utility", "AirComp-01", "Run", "Running", "svrsim:square bool 1:00", null, null, null, "DI", "", null, null, null, null, null, null, null, null, null, null, "Y", "N" },
            new object?[] { "Utility", "AirComp-01", "StartCmd", "Start / Stop", "localsim::AC01_RUN:Boolean", null, null, null, "DO", "", null, null, null, null, null, null, null, null, null, null, "N", "Y" },
            new object?[] { "Production", "Line-1", "Count", "Good count", null, "PLC1", "D200", "DInt", "AI", "pcs", 0, 0, 5000, null, null, null, null, null, null, null, "Y", "N" },
        };
        for (int r = 0; r < ex.Length; r++)
            for (int c = 0; c < ex[r].Length; c++)
                if (ex[r][c] is { } v) ws.Cell(r + 3, c + 1).Value = XLCellValue.FromObject(v);
        ws.Columns().AdjustToContents(8, 60);
        var plc = wb.AddWorksheet("PLC");
        string[] ph = { "Name", "CPU", "IP", "Simulator", "Description" };
        string[] pv = { "PLC1", "R04", "192.168.3.39", "N", "Line PLC (built-in Ethernet)" };
        for (int c = 0; c < ph.Length; c++)
        {
            plc.Cell(1, c + 1).Value = ph[c]; plc.Cell(1, c + 1).Style.Font.Bold = true; plc.Cell(1, c + 1).Style.Font.FontColor = XLColor.White; plc.Cell(1, c + 1).Style.Fill.BackgroundColor = XLColor.FromHtml("#404040");
            plc.Cell(2, c + 1).Value = pv[c];
        }
        plc.Cell(4, 1).Value = "CPU: R04/R08/R16/R32/R120[EN], FX5U/FX5UJ/FX5S, Q03UDE/Q04UDEH/Q06UDEH/Q13UDEH/Q26UDEH, Q03UDV..Q26UDV, L02/L06/L26. Simulator=Y → GX Simulator3. Existing devices in Workbench are never changed.";
        plc.Columns().AdjustToContents(8, 60);
        var help = wb.AddWorksheet("Help");
        var lines = new[]
        {
            "IO list → g64 io_build", "",
            "One row = one point. Row 2 (italic) is the column help and is skipped.",
            "Area → asset folder + one overview page; Equipment → asset + card on the page + popup page.",
            "AssetWorX: \\EquipmentRoot\\<Project>\\<Area>\\<Equipment>\\<Point>  → screens bind ac:<Project>/<Area>/<Equipment>/<Point>",
            "AlarmWorX: \\Areas\\<Project>\\<Area>\\<Equipment>\\<Point> (AI = Alarm Limit - compat, DI = Digital - compat) on the raw Tag",
            "Hyper Historian: \\Data Collections\\<Project>\\<Area>\\<Equipment>\\<Point> (Historize = Y) on the raw Tag",
            "MELSEC: Tag empty + PLC + Address → MELSEC connector device (sheet PLC, only if new), tag groups <Area>/<Equipment>, tag <Point> = Address.",
            "Run io_build with dryRun=true first: it lists everything it will add, writes nothing.",
        };
        for (int i = 0; i < lines.Length; i++) help.Cell(i + 1, 1).Value = lines[i];
        help.Cell(1, 1).Style.Font.Bold = true; help.Cell(1, 1).Style.Font.FontSize = 14;
        wb.SaveAs(path);
        return J(new { created = path, rows = ex.Length, columns = Columns });
    }

    // ---------------- read ----------------
    public sealed record PlcDef(string Name, string Cpu, string Ip, bool Simulator, string Description);

    static List<Dictionary<string, string>> SheetRows(XLWorkbook wb, IXLWorksheet ws)
    {
        var rows = new List<Dictionary<string, string>>();
        var used = ws.RangeUsed(); if (used == null) return rows;
        int hr = used.FirstRow().RowNumber(), lastC = used.LastColumn().ColumnNumber();
        var hdr = Enumerable.Range(1, lastC).Select(c => ws.Cell(hr, c).GetFormattedString().Trim()).ToList();
        for (int r = hr + 1; r <= used.LastRow().RowNumber(); r++)
            rows.Add(hdr.Select((h, i) => (h, v: ws.Cell(r, i + 1).GetFormattedString().Trim())).Where(x => x.h != "").GroupBy(x => x.h, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First().v, StringComparer.OrdinalIgnoreCase));
        return rows;
    }

    public static (List<IoPoint> pts, List<string> issues) Read(string path, string? sheet = null) { var r = ReadAll(path, sheet); return (r.pts, r.issues); }

    public static (List<IoPoint> pts, List<string> issues, List<PlcDef> plcs) ReadAll(string path, string? sheet = null)
    {
        var rows = new List<Dictionary<string, string>>();
        var plcs = new List<PlcDef>();
        if (path.EndsWith(".csv", StringComparison.OrdinalIgnoreCase))
        {
            var csv = IcoCsv.Parse("#IO\r\n" + File.ReadAllText(path).Replace("\r\n", "\n").Replace("\n", "\r\n"));
            var s = csv.Sections[0];
            for (int i = 0; i < s.Rows.Count; i++)
                rows.Add(s.Header.Select((h, c) => (h, v: c < s.Rows[i].Count ? s.Rows[i][c] : "")).ToDictionary(x => x.h.Trim(), x => x.v.Trim(), StringComparer.OrdinalIgnoreCase));
        }
        else
        {
            using var wb = new XLWorkbook(path);
            var ws = sheet != null ? wb.Worksheet(sheet) : wb.Worksheets.FirstOrDefault(w => w.Name.Equals("IO", StringComparison.OrdinalIgnoreCase)) ?? wb.Worksheet(1);
            rows = SheetRows(wb, ws);
            if (rows.Count == 0) throw new ArgumentException("sheet is empty");
            if (wb.Worksheets.FirstOrDefault(w => w.Name.Equals("PLC", StringComparison.OrdinalIgnoreCase)) is { } pw)
                foreach (var d in SheetRows(wb, pw))
                    if (d.TryGetValue("Name", out var n) && n != "" && !n.StartsWith("CPU:"))
                        plcs.Add(new PlcDef(n, d.GetValueOrDefault("CPU", "R04"), d.GetValueOrDefault("IP", ""),
                            d.GetValueOrDefault("Simulator", "").StartsWith("Y", StringComparison.OrdinalIgnoreCase), d.GetValueOrDefault("Description", "")));
        }
        var pts = new List<IoPoint>(); var issues = new List<string>();
        string G(Dictionary<string, string> d, params string[] keys) { foreach (var k in keys) if (d.TryGetValue(k, out var v) && v != "") return v; return ""; }
        string? N(Dictionary<string, string> d, string k) { var v = G(d, k); return v == "" ? null : v; }
        bool Y(string v) => v.Length > 0 && "Y1TX".Contains(char.ToUpperInvariant(v[0])) || v.Equals("yes", StringComparison.OrdinalIgnoreCase);
        int rowNo = 1;
        foreach (var d in rows)
        {
            rowNo++;
            var area = G(d, "Area", "Group"); var eq = G(d, "Equipment", "Device", "Machine"); var pt = G(d, "Point", "Name", "Signal"); var tag = G(d, "Tag", "PointName"); var plc = G(d, "PLC"); var addr = G(d, "Address").ToUpperInvariant();
            if (area.StartsWith("Area / group")) continue; // help row
            if (area == "" && eq == "" && pt == "" && tag == "" && addr == "") continue;
            var p = new IoPoint
            {
                Row = rowNo, Area = area, Equipment = eq, Point = pt, Description = G(d, "Description", "Desc"), Tag = tag,
                Type = G(d, "Type", "IOType").ToUpperInvariant(), Unit = G(d, "Unit", "Units"),
                Min = N(d, "Min"), Max = N(d, "Max"), HiHi = N(d, "HiHi"), Hi = N(d, "Hi"), Lo = N(d, "Lo"), LoLo = N(d, "LoLo"),
                AlarmOn = N(d, "AlarmOn"), Severity = N(d, "Severity"), AlarmText = N(d, "AlarmText"),
                Historize = Y(G(d, "Historize", "HH", "Log")), Writable = Y(G(d, "Writable", "Write")),
                Plc = plc, Address = addr, MelType = G(d, "DataType"),
            };
            if (p.Type == "") p.Type = "AI";
            if (int.TryParse(G(d, "Decimals"), out var dec)) p.Decimals = Math.Clamp(dec, 0, 4); else if (p.Type is "AI" or "AO") p.Decimals = 1;
            var bad = new List<string>();
            if (area == "") bad.Add("Area empty"); if (eq == "") bad.Add("Equipment empty"); if (pt == "") bad.Add("Point empty"); if (tag == "" && (plc == "" || addr == "")) bad.Add("Tag empty (or give PLC + Address)");
            if (tag == "" && addr != "" && !System.Text.RegularExpressions.Regex.IsMatch(addr, @"^[A-Z]{1,3}[0-9A-F]+(\.[0-9A-F])?$")) bad.Add($"Address '{addr}' (e.g. D100, M10, X1F, D200.3)");
            if (p.MelType != "" && !MelTypes.ContainsKey(p.MelType)) bad.Add($"DataType '{p.MelType}' ({string.Join("/", MelTypes.Keys)})");
            if (tag != "") { p.Plc = ""; p.Address = ""; }
            else if (plc != "")
                // MelDataProvider MelPointName regex: every element of mel:<dev>:<group>/<tag> must be [\w space - ( )]
                foreach (var (what, v) in new[] { ("PLC", plc), ("Area", area), ("Equipment", eq), ("Point", pt) })
                    if (v != "" && !MelName.IsMatch(v)) bad.Add($"{what} '{v}' can't be a MELSEC name (letters, digits, _ - ( ) and spaces only)");
            if (p.Type is not ("AI" or "AO" or "DI" or "DO")) bad.Add($"Type '{p.Type}' (AI/AO/DI/DO)");
            foreach (var (n, v) in new[] { ("Area", area), ("Equipment", eq), ("Point", pt) })
                if (v.IndexOfAny(new[] { '/', '\\', ',', '"', '#', '<', '>' }) >= 0) bad.Add($"{n} '{v}' has / \\ , \" # < >");
            foreach (var (n, v) in new[] { ("Min", p.Min), ("Max", p.Max), ("HiHi", p.HiHi), ("Hi", p.Hi), ("Lo", p.Lo), ("LoLo", p.LoLo), ("Severity", p.Severity) })
                if (v != null && !double.TryParse(v, NumberStyles.Float, Inv, out _)) bad.Add($"{n} '{v}' not a number");
            if (bad.Count > 0) { issues.Add($"row {rowNo}: {string.Join("; ", bad)} → skipped"); continue; }
            pts.Add(p);
        }
        foreach (var dup in pts.GroupBy(p => $"{p.Area}/{p.Equipment}/{p.Point}", StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
        {
            issues.Add($"duplicate {dup.Key} (rows {string.Join(",", dup.Select(p => p.Row))}) → kept first");
            foreach (var extra in dup.Skip(1)) pts.Remove(extra);
        }
        foreach (var pl in pts.Where(p => p.Plc != "").Select(p => p.Plc).Distinct(StringComparer.OrdinalIgnoreCase))
            if (!plcs.Any(x => x.Name.Equals(pl, StringComparison.OrdinalIgnoreCase)))
                issues.Add($"PLC '{pl}' not in sheet PLC: its tags are added only if the device already exists in Workbench");
        return (pts, issues, plcs);
    }

    // ---------------- MELSEC connector ----------------
    static readonly System.Text.RegularExpressions.Regex MelName = new(@"^[\w_ \-()]+$");

    static readonly Dictionary<string, int> MelTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Bool"] = 0, ["Word"] = 2, ["UInt"] = 4, ["Int"] = 8, ["DWord"] = 16, ["UDInt"] = 32, ["ULInt"] = 64, ["LInt"] = 128,
        ["Real"] = 256, ["LReal"] = 512, ["String"] = 2048, ["WString"] = 4096, ["Bcd16"] = 16384, ["Bcd32"] = 32768, ["DInt"] = 65536,
    };

    // Melco.Definitions.v1.CpuType / CpuSeries (from MelDefinitions.dll)
    static readonly Dictionary<string, int> CpuTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["R04"] = 4097, ["R08"] = 4098, ["R16"] = 4099, ["R32"] = 4100, ["R120"] = 4101, ["R04EN"] = 4104, ["R08EN"] = 4105, ["R16EN"] = 4106, ["R32EN"] = 4107, ["R120EN"] = 4108,
        ["R08P"] = 4354, ["R16P"] = 4355, ["R32P"] = 4356, ["R120P"] = 4357,
        ["FX5U"] = 528, ["FX5UJ"] = 529, ["FX5S"] = 530, ["FX3U"] = 520, ["FX3G"] = 521, ["FX3S"] = 522,
        ["Q03UDE"] = 144, ["Q04UDEH"] = 145, ["Q06UDEH"] = 146, ["Q13UDEH"] = 147, ["Q26UDEH"] = 148, ["Q10UDEH"] = 149, ["Q20UDEH"] = 150, ["Q50UDEH"] = 152, ["Q100UDEH"] = 154,
        ["Q03UDV"] = 209, ["Q04UDV"] = 210, ["Q06UDV"] = 211, ["Q13UDV"] = 212, ["Q26UDV"] = 213, ["L02"] = 161, ["L06"] = 165, ["L26"] = 164, ["L26BT"] = 162,
    };
    static int CpuSeries(string cpu) => cpu.StartsWith("FX5", StringComparison.OrdinalIgnoreCase) ? 8 : cpu.StartsWith("FX", StringComparison.OrdinalIgnoreCase) ? 128
        : cpu.StartsWith("Q", StringComparison.OrdinalIgnoreCase) ? 16 : cpu.StartsWith("L", StringComparison.OrdinalIgnoreCase) ? 64 : 0;

    // Mel.DataProvider.Definition.Easysocket.ESConnectionChannelMaster: EthernetWithIp_<series>, GX_Simulator3
    static int Channel(string cpu, bool sim) => sim ? 190 : CpuSeries(cpu) switch { 8 => 66, 16 => 105, 64 => 158, _ => 35 };

    static string MelPath(IoPoint p) => $"mel:{p.Plc}:{p.Area}/{p.Equipment}/{p.Point}";

    static int MelType(IoPoint p) => p.MelType != "" ? MelTypes[p.MelType] : p.Digital ? 0 : p.Decimals > 0 ? 256 : 8;

    static readonly string[] DevHeader = "{LocationPath},Name,IsConnectionChannel,ConnectionChannel,SingleNetworkNumber,SingleStationNumber,TargetSystem,TargetPlc,CpuSeries,CpuType,UseSimulator,InterfacePc,NetworkPc,StationPc,StationType,IpAddressPc,PortPc,ConnectPort,BoardNumber,InterfacePlc,ProtocolType,IpAddressPlc,DestinationPortNumber,IoNumber,NetworkPlc,StationPlc,ConnectionModule,TransmissionSpeed,Control,EnableMultiCpu,MultiCpu,EnableRedundant,RedundantMode,SystemNumber,PLCNumber,EncodingType,Description,Enable,Timeout,Retry,MergeGap".Split(',');

    static async Task<string?> MelsecCsv(List<IoPoint> pts, List<PlcDef> plcs, string profile, List<string> notes, CancellationToken ct)
    {
        var mel = pts.Where(p => p.Plc != "").ToList();
        if (mel.Count == 0) return null;
        var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var (_, files, _) = await WbTools.ExportInternal(profile, "melsec", ct);
        foreach (var (_, f) in files)
            if (IcoCsv.Load(f).Find("Melco.Definitions.MelcoMelsecDevice") is { } ds)
                foreach (var r in ds.Rows) existing.Add(r[ds.Col("Name")]);
        var devs = new List<string[]>();
        foreach (var name in mel.Select(p => p.Plc).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (existing.Contains(name)) { notes.Add($"MELSEC device {name} exists: settings left as they are"); continue; }
            var d = plcs.FirstOrDefault(x => x.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                ?? throw new ArgumentException($"PLC {name} is not in Workbench and not in sheet PLC");
            var cpu = d.Cpu.ToUpperInvariant().Replace("CPU", "").Trim();
            if (!CpuTypes.TryGetValue(cpu, out var ct2)) throw new ArgumentException($"CPU '{d.Cpu}' unknown ({string.Join(", ", CpuTypes.Keys)})");
            // values = a working R04CPU device exported from Workbench (CH Autoparts, Oct 2026); Ethernet = PC Ethernet(4) → CPU built-in Ethernet with IP(256), TCP
            var v = new Dictionary<string, string>
            {
                ["{LocationPath}"] = "", ["Name"] = d.Name, ["IsConnectionChannel"] = "True", ["ConnectionChannel"] = Channel(cpu, d.Simulator).ToString(Inv), ["SingleNetworkNumber"] = "1", ["SingleStationNumber"] = "0",
                ["TargetSystem"] = "0", ["TargetPlc"] = "1023", ["CpuSeries"] = CpuSeries(cpu).ToString(Inv), ["CpuType"] = ct2.ToString(Inv), ["UseSimulator"] = d.Simulator ? "True" : "False",
                ["InterfacePc"] = d.Simulator ? "2" : "4", ["NetworkPc"] = "1", ["StationPc"] = "1", ["StationType"] = "1", ["IpAddressPc"] = "", ["PortPc"] = "80", ["ConnectPort"] = "1", ["BoardNumber"] = "1",
                ["InterfacePlc"] = d.Simulator ? "2" : "256", ["ProtocolType"] = "0", ["IpAddressPlc"] = d.Simulator ? "" : d.Ip, ["DestinationPortNumber"] = "0", ["IoNumber"] = "1023",
                ["NetworkPlc"] = "1", ["StationPlc"] = "1", ["ConnectionModule"] = "0", ["TransmissionSpeed"] = "115200", ["Control"] = "0", ["EnableMultiCpu"] = "False", ["MultiCpu"] = "1",
                ["EnableRedundant"] = "False", ["RedundantMode"] = "1023", ["SystemNumber"] = "1", ["PLCNumber"] = "1", ["EncodingType"] = "0", ["Description"] = d.Description, ["Enable"] = "True",
                ["Timeout"] = "3", ["Retry"] = "3", ["MergeGap"] = "64",
            };
            devs.Add(DevHeader.Select(h => v[h]).ToArray());
            notes.Add($"MELSEC device {d.Name} ({cpu}, {(d.Simulator ? "GX Simulator3" : "Ethernet " + d.Ip)}) added: check it with Test Connection in Workbench");
        }
        var groups = new List<string[]>();
        foreach (var g in mel.Select(p => (p.Plc, p.Area)).Distinct()) groups.Add(new[] { $"[{g.Plc}]", g.Area, "" });
        foreach (var g in mel.Select(p => (p.Plc, p.Area, p.Equipment)).Distinct()) groups.Add(new[] { $"[{g.Plc}]\\{g.Area}", g.Equipment, "" });
        var tags = mel.Select(p => new[]
        {
            $"[{p.Plc}]\\{p.Area}\\{p.Equipment}", p.Point, "", p.Address, "False", "32", "0", "0", "0", "0", "0", "0", p.Description, "True", MelType(p).ToString(Inv), "1000", "False",
        }).ToList();
        return Csv(
            ("Melco.Definitions.MelcoMelsecDevice", DevHeader, devs),
            ("Melco.Definitions.MelcoMelsecTagGroup", new[] { "{LocationPath}", "Name", "Description" }, groups),
            ("Melco.Definitions.MelcoMelsecTag", "{LocationPath},Name,StructureID,IoAddress,IsArray,StringLength,LowerBoundDim1,ElementDim1,LowerBoundDim2,ElementDim2,LowerBoundDim3,ElementDim3,Description,Enable,DataType,PollingRate,UseNameAsIoAddress".Split(','), tags));
    }

    // ---------------- build ----------------
    [McpServerTool(Name = "io_build")]
    [Description("Generate a whole project from an IO list (.xlsx from io_template, or .csv with the same columns): " +
        "AssetWorX tree (\\<project>\\<Area>\\<Equipment> with properties bound to the Tag), AlarmWorX limit/digital alarms, Hyper Historian tags (Historize=Y), " +
        "and GraphWorX pages (overview with area buttons, one page per Area with a card per Equipment, one popup per Equipment with every point, entry boxes for AO and ON/OFF buttons for DO). " +
        "dryRun=true (default) writes nothing and reports every planned change. Config writes go through wb_apply (snapshot + ICONICS import + verify), so the profile must allowWrite. Re-running updates in place.")]
    public static async Task<string> Build(
        [Description("IO list path (.xlsx or .csv)")] string ioList,
        [Description("Project name: top-level folder in assets/alarms/HH and the display file prefix")] string project,
        [Description("WB profile (wb_profile)")] string profile = "local-test",
        [Description("Folder for the generated .gdfx (default: <IO list folder>\\Displays)")] string? displayFolder = null,
        [Description("Parts to build: melsec, assets, alarms, hh, displays")] string[]? parts = null,
        [Description("HH collector group path (default: first collector group found)")] string? hhCollectorGroup = null,
        [Description("Overwrite existing generated displays (backups kept)")] bool overwriteDisplays = true,
        bool dryRun = true, string? sheet = null,
        [Description("FileVersion for new pages (default: a sibling .gdfx in the folder, else 10.97.212.00 for a v10 profile, else the installed version)")] string? fileVersion = null,
        [Description("Write even though the target DB is not the project active in Workbench (only if the user asked for that project)")] bool allowInactiveProject = false,
        CancellationToken ct = default)
    {
        WbTools.AllowInactiveScope.Value = allowInactiveProject;
        ioList = Path.GetFullPath(ioList);
        if (project.IndexOfAny(new[] { '/', '\\', ',', '"', '#' }) >= 0) throw new ArgumentException("project name must not contain / \\ , \" #");
        var want = new HashSet<string>(parts ?? new[] { "melsec", "assets", "alarms", "hh", "displays" }, StringComparer.OrdinalIgnoreCase);
        var (pts, issues, plcs) = ReadAll(ioList, sheet);
        foreach (var p in pts.Where(p => p.Plc != "")) p.Tag = MelPath(p);
        if (pts.Count == 0) return J(new { error = "no valid rows", issues });
        var result = new Dictionary<string, object?>
        {
            ["ioList"] = ioList, ["project"] = project, ["profile"] = profile, ["dryRun"] = dryRun,
            ["points"] = pts.Count, ["areas"] = pts.Select(p => p.Area).Distinct().Count(), ["equipment"] = pts.Select(p => p.Area + "/" + p.Equipment).Distinct().Count(),
            ["issues"] = issues,
        };
        var notes = new List<string>();
        if (want.Contains("melsec"))
        {
            var csv = await MelsecCsv(pts, plcs, profile, notes, ct);
            if (csv != null) result["melsec"] = Summ(await WbTools.Apply("melsec", profile, csv, root: "_top", dryRun: dryRun, ct: ct));
        }
        if (want.Contains("assets")) result["assets"] = Summ(await WbTools.Apply("assets", profile, await AssetsCsv(project, pts, profile, notes, ct), root: "AcEquipmentRoot", dryRun: dryRun, ct: ct));
        if (want.Contains("alarms"))
        {
            var csv = AlarmsCsv(project, pts, await AlarmTypeInputs(profile, ct), notes);
            result["alarms"] = csv == null ? "no alarm limits in the IO list" : Summ(await WbTools.Apply("alarms", profile, csv, root: "AlmsAreasRoot", dryRun: dryRun, ct: ct));
        }
        if (want.Contains("hh"))
        {
            var csv = await HhCsv(project, pts, profile, hhCollectorGroup, notes, ct);
            result["hh"] = csv == null ? "no Historize=Y rows" : Summ(await WbTools.Apply("hh", profile, csv, root: "HHDataCollectionsRoot", dryRun: dryRun, ct: ct));
        }
        if (want.Contains("displays"))
        {
            var folder = Path.GetFullPath(displayFolder ?? Path.Combine(Path.GetDirectoryName(ioList)!, "Displays"));
            var hasSibling = Directory.Exists(folder) && Directory.EnumerateFiles(folder, "*.gdfx").Any(f => !Path.GetFileName(f).StartsWith(FileSafe(project) + "_"));
            var fv = fileVersion ?? (hasSibling ? GdfxDoc.PickFileVersion(folder) : WbTools.Profile(profile).Version == "v10" ? "10.97.212.00" : GdfxDoc.PickFileVersion(folder));
            result["displays"] = await Displays(project, pts, folder, dryRun, overwriteDisplays, fv, ct);
        }
        if (notes.Count > 0) result["notes"] = notes.Distinct().ToList();
        return J(result);
    }

    static object Summ(string applyJson)
    {
        var n = JsonNode.Parse(applyJson)!.AsObject();
        n.Remove("changes"); // can be thousands of lines; summary + snapshot is enough
        return n;
    }

    static string Csv(params (string type, string[] header, IEnumerable<string[]> rows)[] secs)
    {
        var f = new IcoCsv();
        foreach (var (t, h, rows) in secs)
        {
            var s = new IcoCsv.Section { Type = t, Header = h.ToList() };
            foreach (var r in rows) s.Rows.Add(r.ToList());
            if (s.Rows.Count > 0) f.Sections.Add(s);
        }
        return f.ToString();
    }

    static string AcPath(string project, IoPoint p) => $"ac:{project}/{p.Area}/{p.Equipment}/{p.Point}";

    // ----- AssetWorX -----
    static async Task<string> AssetsCsv(string project, List<IoPoint> pts, string profile, List<string> notes, CancellationToken ct)
    {
        // known units (UnitsRoot) and a level for the top folder
        var units = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var (_, files, _) = await WbTools.ExportInternal(profile, "assets", ct);
            foreach (var (_, file) in files)
                foreach (var s in IcoCsv.Load(file).Sections)
                    if (s.Col("{LocationPath}") is int lp && lp >= 0 && s.Col("Name") is int nm && nm >= 0)
                        foreach (var r in s.Rows.Where(r => r[lp].EndsWith("\\UnitsRoot", StringComparison.OrdinalIgnoreCase))) units.Add(r[nm]);
        }
        catch (Exception ex) { notes.Add("units lookup failed: " + ex.Message); }
        var eqRows = new List<string[]> { new[] { "\\EquipmentRoot", project, "True" } };
        foreach (var a in pts.Select(p => p.Area).Distinct()) eqRows.Add(new[] { $"\\EquipmentRoot\\{project}", a, "True" });
        foreach (var e in pts.Select(p => (p.Area, p.Equipment)).Distinct()) eqRows.Add(new[] { $"\\EquipmentRoot\\{project}\\{e.Area}", e.Equipment, "True" });
        var missingUnits = new HashSet<string>();
        var propRows = pts.Select(p =>
        {
            var unit = "";
            if (p.Unit != "") { if (units.Contains(p.Unit)) unit = "\\ConfigurationRoot\\SystemPropertiesRoot\\UnitsRoot\\" + p.Unit; else missingUnits.Add(p.Unit); }
            return new[] { $"\\EquipmentRoot\\{project}\\{p.Area}\\{p.Equipment}", p.Point, p.Description, "True", unit, p.Min ?? "", p.Max ?? "", "2", p.Tag, "0" };
        });
        var csv = Csv(
            ("Equipment", new[] { "{LocationPath}", "Name", "Enabled" }, eqRows),
            ("EquipmentProperty", new[] { "{LocationPath}", "Name", "Description", "Enabled", "UnitOfMeasureID", "RangeMinimum", "RangeMaximum", "RealtimePointType", "RealtimePointName", "RealtimeDataType" }, propRows.ToList()));
        if (missingUnits.Count > 0) notes.Add($"units not in AssetWorX UnitsRoot (left blank on the asset, still shown on screens): {string.Join(", ", missingUnits)}");
        return csv;
    }

    // ----- AlarmWorX -----
    /// <summary>Alarm type → its input names, read from the target DB (names differ between versions, e.g. v10 'AlarmiMessageText').</summary>
    static async Task<Dictionary<string, List<string>>> AlarmTypeInputs(string profile, CancellationToken ct)
    {
        var map = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        var (_, files, _) = await WbTools.ExportInternal(profile, "alarms", ct);
        foreach (var (_, file) in files)
            if (IcoCsv.Load(file).Find("AlmsTypeInput") is { } s)
            {
                int lp = s.Col("{LocationPath}"), nm = s.Col("Name");
                foreach (var r in s.Rows) { if (!map.TryGetValue(r[lp], out var l)) map[r[lp]] = l = new(); l.Add(r[nm]); }
            }
        return map;
    }

    static string? AlarmsCsv(string project, List<IoPoint> pts, Dictionary<string, List<string>> typeInputs, List<string> notes)
    {
        var al = pts.Where(p => p.HasAlarm).ToList();
        if (al.Count == 0) return null;
        var areas = new List<string[]> { new[] { "\\Areas", project, "True" } };
        foreach (var a in al.Select(p => p.Area).Distinct()) areas.Add(new[] { $"\\Areas\\{project}", a, "True" });
        foreach (var e in al.Select(p => (p.Area, p.Equipment)).Distinct()) areas.Add(new[] { $"\\Areas\\{project}\\{e.Area}", e.Equipment, "True" });
        var srcs = new List<string[]>(); var inputs = new List<string[]>();
        string Q(string s) => "\"" + s.Replace("\"", "'") + "\"";
        // compat types first; else the project's own types (e.g. \Types\Limit = Hi only, \Types\Digital = alarm when DataSource true)
        string PickType(bool digital)
        {
            var want = digital ? "\\Types\\Digital - compat" : "\\Types\\Alarm Limit - compat";
            if (typeInputs.ContainsKey(want)) return want;
            var alt = typeInputs.Where(kv => kv.Value.Contains("DataSource", StringComparer.OrdinalIgnoreCase)
                    && (digital ? kv.Key.Split('\\').Last().StartsWith("Digital", StringComparison.OrdinalIgnoreCase)
                                : kv.Value.Any(i => i.EndsWith("Value", StringComparison.OrdinalIgnoreCase) && (i.StartsWith("Hi") || i.StartsWith("Lo")))))
                .OrderByDescending(kv => kv.Value.Count).Select(kv => kv.Key).FirstOrDefault();
            if (alt != null) notes.Add($"{(digital ? "digital" : "limit")} alarms use this project's type {alt} ({want} not in the config)");
            return alt ?? want;
        }
        foreach (var p in al)
        {
            var type = PickType(p.Digital);
            var loc = $"\\Areas\\{project}\\{p.Area}\\{p.Equipment}";
            srcs.Add(new[] { loc, p.Point, p.Label, "True", type });
            var me = $"{loc}\\{p.Point}";
            if (!typeInputs.TryGetValue(type, out var known)) { notes.Add($"alarm type {type} not in this config: {p.Area}/{p.Equipment}/{p.Point} skipped"); srcs.RemoveAt(srcs.Count - 1); continue; }
            void In(string name, string value, bool quiet = false)
            {
                // exact, else same name ignoring case / one-letter typos of the ICONICS version (AlarmMessageText vs AlarmiMessageText)
                var real = known.FirstOrDefault(k => k.Equals(name, StringComparison.OrdinalIgnoreCase))
                        ?? known.FirstOrDefault(k => k.Length == name.Length + 1 && Enumerable.Range(0, k.Length).Any(i => k.Remove(i, 1).Equals(name, StringComparison.OrdinalIgnoreCase)));
                if (real == null) { if (!quiet) notes.Add($"input {name} not in {type}; skipped"); return; }
                inputs.Add(new[] { me, $"{type}\\{real}", value });
            }
            var sev = int.TryParse(p.Severity, out var sv) ? Math.Clamp(sv, 1, 1000) : 500;
            var text = p.AlarmText ?? $"{p.Equipment} {p.Label}";
            In("DataSource", p.Tag);
            bool compat = type.EndsWith("compat", StringComparison.OrdinalIgnoreCase);
            if (!compat) In("Severity", sev.ToString(Inv), true);
            if (p.Digital)
            {
                if (compat) In("AlarmValue", p.AlarmOn!);
                else if (p.AlarmOn is "0" or "False" or "false") notes.Add($"{type} alarms when the value is TRUE; {p.Area}/{p.Equipment}/{p.Point} has AlarmOn={p.AlarmOn} → check in Workbench");
                In("AlarmSeverity", sev.ToString(Inv), !compat);
                In("AlarmMessageText", Q(text));
                In("NormalMessageText", Q(text + " normal"));
            }
            else
            {
                In("BaseText", Q(text + " "), !compat);
                var lims = new[] { ("HiHi", p.HiHi, 200), ("Hi", p.Hi, 0), ("Lo", p.Lo, 0), ("LoLo", p.LoLo, 200) }.Where(l => !string.IsNullOrWhiteSpace(l.Item2)).ToList();
                bool Has(string n) => known.Any(k => k.Equals(n, StringComparison.OrdinalIgnoreCase));
                if (!compat)
                {
                    // project type with fewer limits: keep the most important one it can hold (Hi ← HiHi, Lo ← LoLo)
                    var kept = new List<(string, string?, int)>();
                    foreach (var side in new[] { "Hi", "Lo" })
                    {
                        var mine = lims.Where(l => l.Item1.StartsWith(side)).ToList();
                        if (mine.Count == 0) continue;
                        if (Has(side + side + "Value") || mine.All(l => Has(l.Item1 + "Value"))) { kept.AddRange(mine.Where(l => Has(l.Item1 + "Value"))); continue; }
                        if (Has(side + "Value")) { var pick = mine.FirstOrDefault(l => l.Item1 == side); if (pick.Item1 == null) pick = mine[0]; kept.Add((side, pick.Item2, pick.Item3)); if (mine.Count > 1) notes.Add($"{type} has one {side} limit: {p.Area}/{p.Equipment}/{p.Point} uses {pick.Item2}"); }
                        else notes.Add($"{type} has no {side} limit: {side} alarm of {p.Area}/{p.Equipment}/{p.Point} not created");
                    }
                    lims = kept;
                }
                foreach (var (lim, v, bump) in lims)
                {
                    In(lim + "Value", v!);
                    In(lim + "Severity", Math.Clamp(sev + bump, 1, 1000).ToString(Inv), !compat);
                    In(lim + "MessageText", Q(lim.ToUpperInvariant() + " " + v + (p.Unit != "" ? " " + p.Unit : "")));
                }
                In("NormalMessageText", Q("normal"));
            }
        }
        return Csv(
            ("AlmsArea", new[] { "{LocationPath}", "Name", "Enabled" }, areas),
            ("AlmsSource", new[] { "{LocationPath}", "Name", "Description", "Enabled", "TypeID" }, srcs),
            ("AlmsSourceInput", new[] { "{LocationPath}", "TypeInputID", "Value" }, inputs));
    }

    // ----- Hyper Historian -----
    static async Task<string?> HhCsv(string project, List<IoPoint> pts, string profile, string? group, List<string> notes, CancellationToken ct)
    {
        var hh = pts.Where(p => p.Historize).ToList();
        if (hh.Count == 0) return null;
        if (group == null)
        {
            var (_, files, _) = await WbTools.ExportInternal(profile, "hh", ct);
            foreach (var (_, file) in files)
                foreach (var s in IcoCsv.Load(file).Sections.Where(s => s.Type.Contains("CollectorGroup", StringComparison.OrdinalIgnoreCase)))
                    if (s.Rows.Count > 0) { group = IcoCsv.FullPath(s, s.Rows[0]); break; }
            if (group == null) throw new InvalidOperationException("No Hyper Historian collector group exists; create one in Workbench or pass hhCollectorGroup.");
            notes.Add("HH collector group: " + group);
        }
        var folders = new List<string[]> { new[] { "\\Data Collections", project } };
        foreach (var a in hh.Select(p => p.Area).Distinct()) folders.Add(new[] { $"\\Data Collections\\{project}", a });
        foreach (var e in hh.Select(p => (p.Area, p.Equipment)).Distinct()) folders.Add(new[] { $"\\Data Collections\\{project}\\{e.Area}", e.Equipment });
        var tags = hh.Select(p => new[]
        {
            $"\\Data Collections\\{project}\\{p.Area}\\{p.Equipment}", p.Point, p.Label, p.Description, p.Tag, p.Unit,
            p.Max ?? "100", p.Min ?? "0", group, "True", "True", p.Digital ? "True" : "False",
        }).ToList();
        return Csv(
            ("Ico.HH.BusinessEntities.HHFolder", new[] { "{LocationPath}", "Name" }, folders),
            ("Ico.HH.BusinessEntities.HHTag", new[] { "{LocationPath}", "Name", "DisplayName", "Description", "DataSource", "EngineeringUnits", "HighRange", "LowRange", "CollectorGroupID", "IsCollected", "Enabled", "SteppedInterpretation" }, tags));
    }

    // ----- GraphWorX -----
    const int PageW = 1920, PageH = 1080, CardW = 440, ColGap = 24, RowH = 34, Left = 40, Top = 150;

    static string FileSafe(string s) => string.Concat(s.Select(c => Path.GetInvalidFileNameChars().Contains(c) || c == ' ' ? '_' : c));

    static async Task<object> Displays(string project, List<IoPoint> pts, string folder, bool dryRun, bool overwrite, string fv, CancellationToken ct)
    {
        var areas = pts.GroupBy(p => p.Area).ToList();
        var pages = new List<(string file, int w, int h, List<object> comps)>();
        string AreaFile(string a) => $"{FileSafe(project)}_{FileSafe(a)}.gdfx";
        string PopFile(string a, string e) => $"{FileSafe(project)}_{FileSafe(a)}_{FileSafe(e)}_Popup.gdfx";
        string TrendFile(string a) => $"{FileSafe(project)}_{FileSafe(a)}_Trend.gdfx";
        string AlarmFile() => $"{FileSafe(project)}_Alarms.gdfx";
        bool anyAlarm = pts.Any(p => p.HasAlarm);
        string HhPen(IoPoint p) => $"hh:\\Configuration\\{project}\\{p.Area}\\{p.Equipment}:{p.Point}";

        object Header(string title, string? sub) => new { type = "group", x = 0, y = 0, children = new object[]
        {
            new { type = "rect", x = 0, y = 0, w = PageW, h = 80, fill = "#FF404040" },
            new { type = "rect", x = 0, y = 80, w = PageW, h = 4, fill = "#FFFF0000" },
            new { type = "text", x = 40, y = 18, text = title, size = 30, color = "#FFFFFFFF", bold = true },
            new { type = "text", x = 40 + 0, y = 54, text = sub ?? "", size = 13, color = "#FFD0D0D0" },
            new { type = "clock", x = PageW - 260, y = 24, mode = "DateAndTime", format = "dd-MM-yyyy  HH:mm:ss", size = 20, color = "#FFFFFFFF" },
        } };

        // overview
        var nav = new List<object>();
        int i = 0;
        foreach (var a in areas)
        {
            int col = i % 4, row = i / 4; i++;
            var eqs = a.Select(p => p.Equipment).Distinct().Count();
            nav.Add(new { type = "card", x = Left + col * (CardW + ColGap), y = Top + row * 200, w = CardW, h = 180, title = a.Key, children = new object[]
            {
                new { type = "text", x = 16, y = 52, text = $"{eqs} equipment · {a.Count()} points", size = 15, color = "#FF404040" },
                new { type = "text", x = 16, y = 80, text = $"{a.Count(p => p.HasAlarm)} alarms · {a.Count(p => p.Historize)} logged", size = 13, color = "#FF6E6F72" },
                new { type = "button", x = CardW - 172, y = 120, w = 156, h = 44, label = "OPEN", palette = "BLUE", action = new { nav = AreaFile(a.Key) } },
            } });
        }
        var ov = new List<object> { Header(project + " – Overview", $"{areas.Count} areas · {pts.Count} points") };
        if (anyAlarm)
        {
            ov.Add(new { type = "button", x = PageW - 420, y = 18, w = 130, h = 44, label = "ALARMS", palette = "RED", action = new { nav = AlarmFile() } });
            // live alarm strip under the area cards when there is room
            var yA = Top + (areas.Count + 3) / 4 * 200 + 10;
            if (PageH - 20 - yA >= 240) ov.Add(new { type = "alarms", x = Left, y = yA, w = PageW - 2 * Left, h = PageH - 20 - yA, source = $"ae:/{project}", title = "Active alarms" });
        }
        pages.Add(($"{FileSafe(project)}_Overview.gdfx", PageW, PageH, ov.Concat(nav).ToList()));

        // project alarm page
        if (anyAlarm)
            pages.Add((AlarmFile(), PageW, PageH, new List<object>
            {
                Header($"{project} – Alarms", $"{pts.Count(p => p.HasAlarm)} alarm sources · ae:/{project}"),
                new { type = "button", x = PageW - 420, y = 18, w = 130, h = 44, label = "OVERVIEW", palette = "SLATE", action = new { nav = $"{FileSafe(project)}_Overview.gdfx" } },
                new { type = "alarms", x = Left, y = Top - 40, w = PageW - 2 * Left, h = PageH - Top + 20, source = $"ae:/{project}", title = project },
            }));

        // trend pages: one chart per equipment with Historize points (history from HH)
        foreach (var a in areas)
        {
            var eqs = a.Where(p => p.Historize).GroupBy(p => p.Equipment).ToList();
            if (eqs.Count == 0) continue;
            var comps = new List<object> { Header($"{project} – {a.Key} trends", $"{eqs.Count} charts · history from Hyper Historian"),
                new { type = "button", x = PageW - 420, y = 18, w = 130, h = 44, label = a.Key.Length > 10 ? "BACK" : a.Key.ToUpperInvariant(), palette = "SLATE", action = new { nav = AreaFile(a.Key) } } };
            int cols = eqs.Count == 1 ? 1 : 2, rows = (eqs.Count + cols - 1) / cols;
            double cw = (PageW - 2 * Left - (cols - 1) * 20) / (double)cols, ch = Math.Max(300, (PageH - Top + 20 - (rows - 1) * 20) / (double)rows);
            int k = 0;
            foreach (var e in eqs)
            {
                int c = k % cols, r = k / cols; k++;
                comps.Add(new { type = "trend", x = Left + c * (cw + 20), y = Top - 40 + r * (ch + 20), w = cw, h = ch, title = e.Key, minutes = 60,
                    pens = e.Take(8).Select(p => (object)new { source = HhPen(p), label = p.Label, unit = p.Unit, min = p.Digital ? "0" : p.Min, max = p.Digital ? "1" : p.Max }).ToList() });
            }
            pages.Add((TrendFile(a.Key), PageW, Math.Max(PageH, (int)(Top - 40 + rows * (ch + 20) + 20)), comps));
        }

        // area pages: masonry of equipment cards (4 columns)
        foreach (var a in areas)
        {
            var comps = new List<object> { Header($"{project} – {a.Key}", null),
                new { type = "button", x = PageW - 420, y = 18, w = 130, h = 44, label = "OVERVIEW", palette = "SLATE", action = new { nav = $"{FileSafe(project)}_Overview.gdfx" } } };
            if (a.Any(p => p.Historize)) comps.Add(new { type = "button", x = PageW - 560, y = 18, w = 130, h = 44, label = "TREND", palette = "BLUE", action = new { nav = TrendFile(a.Key) } });
            if (anyAlarm) comps.Add(new { type = "button", x = PageW - 700, y = 18, w = 130, h = 44, label = "ALARMS", palette = "RED", action = new { nav = AlarmFile() } });
            var colY = new double[4]; for (int c = 0; c < 4; c++) colY[c] = Top;
            foreach (var e in a.GroupBy(p => p.Equipment))
            {
                var shown = e.Take(8).ToList();
                double h = 36 + 12 + shown.Count * RowH + 56;
                int c = Array.IndexOf(colY, colY.Min());
                if (colY[c] + h > PageH - 20) { c = Array.IndexOf(colY, colY.Min()); }
                var kids = new List<object>();
                double y = 48;
                foreach (var p in shown)
                {
                    kids.Add(new { type = "text", x = 16, y = y + 6, text = p.Label, size = 14, color = "#FF404040", w = 190 });
                    kids.Add(p.Digital
                        ? new { type = "lamp", x = 230, y = y + 4, source = AcPath(project, p), size = 22 }
                        : (object)new { type = "value", x = 230, y = y, w = 130, h = 28, size = 15, source = AcPath(project, p), decimals = p.Decimals });
                    if (!p.Digital && p.Unit != "") kids.Add(new { type = "text", x = 368, y = y + 6, text = p.Unit, size = 13, color = "#FF6E6F72" });
                    y += RowH;
                }
                if (e.Count() > shown.Count) kids.Add(new { type = "text", x = 16, y = y + 4, text = $"+{e.Count() - shown.Count} more in detail", size = 12, color = "#FF6E6F72" });
                int popH = 140 + e.Count() * 40;
                kids.Add(new { type = "button", x = CardW - 132, y = h - 52, w = 116, h = 40, label = "DETAIL", palette = "SLATE", size = 13,
                    action = new { popup = PopFile(a.Key, e.Key), w = 760, h = Math.Min(popH, 900), title = $"{a.Key} / {e.Key}" } });
                comps.Add(new { type = "card", x = Left + c * (CardW + ColGap), y = colY[c], w = CardW, h, title = e.Key, children = kids });
                colY[c] += h + 20;
            }
            pages.Add((AreaFile(a.Key), PageW, PageH, comps));
        }

        // popups: all points, AO entry, DO ON/OFF
        foreach (var e in pts.GroupBy(p => (p.Area, p.Equipment)))
        {
            var comps = new List<object>
            {
                new { type = "rect", x = 0, y = 0, w = 760, h = 56, fill = "#FF404040" },
                new { type = "text", x = 20, y = 14, text = $"{e.Key.Equipment}", size = 22, color = "#FFFFFFFF", bold = true },
                new { type = "text", x = 300, y = 20, text = e.Key.Area, size = 14, color = "#FFD0D0D0" },
            };
            double y = 76;
            comps.Add(new { type = "rect", x = 16, y = y, w = 728, h = 32, fill = "#FF6E6F72" });
            foreach (var (t, x) in new[] { ("POINT", 28), ("DESCRIPTION", 160), ("VALUE", 420), ("UNIT", 560), ("ALARM", 640) })
                comps.Add(new { type = "text", x, y = y + 7, text = t, size = 13, color = "#FFFFFFFF", bold = true });
            y += 36;
            int n = 0;
            foreach (var p in e)
            {
                if (n++ % 2 == 1) comps.Add(new { type = "rect", x = 16, y = y - 2, w = 728, h = 38, fill = "#FFF2F2F2" });
                comps.Add(new { type = "text", x = 28, y = y + 8, text = p.Point, size = 13, color = "#FF404040", w = 126 });
                comps.Add(new { type = "text", x = 160, y = y + 8, text = p.Label, size = 13, color = "#FF404040", w = 250 });
                var src = AcPath(project, p);
                if (p.Type == "DO" && p.Writable)
                {
                    comps.Add(new { type = "lamp", x = 420, y = y + 6, source = src, size = 22 });
                    comps.Add(new { type = "button", x = 452, y = y, w = 60, h = 32, label = "ON", palette = "GREEN", size = 12, action = new { write = src, value = "1" }, confirm = $"{e.Key.Equipment} {p.Label}: ON ?" });
                    comps.Add(new { type = "button", x = 518, y = y, w = 60, h = 32, label = "OFF", palette = "RED", size = 12, action = new { write = src, value = "0" }, confirm = $"{e.Key.Equipment} {p.Label}: OFF ?" });
                }
                else if (p.Digital) comps.Add(new { type = "lamp", x = 420, y = y + 6, source = src, size = 22 });
                else comps.Add(new { type = "value", x = 420, y = y, w = 130, h = 32, size = 15, source = src, decimals = p.Decimals, style = p.Writable ? "entry" : "box" });
                if (p.Unit != "") comps.Add(new { type = "text", x = 560, y = y + 8, text = p.Unit, size = 13, color = "#FF6E6F72" });
                var lim = p.Digital ? (p.AlarmOn != null ? $"= {p.AlarmOn}" : "") : string.Join(" ", new[] { ("HH", p.HiHi), ("H", p.Hi), ("L", p.Lo), ("LL", p.LoLo) }.Where(t => t.Item2 != null).Select(t => $"{t.Item1} {t.Item2}"));
                if (lim != "") comps.Add(new { type = "text", x = 640, y = y + 8, text = lim, size = 12, color = "#FFFF0000", w = 100 });
                y += 40;
            }
            pages.Add((PopFile(e.Key.Area, e.Key.Equipment), 760, (int)Math.Min(y + 24, 900), comps));
        }

        if (dryRun) return new { folder, planned = pages.Select(p => new { p.file, size = $"{p.w}x{p.h}", components = p.comps.Count }) };

        Directory.CreateDirectory(folder);
        var made = new List<object>();
        foreach (var (file, w, h, comps) in pages)
        {
            var path = Path.Combine(folder, file);
            if (File.Exists(path) && !overwrite) { made.Add(new { file, skipped = "exists" }); continue; }
            if (File.Exists(path)) GdfxDoc.Backup(path);
            var doc = GdfxDoc.FromText(path, GdfxEditTools.BlankXml(w, h, file.EndsWith("_Popup.gdfx") ? "#FFFFFFFF" : "#FFDBE5F1", fv));
            var lib = new Components(doc);
            var body = doc.Container("Body");
            foreach (var spec in comps)
                foreach (var el in lib.Build(JsonSerializer.SerializeToElement(spec, GdfxTools.Json)))
                {
                    doc.EnsureNamespaces(el);
                    doc.AppendPretty(body, el);
                }
            var res = await GdfxEditTools.Commit(doc, new { generated = file }, true, false, true, ct, lib.Notes);
            var txt = res.OfType<ModelContextProtocol.Protocol.TextContentBlock>().First().Text;
            var node = JsonNode.Parse(txt)!;
            made.Add(new { file, valid = node["valid"]?.GetValue<bool>(), errors = node["errors"], rolledBack = node["rolledBack"] != null });
        }
        return new { folder, fileVersion = fv, pages = made };
    }
}
