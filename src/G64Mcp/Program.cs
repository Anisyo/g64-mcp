using G64Mcp;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

// Worker mode: one display per process (ICONICS controls can deadlock or crash the process).
if (args.Length > 1 && args[0] == "--csvtest")
{
    var orig = File.ReadAllText(args[1], System.Text.Encoding.Unicode);
    var back = IcoCsv.Parse(orig).ToString();
    Console.WriteLine(orig == back ? "ROUNDTRIP OK" : $"DIFF at {Enumerable.Range(0, Math.Min(orig.Length, back.Length)).FirstOrDefault(i => orig[i] != back[i])} lens {orig.Length}/{back.Length}");
    return 0;
}
if (args.Length > 0 && args[0] == "--wb")
    return WbWorker.Entry(args.Skip(1).ToArray());
if (args.Length > 0 && args[0] == "--worker")
    return Worker.Entry(args.Skip(1).ToArray());

var builder = Host.CreateApplicationBuilder(args);
builder.Logging.ClearProviders();
builder.Logging.AddConsole(o => o.LogToStandardErrorThreshold = LogLevel.Trace);
builder.Services
    .AddMcpServer(o => o.ServerInfo = new() { Name = "g64", Version = "0.1.0" })
    .WithStdioServerTransport()
    .WithToolsFromAssembly()
    .WithRequestFilters(f => f.AddCallToolFilter(next => async (ctx, ct) =>
    {
        // surface the real reason to the model instead of the SDK's generic "An error occurred"
        try { return await next(ctx, ct); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            var b = ex is System.Reflection.TargetInvocationException t && t.InnerException != null ? t.InnerException : ex;
            return new ModelContextProtocol.Protocol.CallToolResult
            {
                IsError = true,
                Content = [new ModelContextProtocol.Protocol.TextContentBlock { Text = $"{b.GetType().Name}: {b.Message}" }],
            };
        }
    }));
await builder.Build().RunAsync();
return 0;
