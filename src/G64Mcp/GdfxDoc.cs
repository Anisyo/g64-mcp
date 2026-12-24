using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace G64Mcp;

/// <summary>Load / edit / save a .gdfx with minimal churn (UTF-8 BOM, CRLF, whitespace kept, newlines in attributes entitized).</summary>
public sealed class GdfxDoc
{
    public static readonly XNamespace Wpf = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    public static readonly XNamespace X = "http://schemas.microsoft.com/winfx/2006/xaml";
    public static readonly XNamespace Gwx = "clr-namespace:Ico.Gwx;assembly=GwxRuntimeCore";
    public static readonly XNamespace GwxCmd = "clr-namespace:Ico.Gwx;assembly=GwxRuntimeCoreCommands";
    public static readonly XNamespace Icc = "clr-namespace:Ico.Commanding.Commands;assembly=IcoCommands";
    public static readonly XNamespace Sys = "clr-namespace:System;assembly=mscorlib";
    public static readonly XNamespace Iwm = "clr-namespace:Ico.Windows.Media;assembly=IcoWPF";

    /// <summary>Standard prefixes GraphWorX uses; added to the root when a generated element needs them.</summary>
    public static readonly Dictionary<string, XNamespace> KnownPrefixes = new()
    {
        ["x"] = X, ["gwx"] = Gwx, ["gwxcmd"] = GwxCmd, ["icc"] = Icc, ["s"] = Sys, ["iwm"] = Iwm,
        ["iccm"] = "clr-namespace:Ico.Common.Commanding.Models;assembly=IcoCommon",
        ["script"] = "clr-namespace:Ico.Script;assembly=IcoScriptEngine",
        ["ic"] = "clr-namespace:Ico.Collections;assembly=IcoCollections",
        ["gwxctl"] = "clr-namespace:Ico.Gwx;assembly=GwxControls",
        ["iwc"] = "clr-namespace:Ico.Windows.Controls;assembly=IcoWPF",
        ["it"] = "clr-namespace:Ico.Twx;assembly=TwxViewControl",
        ["ia"] = "clr-namespace:Ico.Awx;assembly=AwxViewControl",
        ["iad"] = "clr-namespace:Ico.Awx.DataGrid;assembly=AwxViewControl",
        ["iac"] = "clr-namespace:Ico.Awx.Common;assembly=AwxClientCommon",
        ["ig"] = "clr-namespace:Ico.Gdx;assembly=GdxViewControl",
        ["igd"] = "clr-namespace:Ico.Gdx.Data;assembly=GdxClientCommon",
        ["icm"] = "clr-namespace:Ico.Common.Models;assembly=IcoCommon",
    };

    public string Path { get; }
    public XDocument Doc { get; }
    public XElement Root => Doc.Root!;
    public string OriginalHash { get; }

    GdfxDoc(string path, XDocument doc, string hash) { Path = path; Doc = doc; OriginalHash = hash; }

    public static GdfxDoc Open(string path)
    {
        path = System.IO.Path.GetFullPath(path);
        var bytes = File.ReadAllBytes(path);
        using var ms = new MemoryStream(bytes);
        using var r = XmlReader.Create(ms, new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore });
        var doc = XDocument.Load(r, LoadOptions.PreserveWhitespace | LoadOptions.SetLineInfo);
        return new GdfxDoc(path, doc, Hash(bytes));
    }

    public static GdfxDoc FromText(string path, string xml)
    {
        var doc = XDocument.Parse(xml, LoadOptions.PreserveWhitespace);
        return new GdfxDoc(System.IO.Path.GetFullPath(path), doc, "");
    }

    public static string Hash(byte[] b) => Convert.ToHexString(SHA256.HashData(b))[..16];

    public byte[] Serialize()
    {
        var settings = new XmlWriterSettings
        {
            Encoding = new UTF8Encoding(true), Indent = false, NewLineChars = "\r\n",
            NewLineHandling = NewLineHandling.Replace, OmitXmlDeclaration = false,
        };
        using var ms = new MemoryStream();
        using (var w = XmlWriter.Create(ms, settings)) Doc.Save(w);
        return ms.ToArray();
    }

    /// <summary>Back up the file on disk (if any) then write. Refuses if the file changed since it was opened.</summary>
    public (string? backup, string hash) Save(bool force = false)
    {
        string? backup = null;
        if (File.Exists(Path))
        {
            var cur = File.ReadAllBytes(Path);
            if (OriginalHash != "" && Hash(cur) != OriginalHash && !force)
                throw new InvalidOperationException("The file changed on disk since it was read (someone saved it in GraphWorX?). Re-run the edit.");
            backup = Backup(Path, cur);
        }
        var bytes = Serialize();
        File.WriteAllBytes(Path, bytes);
        return (backup, Hash(bytes));
    }

    public static string Backup(string path, byte[]? content = null)
    {
        var dir = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(path)!, "_g64bak");
        Directory.CreateDirectory(dir);
        var b = System.IO.Path.Combine(dir, System.IO.Path.GetFileNameWithoutExtension(path) + "." + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff") + ".gdfx");
        File.WriteAllBytes(b, content ?? File.ReadAllBytes(path));
        return b;
    }

    public static IEnumerable<string> EditorProcesses() =>
        Process.GetProcesses().Where(p => p.ProcessName is "GwxConfigApp" or "GraphWorX64" or "GwxConfig" or "WB")
               .Select(p => p.ProcessName).Distinct().ToList();

    // ---------- names ----------
    public HashSet<string> Names() => Root.DescendantsAndSelf()
        .SelectMany(e => e.Attributes().Where(a => a.Name.LocalName is "Name" || a.Name.LocalName == "GwxProperties.Name"))
        .Select(a => a.Value).ToHashSet(StringComparer.OrdinalIgnoreCase);

    public string UniqueName(string wanted, HashSet<string> taken)
    {
        var b = SafeName(wanted);
        var n = b; int i = 2;
        while (taken.Contains(n)) n = b + "_" + i++;
        taken.Add(n);
        return n;
    }

    public static string SafeName(string s)
    {
        var sb = new StringBuilder();
        foreach (var c in s) sb.Append(char.IsLetterOrDigit(c) || c == '_' ? c : '_');
        var r = sb.ToString().Trim('_');
        if (r.Length == 0 || char.IsDigit(r[0])) r = "N_" + r;
        return r;
    }

    public XElement? FindByName(string name) => Root.DescendantsAndSelf().FirstOrDefault(e =>
        e.Attributes().Any(a => (a.Name.LocalName == "Name" || a.Name.LocalName == "GwxProperties.Name") && string.Equals(a.Value, name, StringComparison.OrdinalIgnoreCase)));

    /// <summary>Container for new content: named Canvas/Layer, else 'Body', else last Layer, else root.</summary>
    public XElement Container(string? name)
    {
        if (!string.IsNullOrEmpty(name))
            return FindByName(name) ?? throw new ArgumentException($"No element named '{name}' in {System.IO.Path.GetFileName(Path)}");
        return FindByName("Body") is { } b && b.Name.LocalName is "Canvas" or "Layer" ? b
            : Root.Elements().LastOrDefault(e => e.Name.LocalName == "Layer") ?? Root;
    }

    /// <summary>Append a generated element with indentation (so load-error line numbers point somewhere readable).</summary>
    public XElement AppendPretty(XElement container, XElement el)
    {
        int depth = container.AncestorsAndSelf().Count();
        var indent = new string(' ', depth * 2);
        var text = el.ToString(SaveOptions.None).Replace("\r\n", "\n").Replace("\n", "\r\n" + indent);
        var pretty = XElement.Parse(text, LoadOptions.PreserveWhitespace);
        foreach (var e in pretty.DescendantsAndSelf()) e.Attributes().Where(a => a.IsNamespaceDeclaration).Remove();
        container.Add(new XText("\r\n" + indent), pretty);
        return pretty;
    }

    public void EnsureNamespaces(XElement fragment)
    {
        var used = fragment.DescendantsAndSelf().SelectMany(e => e.Attributes().Select(a => a.Name.Namespace).Append(e.Name.Namespace)).Distinct();
        foreach (var ns in used)
        {
            if (ns == XNamespace.None || ns == Wpf || ns == XNamespace.Xmlns) continue;
            if (Root.GetPrefixOfNamespace(ns) != null) continue;
            var prefix = KnownPrefixes.FirstOrDefault(k => k.Value == ns).Key ?? "ns" + Root.Attributes().Count();
            Root.SetAttributeValue(XNamespace.Xmlns + prefix, ns.NamespaceName);
        }
    }

    public string FileVersion() => Root.DescendantsAndSelf().Select(e => e.Attribute("FileVersion")?.Value).FirstOrDefault(v => v != null) ?? "";

    /// <summary>FileVersion for a new display: sibling .gdfx in the folder, else the installed GENESIS64.</summary>
    public static string PickFileVersion(string folder)
    {
        if (Directory.Exists(folder))
            foreach (var f in Directory.EnumerateFiles(folder, "*.gdfx").OrderByDescending(File.GetLastWriteTime).Take(10))
            {
                try
                {
                    using var r = XmlReader.Create(f, new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore });
                    while (r.Read())
                        if (r.NodeType == XmlNodeType.Element && r.GetAttribute("FileVersion") is { } v) return v;
                }
                catch { }
            }
        var inst = Ico.Detect().FirstOrDefault(i => i.UsableHere) ?? Ico.Detect().FirstOrDefault();
        if (inst == null) return "11.5.209";
        var parts = inst.Version.Split('+')[0].Split('-')[0].Split('.');
        return string.Join(".", parts.Take(3));
    }
}
