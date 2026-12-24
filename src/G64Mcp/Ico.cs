using System.Diagnostics;
using System.Reflection;

namespace G64Mcp;

public sealed record IcoInstall(string Version, string Runtime, string GraphWorXDir, string? WorkbenchServerDir, bool UsableHere);

/// <summary>Finds GENESIS64 installs and resolves ICONICS assemblies from the install folder.</summary>
public static class Ico
{
    const string Root = @"C:\Program Files\ICONICS\GENESIS64";

    public static List<IcoInstall> Detect()
    {
        var list = new List<IcoInstall>();
        // v11.x: per-client folders, .NET 10
        var gwx11 = Path.Combine(Root, "Clients", "GraphWorX");
        if (File.Exists(Path.Combine(gwx11, "GwxRuntimeCore.dll")))
        {
            var wbs = Path.Combine(Root, "Services", "Workbench_Server");
            list.Add(new IcoInstall(FileVer(Path.Combine(gwx11, "GwxRuntimeCore.dll")), ".NET 10",
                gwx11, Directory.Exists(wbs) ? wbs : null, true));
        }
        // v10.9x: shared Components folder, .NET Framework 4.x
        var comp10 = Path.Combine(Root, "Components");
        if (File.Exists(Path.Combine(comp10, "GwxRuntimeCore.dll")))
            list.Add(new IcoInstall(FileVer(Path.Combine(comp10, "GwxRuntimeCore.dll")), ".NET Framework 4.x",
                comp10, comp10, false));
        return list;
    }

    /// <summary>GraphWorX assembly folder usable by this process (override with G64_GWX_DIR).</summary>
    public static string GraphWorXDir()
    {
        var env = Environment.GetEnvironmentVariable("G64_GWX_DIR");
        if (!string.IsNullOrEmpty(env)) return env;
        var i = Detect().FirstOrDefault(x => x.UsableHere)
            ?? throw new InvalidOperationException("No GENESIS64 v11 install found on this PC (needed to load GraphWorX).");
        return i.GraphWorXDir;
    }

    static string FileVer(string p)
    {
        var v = FileVersionInfo.GetVersionInfo(p);
        return v.ProductVersion ?? v.FileVersion ?? "?";
    }

    static bool _hooked;
    public static void HookResolve(params string[] dirs)
    {
        if (_hooked) return;
        _hooked = true;
        AppDomain.CurrentDomain.AssemblyResolve += (_, e) =>
        {
            var name = new AssemblyName(e.Name).Name;
            foreach (var d in dirs)
            {
                var p = Path.Combine(d, name + ".dll");
                if (File.Exists(p)) return Assembly.LoadFrom(p);
            }
            return null;
        };
    }
}
