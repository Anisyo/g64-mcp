using System.Text;

namespace G64Mcp;

/// <summary>ICONICS Workbench import/export CSV: UTF-16 LE BOM, sections "#Type,,," + header + rows + blank line, ends with #VersionTable.</summary>
public sealed class IcoCsv
{
    public sealed class Section
    {
        public string Type = "";
        public List<string> Header = new();
        public List<List<string>> Rows = new();
        public int Col(string name) => Header.FindIndex(h => h.Equals(name, StringComparison.OrdinalIgnoreCase));
        public string Key(List<string> r)
        {
            int lp = Col("{LocationPath}"), nm = Col("Name");
            string Get(int i) => i >= 0 && i < r.Count ? r[i] : "";
            // root-less exports write "\\[PLC1]" where Workbench/patches write "[PLC1]": compare without the leading backslash
            return nm >= 0 ? Get(lp).TrimStart('\\') + "|" + Get(nm) : string.Join("|", r.Take(2));
        }
    }

    public List<Section> Sections { get; } = new();

    public static IcoCsv Parse(string text)
    {
        var csv = new IcoCsv();
        Section? cur = null; bool needHeader = false;
        foreach (var rec in Records(text))
        {
            bool empty = rec.All(string.IsNullOrEmpty);
            if (rec.Count > 0 && rec[0].StartsWith("#") && !needHeader)
            {
                cur = new Section { Type = rec[0][1..] };
                csv.Sections.Add(cur); needHeader = true; continue;
            }
            if (cur == null || empty) { if (empty) cur = cur != null && !needHeader ? null : cur; continue; }
            if (needHeader) { cur.Header = rec; needHeader = false; continue; }
            while (rec.Count < cur.Header.Count) rec.Add("");
            cur.Rows.Add(rec);
        }
        return csv;
    }

    public static IcoCsv Load(string path) => Parse(File.ReadAllText(path, Encoding.Unicode));

    public void Save(string path) => File.WriteAllText(path, ToString(), new UnicodeEncoding(false, true));

    public override string ToString()
    {
        var sb = new StringBuilder();
        foreach (var s in Sections)
        {
            sb.Append('#').Append(s.Type).Append(new string(',', Math.Max(0, s.Header.Count - 1))).Append("\r\n");
            sb.Append(string.Join(",", s.Header.Select(Q))).Append("\r\n");
            foreach (var r in s.Rows) sb.Append(string.Join(",", r.Select(Q))).Append("\r\n");
            sb.Append("\r\n");
        }
        return sb.ToString();
    }

    public Section? Find(string type) => Sections.FirstOrDefault(s => s.Type.Equals(type, StringComparison.OrdinalIgnoreCase));
    public Section? VersionTable => Find("VersionTable");

    static string Q(string f) =>
        f.IndexOfAny(new[] { ',', '"', '\'', '\r', '\n' }) >= 0 ? "\"" + f.Replace("\"", "\"\"") + "\"" : f;

    static IEnumerable<List<string>> Records(string t)
    {
        var rec = new List<string>(); var f = new StringBuilder(); bool q = false;
        for (int i = 0; i < t.Length; i++)
        {
            char c = t[i];
            if (q)
            {
                if (c == '"') { if (i + 1 < t.Length && t[i + 1] == '"') { f.Append('"'); i++; } else q = false; }
                else f.Append(c);
                continue;
            }
            switch (c)
            {
                case '"': q = true; break;
                case ',': rec.Add(f.ToString()); f.Clear(); break;
                case '\r': break;
                case '\n': rec.Add(f.ToString()); f.Clear(); yield return rec; rec = new List<string>(); break;
                case '\uFEFF': break;
                default: f.Append(c); break;
            }
        }
        if (f.Length > 0 || rec.Count > 0) { rec.Add(f.ToString()); yield return rec; }
    }

    // ---------------- merge / diff ----------------
    public sealed record Change(string Type, string Key, string Kind, Dictionary<string, string[]>? Columns);

    /// <summary>Upsert the patch's rows into this file (columns mapped by header name; a patch may give a subset of columns).</summary>
    public List<Change> Merge(Section patch, Section? template = null)
    {
        var changes = new List<Change>();
        var target = Find(patch.Type);
        if (target == null)
        {
            target = new Section { Type = patch.Type, Header = new List<string>((template ?? patch).Header) };
            var vt = Sections.FindIndex(s => s.Type == "VersionTable");
            if (vt >= 0) Sections.Insert(vt, target); else Sections.Add(target);
        }
        var map = patch.Header.Select(h => target.Col(h)).ToArray();
        var missing = patch.Header.Where((h, i) => map[i] < 0).ToList();
        if (missing.Count > 0) throw new ArgumentException($"#{patch.Type}: unknown column(s) {string.Join(", ", missing)}. Valid: {string.Join(", ", target.Header)}");
        var index = new Dictionary<string, List<string>>();
        foreach (var r in target.Rows) index[target.Key(r)] = r;
        foreach (var pr in patch.Rows)
        {
            var full = new List<string>(Enumerable.Repeat("", target.Header.Count));
            for (int i = 0; i < pr.Count && i < map.Length; i++) full[map[i]] = pr[i];
            var key = target.Key(full);
            if (index.TryGetValue(key, out var existing))
            {
                var diff = new Dictionary<string, string[]>();
                for (int i = 0; i < pr.Count && i < map.Length; i++)
                    if (existing[map[i]] != pr[i] && !(target.Header[map[i]] == "{LocationPath}" && existing[map[i]].TrimStart('\\') == pr[i].TrimStart('\\'))) { diff[target.Header[map[i]]] = new[] { existing[map[i]], pr[i] }; existing[map[i]] = pr[i]; }
                changes.Add(new Change(patch.Type, key, diff.Count == 0 ? "unchanged" : "update", diff.Count == 0 ? null : diff));
            }
            else
            {
                // columns not given: most common existing value (typed columns like SortOrder can't be blank); fresh Guid
                var given = new HashSet<int>(map);
                for (int c = 0; c < target.Header.Count; c++)
                {
                    if (given.Contains(c)) continue;
                    var h = target.Header[c];
                    if (h.Equals("Guid", StringComparison.OrdinalIgnoreCase)) { full[c] = Guid.NewGuid().ToString(); continue; }
                    if (h is "Created" or "Updated") { full[c] = DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm:ss") + "Z"; continue; }
                    if (h.StartsWith("{") || h is "Name" or "DisplayName" or "Description") continue;
                    var mode = target.Rows.Where(r => r.Count > c).GroupBy(r => r[c]).OrderByDescending(g => g.Count()).FirstOrDefault()?.Key;
                    if (mode != null && (!LooksSpecific(h) || mode is "" or "True" or "False" || double.TryParse(mode, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out _))) full[c] = mode;
                }
                target.Rows.Add(full); index[key] = full;
                changes.Add(new Change(patch.Type, key, "add", null));
            }
        }
        return changes;
    }

    // columns that name a specific point/link/expression must never be copied from another row
    static bool LooksSpecific(string h) =>
        new[] { "PointName", "Expression", "Link", "CommandText", "Serialized", "Blob", "Value", "Path", "Address", "Tag" }.Any(x => h.Contains(x, StringComparison.OrdinalIgnoreCase));

    public static string FullPath(Section s, List<string> r)
    {
        int lp = s.Col("{LocationPath}"), nm = s.Col("Name");
        return lp >= 0 && nm >= 0 ? r[lp].TrimEnd('\\') + "\\" + r[nm] : s.Key(r);
    }

    /// <summary>Remove an item (key '\\Loc\\Name' or 'Loc|Name') and everything under it from this file.
    /// The item rows themselves (not descendants) are copied into <paramref name="deletes"/> for an ImportModes=Delete import.</summary>
    public List<Change> Remove(string key, IcoCsv deletes)
    {
        var res = new List<Change>();
        var full = key.Contains('|') ? key.Replace('|', '\\') : key;
        foreach (var s in Sections.Where(x => x.Type != "VersionTable"))
        {
            int lp = s.Col("{LocationPath}");
            foreach (var r in s.Rows.ToList())
            {
                var fp = FullPath(s, r);
                bool self = fp.Equals(full, StringComparison.OrdinalIgnoreCase) || s.Key(r).Equals(key, StringComparison.OrdinalIgnoreCase);
                bool under = lp >= 0 && (r[lp] + "\\").StartsWith(full + "\\", StringComparison.OrdinalIgnoreCase);
                if (!self && !under) continue;
                s.Rows.Remove(r);
                if (self)
                {
                    var ds = deletes.Find(s.Type) ?? AddSection(deletes, s);
                    ds.Rows.Add(r);
                    res.Add(new Change(s.Type, s.Key(r), "remove", null));
                }
            }
        }
        return res;
    }

    public static Section AddSection(IcoCsv f, Section like)
    {
        var n = new Section { Type = like.Type, Header = new List<string>(like.Header) };
        var vt = f.Sections.FindIndex(x => x.Type == "VersionTable");
        if (vt >= 0) f.Sections.Insert(vt, n); else f.Sections.Add(n);
        return n;
    }

    /// <summary>Rows in <paramref name="current"/> missing from <paramref name="snapshot"/> (only the topmost of each new subtree).</summary>
    public static IcoCsv NewSince(IcoCsv current, IcoCsv snapshot)
    {
        var del = new IcoCsv();
        if (current.VersionTable != null) del.Sections.Add(current.VersionTable);
        var newPaths = new List<string>();
        foreach (var s in current.Sections.Where(x => x.Type != "VersionTable"))
        {
            var old = snapshot.Find(s.Type);
            var keys = new HashSet<string>(old?.Rows.Select(r => old.Key(r)) ?? Enumerable.Empty<string>(), StringComparer.OrdinalIgnoreCase);
            foreach (var r in s.Rows.Where(r => !keys.Contains(s.Key(r))))
            {
                var fp = FullPath(s, r);
                if (newPaths.Any(p => fp.StartsWith(p + "\\", StringComparison.OrdinalIgnoreCase))) continue;
                newPaths.Add(fp);
                (del.Find(s.Type) ?? AddSection(del, s)).Rows.Add(r);
            }
        }
        return del;
    }
}
