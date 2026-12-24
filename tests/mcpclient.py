"""Minimal MCP stdio client for tests: python mcpclient.py '[["tool",{args}],...]' [maxChars]. Server = $G64_EXE or ../bin-dev/g64-mcp.exe"""
import json, subprocess, sys, time
import os
exe = os.environ.get("G64_EXE", os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), "bin-dev", "g64-mcp.exe"))
p = subprocess.Popen([exe], stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.DEVNULL)
nid = 0
def rpc(method, params=None, notify=False):
    global nid
    msg = {"jsonrpc": "2.0", "method": method}
    if params is not None: msg["params"] = params
    if not notify: nid += 1; msg["id"] = nid
    p.stdin.write((json.dumps(msg) + "\n").encode()); p.stdin.flush()
    if notify: return None
    while True:
        line = p.stdout.readline()
        if not line: raise SystemExit("server closed")
        r = json.loads(line)
        if r.get("id") == nid: return r
rpc("initialize", {"protocolVersion": "2025-06-18", "capabilities": {}, "clientInfo": {"name": "t", "version": "1"}})
rpc("notifications/initialized", notify=True)
tools = rpc("tools/list")["result"]["tools"]
print("TOOLS:", [(t["name"], t.get("annotations", {}).get("readOnlyHint")) for t in tools])
calls = json.loads(sys.argv[1])
for name, args in calls:
    t0 = time.time(); r = rpc("tools/call", {"name": name, "arguments": args})
    res = r.get("result") or r.get("error")
    print(f"\n### {name} ({time.time()-t0:.1f}s) isError={res.get('isError') if isinstance(res, dict) else None}")
    for c in (res.get("content", []) if isinstance(res, dict) else []):
        if c["type"] == "text": print(c["text"][:int(sys.argv[2]) if len(sys.argv) > 2 else 3000])
        else: print("[", c["type"], c.get("mimeType"), len(c.get("data", "")), "b64 chars ]")
    if "content" not in res: print(res)
p.kill()
