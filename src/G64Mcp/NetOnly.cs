using System.ComponentModel;
using System.Runtime.InteropServices;

namespace G64Mcp;

/// <summary>Start a process like "runas /netonly": local identity unchanged, the given account used for network logons (SQL Windows auth to a workgroup PC).</summary>
static class NetOnly
{
    const int LOGON_NETCREDENTIALS_ONLY = 2, CREATE_NO_WINDOW = 0x08000000, CREATE_UNICODE_ENVIRONMENT = 0x400;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct STARTUPINFO
    {
        public int cb; public string? lpReserved, lpDesktop, lpTitle;
        public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags;
        public short wShowWindow, cbReserved2; public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError;
    }
    [StructLayout(LayoutKind.Sequential)] struct PROCESS_INFORMATION { public IntPtr hProcess, hThread; public int dwProcessId, dwThreadId; }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool CreateProcessWithLogonW(string user, string domain, string password, int logonFlags, string? app, System.Text.StringBuilder cmd,
        int creationFlags, IntPtr env, string? cwd, ref STARTUPINFO si, out PROCESS_INFORMATION pi);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);

    public static async Task<int> Run(string exe, string args, string domain, string user, string password, string cwd, int timeoutSec, CancellationToken ct)
    {
        var si = new STARTUPINFO { cb = Marshal.SizeOf<STARTUPINFO>() };
        var cmd = new System.Text.StringBuilder($"\"{exe}\" {args}");
        if (!CreateProcessWithLogonW(user, domain, password, LOGON_NETCREDENTIALS_ONLY, null, cmd, CREATE_NO_WINDOW, IntPtr.Zero, cwd, ref si, out var pi))
            throw new Win32Exception(Marshal.GetLastWin32Error(), "CreateProcessWithLogonW (netonly) failed");
        CloseHandle(pi.hThread); CloseHandle(pi.hProcess);
        using var p = System.Diagnostics.Process.GetProcessById(pi.dwProcessId);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(timeoutSec));
        try { await p.WaitForExitAsync(cts.Token); }
        catch (OperationCanceledException) { try { p.Kill(true); } catch { } throw new TimeoutException($"Workbench worker timed out after {timeoutSec}s"); }
        return p.ExitCode;
    }
}
