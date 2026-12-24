"""CRUD test of every Workbench provider on the MCPTEST config DB (profile local-test):
clone one existing row (new Name) -> add -> update Description -> remove, each step through wb_apply (ICONICS import + re-export verify).
Usage: python wb_crud_test.py [provider ...]   -> results in tests/out/wb_crud_<stamp>.json
"""
import csv, glob, io, json, os, subprocess, sys, time

sys.stdout.reconfigure(encoding="utf-8")
csv.field_size_limit(2**31 - 1)
PROFILE = os.environ.get("G64_PROFILE", "local-test")
HERE = os.path.dirname(os.path.abspath(__file__))

# preferred entity per provider (CSV section suffix); None = first usable section
PREF = {
    "gdx": "DbConnection", "gas": "GasAlias", "assets": "AcEquipment", "alarms-ac": "AcEquipment", "hh-ac": "AcEquipment", "fdd": "AcEquipment",
    "frameworx": "FwxConfigurationFiles", "alarms": "AlmsArea", "hh": "HHFolder", "melsec": "MelcoMelsecTagGroup", "modbus": "MbConversion",
    "bacnet": "BacUnit", "snmp": "SnmpDevice", "udm": "UdmExpression", "triggers": "TrgTimeItem", "reports": "RwxReport",
    "scheduler": "ScheduleFolder", "webservices": "WebRestService", "alarm-logger": "AlmlLogger", "hmi": "HmiArValue",
    "bi": "BiTable", "bwx": "BwxWorkflow", "cfswa": "CfsWaGroup", "las": "LasAlias", "rcp": "RcpRecipe", "opcua": "OpcUaGlobalDiscoveryServerXX",
}
RISKY = {"frameworx", "security"}
DROP = {"guid", "id", "created", "updated", "createdby", "updatedby", "lastmodified"}


def call(reqs, limit=400000):
    p = subprocess.run([sys.executable, os.path.join(os.environ.get("SP", HERE), "mcpclient.py"), json.dumps(reqs), str(limit)],
                       capture_output=True, text=True, encoding="utf-8", env={**os.environ, "PYTHONIOENCODING": "utf-8"})
    out = p.stdout
    res = []
    for block in out.split("### ")[1:]:
        head, _, body = block.partition("\n")
        body = body.strip()
        try:
            res.append((head, json.loads(body)))
        except Exception:
            res.append((head, body))
    return res


def sections(path):
    t = open(path, encoding="utf-16").read()
    secs, cur, need = [], None, False
    for rec in csv.reader(io.StringIO(t)):
        if not rec or not any(rec):
            cur = None if cur and not need else cur
            continue
        if rec[0].startswith("#") and not need:
            cur = {"type": rec[0][1:], "header": None, "rows": []}
            secs.append(cur); need = True; continue
        if cur is None: continue
        if need: cur["header"] = rec; need = False; continue
        cur["rows"].append(rec + [""] * (len(cur["header"]) - len(rec)))
    return secs


def qcsv(rows):
    b = io.StringIO(); w = csv.writer(b, lineterminator="\n"); w.writerows(rows); return b.getvalue()


def test(provider):
    r = {"provider": provider}
    exp = call([["wb_export", {"provider": provider, "profile": PROFILE}]])[0][1]
    if not isinstance(exp, dict) or not exp.get("files"):
        r["result"] = "no export / empty"; r["detail"] = str(exp)[:300]; return r
    pick = None
    for f in exp["files"]:
        for s in sections(f["file"]):
            if s["type"] == "VersionTable" or not s["rows"] or not s["header"]: continue
            h = s["header"]
            if "Name" not in h or "{LocationPath}" not in h: continue
            short = s["type"].split(".")[-1]
            pref = PREF.get(provider)
            if pref and not (short.endswith(pref) or pref.endswith(short)): continue
            row = next((x for x in s["rows"] if x[h.index("Name")] and ":" not in x[h.index("Name")]), None)
            if row: pick = (f["root"], s, row); break
        if pick: break
    if not pick:
        r["result"] = "no clonable row"; return r
    root, s, row = pick
    h = s["header"]
    keep = [i for i, c in enumerate(h) if c.lower() not in DROP]
    new = list(row); orig = row[h.index("Name")]
    new[h.index("Name")] = ("G64T " + orig)[:60]
    r.update(root=root, entity=s["type"], cloned=f"{row[h.index('{LocationPath}')]}\\{orig}", name=new[h.index("Name")])
    hdr = [h[i] for i in keep]; vals = [new[i] for i in keep]
    patch = f"#{s['type']}\n" + qcsv([hdr, vals])
    extra = {"confirmRisky": True} if provider in RISKY else {}
    t0 = time.time()
    a = call([["wb_apply", {"provider": provider, "profile": PROFILE, "csv": patch, "root": root, "dryRun": False, **extra}]])[0][1]
    r["add"] = {"summary": a.get("summary") if isinstance(a, dict) else a, "verified": a.get("verified") if isinstance(a, dict) else None,
                "failed": a.get("verifyFailed") if isinstance(a, dict) else None, "s": round(time.time() - t0, 1)}
    if "Description" in hdr:
        v2 = list(vals); v2[hdr.index("Description")] = "g64 CRUD test (update)"
        u = call([["wb_apply", {"provider": provider, "profile": PROFILE, "csv": f"#{s['type']}\n" + qcsv([["{LocationPath}", "Name", "Description"], [v2[hdr.index("{LocationPath}")], v2[hdr.index("Name")], v2[hdr.index("Description")]]]), "root": root, "dryRun": False, **extra}]])[0][1]
        r["update"] = {"summary": u.get("summary") if isinstance(u, dict) else u, "verified": u.get("verified") if isinstance(u, dict) else None}
    key = f"{vals[hdr.index('{LocationPath}')]}\\{vals[hdr.index('Name')]}"
    d = call([["wb_apply", {"provider": provider, "profile": PROFILE, "remove": [key], "dryRun": False, **extra}]])[0][1]
    r["remove"] = {"summary": d.get("summary") if isinstance(d, dict) else d, "verified": d.get("verified") if isinstance(d, dict) else None, "failed": d.get("verifyFailed") if isinstance(d, dict) else None}
    ok = all(x and x.get("verified") is True for x in [r.get("add"), r.get("update", {"verified": True}), r.get("remove")])
    r["result"] = "PASS" if ok else "FAIL"
    return r


if __name__ == "__main__":
    provs = sys.argv[1:] or list(PREF)
    out = []
    for p in provs:
        try:
            res = test(p)
        except Exception as ex:
            res = {"provider": p, "result": "ERROR", "detail": repr(ex)[:300]}
        out.append(res)
        print(json.dumps(res, ensure_ascii=False), flush=True)
    os.makedirs(os.path.join(HERE, "out"), exist_ok=True)
    json.dump(out, open(os.path.join(HERE, "out", f"wb_crud_{time.strftime('%Y%m%d-%H%M%S')}.json"), "w", encoding="utf-8"), ensure_ascii=False, indent=1)
