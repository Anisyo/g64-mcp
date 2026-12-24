using System.Collections;
using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace G64Mcp;

/// <summary>
/// Child-process worker: loads ONE .gdfx with GraphWorX's own reader (Ico.Windows.Markup.XamlReaderEx),
/// reports the load errors, and optionally renders a PNG.
/// Args: mode(validate|preview) file sync(1|0) [png] [maxWidth]
/// Output lines: "@@VALIDATE {json}" then (preview) "@@PREVIEW {json}".
/// </summary>
public static class Worker
{
    public static int Entry(string[] a)
    {
        int rc = 0;
        var t = new Thread(() => rc = Run(a));
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        t.Join();
        Console.Out.Flush();
        return rc;
    }

    static void Emit(string tag, object o)
    {
        Console.Out.WriteLine("@@" + tag + " " + JsonSerializer.Serialize(o));
        Console.Out.Flush();
    }

    static int Run(string[] a)
    {
        var mode = a[0]; var file = Path.GetFullPath(a[1]); var sync = a.Length > 2 && a[2] == "1";
        var png = a.Length > 3 ? a[3] : null; var maxWidth = a.Length > 4 ? int.Parse(a[4]) : 1600;
        var sw = Stopwatch.StartNew();
        try
        {
            var dir = Ico.GraphWorXDir();
            Ico.HookResolve(dir);
            foreach (var n in new[] { "IcoWPF", "GwxRuntimeCore", "GwxControls" })
                Assembly.LoadFrom(Path.Combine(dir, n + ".dll"));

            var disp = Dispatcher.CurrentDispatcher;
            disp.UnhandledException += (_, e) => e.Handled = true;
            if (sync) SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(disp));

            var readerType = Type.GetType("Ico.Windows.Markup.XamlReaderEx, IcoWPF", true)!;
            var reader = Activator.CreateInstance(readerType)!;
            var load = readerType.GetMethods().First(m => m.Name == "Load" && !m.IsStatic
                && m.GetParameters().Length == 4 && m.GetParameters()[0].ParameterType == typeof(Stream));

            object? root;
            var errors = new List<string>();
            using (var fs = File.OpenRead(file))
            {
                var args = new object?[] { fs, new ParserContext { BaseUri = new Uri(file) }, false, null };
                Trace("load start");
                root = load.Invoke(reader, args);
                Trace("load done");
                if (args[3] is Exception agg)
                {
                    var list = agg.GetType().GetProperty("Errors")?.GetValue(agg) as IEnumerable;
                    if (list != null) foreach (var e in list) errors.Add(Describe(e));
                    if (errors.Count == 0) errors.Add(Describe(agg));
                }
            }
            Emit("VALIDATE", new { ok = errors.Count == 0 && root != null, root = root?.GetType().Name, errors, ms = sw.ElapsedMilliseconds, sync });

            if (mode == "preview" && root is FrameworkElement el && png != null)
            {
                double w = double.IsNaN(el.Width) || el.Width <= 0 ? 1920 : el.Width;
                double h = double.IsNaN(el.Height) || el.Height <= 0 ? 1080 : el.Height;
                Trace("measure"); el.Measure(new Size(w, h)); Trace("arrange"); el.Arrange(new Rect(0, 0, w, h)); Trace("updatelayout"); el.UpdateLayout(); Trace("layout done");
                // no dispatcher pump: some ICONICS controls block the UI thread forever once messages are processed
                double s = Math.Min(1.0, maxWidth / w);
                var bmp = new RenderTargetBitmap((int)Math.Ceiling(w * s), (int)Math.Ceiling(h * s), 96 * s, 96 * s, PixelFormats.Pbgra32);
                Trace("render"); bmp.Render(el); Trace("rendered");
                var enc = new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(bmp));
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(png))!);
                using (var ps = File.Create(png)) enc.Save(ps);
                Emit("PREVIEW", new { png, width = w, height = h, scale = s });
            }
            return 0;
        }
        catch (Exception ex)
        {
            var b = ex is TargetInvocationException tie && tie.InnerException != null ? tie.InnerException : ex;
            Emit("VALIDATE", new { ok = false, root = (string?)null, errors = new[] { "EXCEPTION: " + b.GetBaseException().Message }, ms = sw.ElapsedMilliseconds, sync });
            return 2;
        }
    }

    static string Describe(object e)
    {
        if (e is not Exception ex) return e.ToString() ?? "";
        var msg = ex.Message.Replace("One or more errors occurred while parsing the XAML.", "");
        msg = System.Text.RegularExpressions.Regex.Replace(msg, @"XAML parse error at Line=\d+, Column=\d+\.", "");
        if (ex.InnerException != null && !msg.Contains(ex.InnerException.Message)) msg += " | " + ex.InnerException.Message;
        msg = System.Text.RegularExpressions.Regex.Replace(msg, @"\s+", " ").Trim();
        if (ex is XamlParseException xp && xp.LineNumber > 0) msg = $"Line {xp.LineNumber}, Col {xp.LinePosition}: {msg}";
        return msg;
    }

    static void Trace(string m) { if (Environment.GetEnvironmentVariable("G64_TRACE") == "1") { Console.Error.WriteLine(DateTime.Now.ToString("HH:mm:ss.fff ") + m); Console.Error.Flush(); } }

    static void Pump(Dispatcher d, int ms)
    {
        // Process queued work for at most `ms`; a DispatcherTimer forces the frame to end even if the page never idles.
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer(TimeSpan.FromMilliseconds(ms), DispatcherPriority.Send, (_, _) => frame.Continue = false, d);
        timer.Start();
        d.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() => frame.Continue = false));
        try { Dispatcher.PushFrame(frame); } catch { }
        timer.Stop();
        Trace("pump done");
    }
}
