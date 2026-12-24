"""CRUD test for modules that are EMPTY in MCPTEST: build a new item from scratch (root display name from wb_schema), add -> remove."""
import json, os, sys, time, uuid
sys.stdout.reconfigure(encoding="utf-8")
sys.argv = sys.argv[:1] + sys.argv[1:]
import importlib.util
spec = importlib.util.spec_from_file_location("t", os.path.join(os.path.dirname(os.path.abspath(__file__)), "wb_crud_test.py"))
t = importlib.util.module_from_spec(spec); spec.loader.exec_module(t)

CASES = [
    # provider, root, csv section, header, row, risky
    ("security", "SecRolesRoot", "Ico.Security.BusinessEntities.Role", ["{LocationPath}", "Name", "UniqueName"], ["\\Groups", "G64T Role", str(uuid.uuid4())], True),
    ("security", "SecUsersRoot", "Ico.Security.BusinessEntities.User", ["{LocationPath}", "Name", "UniqueName"], ["\\Users", "g64t_user", str(uuid.uuid4())], True),
    ("alerts", "AlertEmailRoot", "Ico.Alert.Definitions.v1.AlertEmail", ["{LocationPath}", "Name", "MailServer", "Port"], ["\\Email", "G64T Mail", "smtp.example.com", "25"], False),
    ("iot", "IotMqttBrokerRoot", "Ico.iot.Definitions.v1.IotMqttBroker", ["{LocationPath}", "Name", "ServerAddress"], ["\\MQTT Brokers", "G64T Broker", "localhost"], False),
    ("opcua", "OpcUaServersRoot", "Ico.OpcUa.Definitions.v1.OpcUaServer", ["{LocationPath}", "Name", "PrimaryEndPointUri"], ["\\OPC UA Network", "G64T UA10", "opc.tcp://localhost:4840"], False),  # v10 column name
    ("opcua", "OpcUaServersRoot", "Ico.OpcUa.Definitions.v1.OpcUaServer", ["{LocationPath}", "Name", "EndpointUri"], ["\\OPC UA Network", "G64T UA", "opc.tcp://localhost:4840"], False),
    ("files", "FileArchivesRoot", "Ico.File.Definitions.v1.FileArchive", ["{LocationPath}", "Name", "Description"], ["\\Archives", "G64T Archive", "g64 test"], False),
    ("mgx", "_top", "Ico.MGX.BusinessEntities.MGXPlugin", ["{LocationPath}", "Name"], ["\\Plugins", "G64T Plugin"], False),
    # modules that are empty in v10 Config_MCPTEST
    ("gas", "GasAliasesRoot", "Ico.Gas.BusinessEntities.GasAlias", ["{LocationPath}", "Name", "Description"], ["\\Aliases", "G64T Alias", "g64 test"], False),
    ("modbus", "MbConversionRoot", "Ico.Modbus.Definitions.v1.MbConversion", ["{LocationPath}", "Name", "Description"], ["\\Conversions", "G64T Conv", "g64 test"], False),
    ("bi", "BiModelFoldersRoot", "Ico.Bi.Definitions.v1.BiModelFolder", ["{LocationPath}", "Name"], ["\\DataModels", "G64T Folder"], False),
    ("cfswa", "CfsWaGroupsRoot", "Ico.Wa.BusinessEntities.CfsWaGroup", ["{LocationPath}", "Name"], ["\\CfsWaGroupsRoot", "G64T Group"], False),
    ("hmi", "HmiLayoutsRoot", "Ico.Hmi.Definitions.v1.HmiLayout", ["{LocationPath}", "Name"], ["\\HmiLayoutsRoot", "G64T Layout"], False),
    ("reports", "RwxTemplatesRoot", "Ico.Rwx.BusinessEntities.RwxTemplate", ["{LocationPath}", "Name", "Description"], ["\\Templates", "G64T Template", "g64 test"], False),
    ("snmp", "SnmpTrapRoot", "Ico.Snmp.BusinessEntities.SnmpTrap", ["{LocationPath}", "Name"], ["\\Traps", "G64T Trap"], False),
    ("bacnet", "BacUnitRoot", "Ico.BACnet.BusinessEntities.BacUnit", ["{LocationPath}", "Name"], ["\\Units", "G64T Unit"], False),
    ("scheduler", "SchwxScheduleRoot", "Ico.Schwx.BusinessEntities.ScheduleFolder", ["{LocationPath}", "Name"], ["\\ScheduleRoot", "G64T Folder"], False),
]

out = []
ONLY = set(sys.argv[1:])
for prov, root, typ, hdr, row, risky in CASES:
    if ONLY and prov not in ONLY: continue
    extra = {"confirmRisky": True} if risky else {}
    r = {"provider": prov, "entity": typ, "item": "\\".join(row[:2])}
    a = t.call([["wb_apply", {"provider": prov, "profile": t.PROFILE, "csv": f"#{typ}\n" + t.qcsv([hdr, row]), "root": root, "dryRun": False, **extra}]])[0]
    a = a[1]
    r["add"] = {"summary": a.get("summary"), "verified": a.get("verified"), "failed": a.get("verifyFailed")} if isinstance(a, dict) else str(a)[:300]
    if isinstance(a, dict) and a.get("verified"):
        d = t.call([["wb_apply", {"provider": prov, "profile": t.PROFILE, "remove": [row[0] + "\\" + row[1]], "dryRun": False, **extra}]])[0][1]
        r["remove"] = {"summary": d.get("summary"), "verified": d.get("verified")} if isinstance(d, dict) else str(d)[:300]
    r["result"] = "PASS" if isinstance(r.get("add"), dict) and r["add"]["verified"] and isinstance(r.get("remove"), dict) and r["remove"]["verified"] else "FAIL"
    out.append(r)
    print(json.dumps(r, ensure_ascii=False), flush=True)
json.dump(out, open(os.path.join(t.HERE, "out", f"wb_crud_new_{time.strftime('%Y%m%d-%H%M%S')}.json"), "w", encoding="utf-8"), ensure_ascii=False, indent=1)
