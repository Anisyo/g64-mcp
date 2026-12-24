using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace G64Mcp;

/// <summary>Fast XML-level analysis of a .gdfx (no ICONICS assemblies needed).</summary>
public static class GdfxInspector
{
    static readonly Regex Brace = new(@"\{\{(.*?)\}\}", RegexOptions.Singleline | RegexOptions.Compiled);
    static readonly Regex Alias = new(@"<#([^#<>]+)#>", RegexOptions.Compiled);
    static readonly Regex Local = new(@"<<([^<>]+)>>", RegexOptions.Compiled);

    // attributes that carry a point / tag (or an expression of points)
    static readonly HashSet<string> SourceAttrs = new(StringComparer.OrdinalIgnoreCase)
    {
        "DataSource", "PointName", "Tag", "Tags", "NumberOfInstances", "LowLimitSource", "HighLimitSource",
        "ManualRangeMaximumTag", "ManualRangeMinimumTag", "SourceName", "Source", "DataSourceName",
    };
    static readonly HashSet<string> SkipAttrs = new(StringComparer.OrdinalIgnoreCase) { "Thumbnail", "CloneData" };

    public static XDocument Load(string path)
    {
        using var r = XmlReader.Create(path, new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, IgnoreWhitespace = false });
        return XDocument.Load(r, LoadOptions.SetLineInfo);
    }

    public static object Inspect(string path, bool details)
    {
        var fi = new FileInfo(path);
        var doc = Load(path);
        var root = doc.Root!;
        var all = root.DescendantsAndSelf().ToList();

        string? fileVersion = all.Select(e => e.Attributes().FirstOrDefault(a => a.Name.LocalName == "FileVersion")?.Value).FirstOrDefault(v => v != null);
        var layers = all.Where(e => e.Name.LocalName == "Layer").Select(e => new
        {
            name = Attr(e, "Name"), visibility = Attr(e, "Visibility"),
            locked = e.Attributes().FirstOrDefault(a => a.Name.LocalName.EndsWith("Locked"))?.Value,
            children = e.Elements().Count(),
        }).ToList();

        var types = all.Where(e => !e.Name.LocalName.Contains('.')).GroupBy(e => e.Name.LocalName).Select(g => new { type = g.Key, n = g.Count() })
            .OrderByDescending(x => x.n).ToList();

        var points = new Dictionary<string, int>(StringComparer.Ordinal);
        var aliases = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        var locals = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        var displays = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        int expressions = 0;

        foreach (var e in all)
        {
            foreach (var a in e.Attributes())
            {
                if (a.IsNamespaceDeclaration || SkipAttrs.Contains(a.Name.LocalName)) continue;
                var v = a.Value;
                if (v.Length > 20000) continue;
                foreach (Match m in Alias.Matches(v)) aliases.Add(m.Groups[1].Value);
                foreach (Match m in Local.Matches(v)) locals.Add(m.Groups[1].Value);
                if (a.Name.LocalName == "FileName" && e.Name.LocalName.Contains("Display")) displays.Add(v);
                else if (a.Name.LocalName == "OriginalSource") displays.Add(v);

                bool isSrc = SourceAttrs.Contains(a.Name.LocalName);
                if (v.Contains("{{"))
                {
                    expressions++;
                    foreach (Match m in Brace.Matches(v))
                    {
                        var inner = m.Groups[1].Value.Trim();
                        if (inner.Length > 0 && !inner.StartsWith("\"")) Add(points, inner);
                    }
                }
                else if (isSrc && v.Length > 0 && !v.StartsWith("x=", StringComparison.OrdinalIgnoreCase) && !double.TryParse(v, out _))
                    Add(points, v);
            }
        }

        var named = all.Select(e => e.Attributes().FirstOrDefault(a => a.Name.LocalName is "Name" && e.Name.LocalName != "Layer")?.Value
                                ?? e.Attributes().FirstOrDefault(a => a.Name.LocalName == "GwxProperties.Name")?.Value)
                       .Where(n => !string.IsNullOrEmpty(n)).Distinct().ToList();
        var docEl = all.FirstOrDefault(e => e.Name.LocalName == "GwxDocument");

        return new
        {
            file = fi.FullName,
            sizeKB = fi.Length / 1024,
            modified = fi.LastWriteTime.ToString("yyyy-MM-dd HH:mm:ss"),
            fileVersion,
            rootType = root.Name.LocalName,
            width = Attr(root, "Width"),
            height = Attr(root, "Height"),
            background = Attr(root, "Background"),
            hasScript = all.Any(e => e.Name.LocalName.Contains("ScriptCodeManager")),
            documentAliasTable = docEl == null ? null : Attr(docEl, "AliasTableString"),
            elementCount = all.Count,
            layers,
            topTypes = details ? types.Cast<object>().ToList() : types.Take(15).Cast<object>().ToList(),
            pointCount = points.Count,
            points = (details ? points.OrderBy(k => k.Key) : points.OrderByDescending(k => k.Value).Take(40))
                     .Select(k => new { point = k.Key, uses = k.Value }).ToList(),
            expressionAttributes = expressions,
            globalAliases = aliases.ToList(),
            localAliases = locals.ToList(),
            linkedDisplays = displays.ToList(),
            namedObjects = details ? named : named.Take(40).ToList(),
            namedObjectCount = named.Count,
        };
    }

    public static IEnumerable<object> Find(string file, Regex rx, int max)
    {
        XDocument doc;
        try { doc = Load(file); } catch (Exception ex) { return new[] { new { file, error = ex.Message } }; }
        var hits = new List<object>();
        foreach (var e in doc.Root!.DescendantsAndSelf())
        {
            if (rx.IsMatch(e.Name.LocalName))
            {
                var li0 = (IXmlLineInfo)e;
                hits.Add(new { file, line = li0.HasLineInfo() ? li0.LineNumber : 0, element = e.Name.LocalName, owner = OwnerName(e), attribute = "(element)",
                    value = string.Join(" ", e.Attributes().Where(a => !a.IsNamespaceDeclaration && a.Value.Length < 300).Select(a => $"{a.Name.LocalName}=\"{a.Value}\"")) });
                if (hits.Count >= max) return hits;
            }
            foreach (var a in e.Attributes())
            {
                if (a.IsNamespaceDeclaration || SkipAttrs.Contains(a.Name.LocalName) || a.Value.Length > 20000) continue;
                if (!rx.IsMatch(a.Value)) continue;
                var li = (IXmlLineInfo)e;
                hits.Add(new
                {
                    file, line = li.HasLineInfo() ? li.LineNumber : 0,
                    element = e.Name.LocalName, owner = OwnerName(e), attribute = a.Name.LocalName,
                    value = a.Value.Length > 300 ? a.Value[..300] + "…" : a.Value,
                });
                if (hits.Count >= max) return hits;
            }
        }
        return hits;
    }

    static string? OwnerName(XElement e)
    {
        for (var x = e; x != null; x = x.Parent)
        {
            var n = x.Attributes().FirstOrDefault(a => a.Name.LocalName is "Name" or "GwxProperties.Name")?.Value;
            if (!string.IsNullOrEmpty(n)) return x.Name.LocalName + ":" + n;
        }
        return null;
    }

    static void Add(Dictionary<string, int> d, string k) => d[k] = d.TryGetValue(k, out var n) ? n + 1 : 1;
    static string? Attr(XElement e, string local) => e.Attributes().FirstOrDefault(a => a.Name.LocalName == local)?.Value;
}
