global using System;
global using System.Collections.Generic;
global using System.IO;
global using System.Linq;
global using System.Threading;

namespace System.Runtime.CompilerServices { internal static class IsExternalInit { } }

namespace G64Mcp
{
    internal static class KvpDeconstruct
    {
        public static void Deconstruct<TK, TV>(this KeyValuePair<TK, TV> kv, out TK k, out TV v) { k = kv.Key; v = kv.Value; }
    }
}
