using System.Runtime.InteropServices;
using System.Text;

namespace G64Mcp;

/// <summary>Reads a generic credential from Windows Credential Manager (cmdkey /generic:NAME /user:U /pass:P), so SQL passwords never sit in profiles.json.</summary>
static class WinCred
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct CREDENTIAL
    {
        public int Flags, Type; public string TargetName, Comment; public long LastWritten;
        public int CredentialBlobSize; public IntPtr CredentialBlob; public int Persist, AttributeCount;
        public IntPtr Attributes; public string TargetAlias, UserName;
    }
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool CredRead(string target, int type, int flags, out IntPtr cred);
    [DllImport("advapi32.dll")] static extern void CredFree(IntPtr cred);

    public static (string user, string password)? Read(string target)
    {
        foreach (var type in new[] { 1 /*GENERIC*/, 2 /*DOMAIN_PASSWORD*/ })
        {
            if (!CredRead(target, type, 0, out var p)) continue;
            try
            {
                var c = Marshal.PtrToStructure<CREDENTIAL>(p);
                var pw = c.CredentialBlobSize > 0 ? Marshal.PtrToStringUni(c.CredentialBlob, c.CredentialBlobSize / 2) : "";
                return (c.UserName, pw);
            }
            finally { CredFree(p); }
        }
        return null;
    }
}
