# g64-mcp — MCP server for ICONICS GENESIS64 (GraphWorX + Workbench)

> Independent tool, not affiliated with or endorsed by ICONICS / Mitsubishi Electric. GENESIS64, GraphWorX and Workbench are their trademarks. No ICONICS binaries are included: g64 loads the DLLs of a licensed GENESIS64 installation on the same PC at runtime.

C# / .NET 10, official MCP C# SDK (ModelContextProtocol 2.5). ICONICS assemblies are loaded at runtime
from the GENESIS64 install folder (never copied). Unofficial; not affiliated with ICONICS.

## Status
| Phase | Scope | State |
|---|---|---|
| P0 | spike (see `spike/P0_FINDINGS.md`) | done 18 Dec 2026 |
| P1 | `.gdfx` read / validate / preview | done 18 Dec 2026 |
| P2 | `.gdfx` create/edit + MTT component library | done 18 Dec 2026 |
| P3–P4 | Workbench read / write (provider repos + ICONICS import, never raw SQL) | done 19 Dec 2026 (tested on IcoUnifiedConfig_MCPTEST) |
| P5 | v10.x: net48 worker `bin\wb48\g64-wb48.exe` | done 19 Dec 2026 (a GENESIS64 10.97 VM, Config_MCPTEST: read, add/remove, io_build) |
| P6 | IO list → assets + alarms + HH + pages | done 19 Dec 2026 |

## Tools
| Tool | What it does |
|---|---|
| `g64_detect` | GENESIS64 installs on this PC |
| `gdfx_inspect` / `gdfx_find` | structure, points, aliases, links / regex search |
| `gdfx_validate` / `gdfx_preview` | GraphWorX's own reader (line/col errors) / offline PNG render |
| `gdfx_new` / `gdfx_add` / `gdfx_set` / `gdfx_replace` | build and edit pages from MTT components; each edit backed up, validated, rolled back on error |
| `gdfx_backups` / `gdfx_components` | list/restore backups (`_g64bak\`) / component catalog |
| `wb_profile` | config-DB profiles (`%APPDATA%\g64-mcp\profiles.json`): server, db, version v10/v11, wbDir, credTarget (Credential Manager), allowWrite |
| `wb_schema` | entity types → CSV section, table, columns (kind/type/reference) |
| `wb_providers` / `wb_info` / `wb_list` / `wb_export` | modules, entity types + counts, rows (with `_path`), Workbench-identical CSV export |
| `wb_apply` | add/update/remove via partial CSV: snapshot → merge into full export → ICONICS import (Delete mode for removals) → re-export verify. dryRun by default; profile must allowWrite |
| `wb_restore` / `wb_snapshots` | roll a provider back to a snapshot (deletes items added since) |
| `io_template` / `io_build` | IO-list Excel → MELSEC connector (PLC + Address rows: device from sheet PLC, tag groups Area/Equipment, tags; Tag = `mel:<PLC>:<Area>/<Equipment>/<Point>`), AssetWorX tree, AlarmWorX limit/digital alarms, HH tags, pages: overview (+ live alarm strip), area, popup, per-area TREND (TrendWorX, HH pens `hh:\Configuration\<Project>\<Area>\<Equip>:<Point>`), project ALARMS (AlarmWorX viewer `ae:/<Project>`). Idempotent re-run |

## Safety
- Writes only through ICONICS's own Import (same as Workbench Import); every write takes a snapshot first (`%LOCALAPPDATA%\g64-mcp\snapshots`).
- Profiles are read-only unless `allowWrite=true`; seeded `local` (live, read-only) and `local-test` (`IcoUnifiedConfig_MCPTEST`, writable).
- SQL passwords: `cmdkey /generic:<target> /user:<u> /pass` then `wb_profile credTarget=<target>`; never in profiles.json.

## v10 (P5)
1. On the v10 server run `\\<server>\New folder\g64\collect_v10.ps1` (copies GENESIS64 DLLs to the share), then copy
   `g64\v10bin\Components` to a LOCAL folder (e.g. `%LOCALAPPDATA%\g64-mcp\v10bin\Components`; .NET Framework won't load from a share).
2. `cmdkey /generic:g64:<server>-sql /user:<sqlLogin> /pass`
3. `wb_profile action=set name=v10 server=<ip>,1433 database=Config version=v10 wbDir=<local Components> credTarget=g64:<server>-sql`
- Workgroup server with Windows auth only: `credTarget` = the Windows account + `netOnly=true` (worker runs like `runas /netonly`). Untested.
- v10 differences seen: Digital-compat input `AlarmiMessageText` (io_build reads real input names from the DB); empty roots need `root=` in wb_apply.
- A failed ICONICS import can still leave part of the file applied (even with AllowPartialImport=false) → use the snapshot + `wb_restore`.

## Build / update
```
set DOTNET_ROOT=%LOCALAPPDATA%\Microsoft\dotnet-sdk
cd src\G64Mcp
%DOTNET_ROOT%\dotnet build -c Release -o ..\..\bin-dev
%DOTNET_ROOT%\dotnet build ..\G64Wb48 -c Release -o ..\..\bin-dev\wb48
```
Claude Code holds `bin\g64-mcp.exe` open: copy bin-dev → bin, renaming locked files to `*.old` (the running copy keeps working), then restart Claude Code. Registered with `claude mcp add g64 --scope user -- <repo>\bin\g64-mcp.exe`.

## MELSEC (Mitsubishi Electric FA connector)
- Provider `melsec` has no virtual root: export/import use Root = (TypeName null, Id -1), as Workbench does; apply imports only the touched sections + VersionTable.
- New device = R/FX5/Q/L CPU over built-in Ethernet (ConnectionChannel EthernetWithIp_<series> 35/66/105/158, InterfacePc 4, InterfacePlc 256, TCP) or GX Simulator3 (190). Existing devices are never changed. Check with Test Connection.
- Runtime point path = MelDataProvider `MelPointName` regex: `mel:(folder/)*device:(group/)*tag(.member)*`; every name only `[\w space - ( )]` (io_build rejects others). Not yet read from a live PLC.

## Active Workbench project (24 Dec 26)
`wb_active` = project ACTIVE in Workbench (v11: `IcoSetup.ADMIN_WbAppProjectsRoot.ActiveProjectID` → `ADMIN_WbApplications` ProviderID → Catalog) + runtime DB per module (FwxServer.config.json) + mismatches. `database:"@active"` resolves to the Workbench active project (`@runtime` = old FwxServer.config.json behaviour). Every write (wb_apply, gdx_register, db_build, io_build) is **refused** when the target DB is not the active project (except `*_MCPTEST`), unless `allowInactiveProject=true`; results show `workbenchActiveProject` / `targetIsActiveProject`.

## Workbench menus (GENESIS64 11.5 tree = Clients\Workbench_Client\WbAppGroupDefinition.xml) — `wb_guide`

| Menu | Module | g64 key | ใช้ทำอะไร | Points | Risk |
|---|---|---|---|---|---|
| Assets | Alarms on assets | alarms-ac | alarm ที่ผูกกับ property ของเครื่องใน AssetWorX (ตั้งที่ class ครั้งเดียว ได้ทุกเครื่อง) | ae: | limited |
| Assets | Historian on assets | hh-ac | เปิดเก็บประวัติ Hyper Historian ราย property ของเครื่อง | hh: | limited |
| Analytics | BI Server | bi | ดึงข้อมูลจาก SQL / Historian / Alarm มาแปลงและเก็บเป็น data model ใช้ทำ dashboard KPIWorX และรายงาน (คล้าย ETL) | bi: | normal |
| Analytics | FDDWorX (Fault Detection & Diagnostics) | fdd | กฎตรวจจับความผิดปกติของเครื่อง (เช่น วาล์วค้าง, ทำความร้อนพร้อมเย็น) ผูกกับ class ใน Assets แสดงเป็น fault พร้อมความเสียหาย | fdd:/ac: | limited |
| Analytics | Energy AnalytiX / AnalytiX / Events | — | ชุดวิเคราะห์พลังงาน/อาคารสำเร็จรูป ทำงานบน Assets + Hyper Historian (ตั้งค่าผ่าน Assets ไม่มีฐานข้อมูลแยก) | ac:/hh: | normal |
| Data Connectivity | MELSEC (Mitsubishi connector) | melsec | ต่อ PLC Mitsubishi / GOT / อินเวอร์เตอร์ FREQROL ตรง: ตั้ง device (CPU, IP) และ tag (D100, M0 …) | mel: | normal |
| Data Connectivity | Databases (GridWorX) | gdx | เชื่อม SQL Server: connection + data object (query/SP พร้อม parameter และ column) ใช้อ่านตาราง/กราฟ และเขียนผ่าน SP | db: | normal |
| Data Connectivity | OPC UA | opcua | เชื่อมต่อ OPC UA server (endpoint, security, certificate) แล้วอ่าน tag ผ่าน ua: | ua: | normal |
| Data Connectivity | Modbus | modbus | Modbus TCP/RTU: channel, device, register (address, ชนิด, scaling) และ template ต่อรุ่นอุปกรณ์ | modbus: | normal |
| Data Connectivity | BACnet | bacnet | BACnet/IP: network, device และ object ที่ discover ได้ | bac: | normal |
| Data Connectivity | SNMP | snmp | SNMP: อ่านสถานะอุปกรณ์เครือข่าย / UPS / switch และรับ trap | snmp: | normal |
| Data Connectivity | IoT / MQTT | iot | ส่ง tag ขึ้น MQTT broker / Azure / AWS และ subscribe topic กลับมา | iot: | normal |
| Data Connectivity | Web Services (REST/SOAP) | webservices | เรียก REST/SOAP API ภายนอกเป็น tag (ws:) เช่นส่งอีเมล / ดึงข้อมูลจากระบบอื่น | ws: | normal |
| Alarms and Notifications | Alarm Server (AlarmWorX) | alarms | ตั้ง alarm: area, source (tag + ชนิด alarm), ชนิด alarm (limit/digital) พร้อม limit, ข้อความ, priority | ae: | normal |
| Alarms and Notifications | Alarm Logger | alarm-logger | เก็บประวัติ alarm ลง SQL (ดูย้อนหลัง / ทำรายงาน alarm) | ae: history | normal |
| Alarms and Notifications | AlertWorX (notifications) | alerts | ส่งแจ้งเตือน Email / SMS / WhatsApp ตาม alarm พร้อม template ข้อความ | — | normal |
| Alarms and Notifications | CFSWorX (workforce) | cfswa | รายชื่อช่าง กลุ่ม เบอร์/อีเมล และลำดับการแจ้งเตือน (escalation) ส่ง alarm ไปหาคนที่เวร | — | normal |
| Historical Data | Hyper Historian | hh | เก็บประวัติค่า tag: folder, tag, collector group (ความถี่, deadband), aggregate, calculated tag | hh: | normal |
| Historical Data | MergeWorX | mgx | รวมข้อมูลประวัติจากหลายแหล่ง (หลาย historian) เป็น tag เดียว | mgx: | normal |
| Bridging | BridgeWorX | bwx | workflow ย้ายข้อมูลระหว่างระบบตาม trigger เช่น ค่า PLC → INSERT SQL, SQL → เขียนลง PLC | bwx: | normal |
| Reports | ReportWorX | reports | รายงานจากแม่แบบ Excel ผูกข้อมูลจริง/ประวัติ สั่งออกตามเวลาหรือ event และส่งอีเมล | — | normal |
| Actions | Triggers | triggers | ตัวกระตุ้น: ตามเวลา, ค่าเปลี่ยน, alarm, ไฟล์ ให้โมดูลอื่นใช้ (report, bridging, GridWorX refresh) | — | normal |
| Actions | ScheduleWorX | scheduler | ตารางเวลา (ราย สัปดาห์/วันหยุด) สั่งเปิด-ปิดหรือเปลี่ยนค่าตามปฏิทิน | sch: | normal |
| Platform Services | Data Manager (UDM) | udm | สร้าง point คำนวณ (expression), ตัวแปรในหน่วยความจำ (register), value set | udm: | normal |
| Platform Services | Recipes | rcp | สูตรการผลิต: ชนิดสูตร (ชุด tag) และค่าของแต่ละสูตร สั่ง download ลงเครื่อง | rcp: | normal |
| Platform Services | Global Aliasing | gas | alias กลาง (#Name) และ theme ที่ใช้ร่วมกันทุกหน้าจอ | gas: | normal |
| Platform Services | Language aliasing + units | las | หลายภาษา (ข้อความแปล) และแปลงหน่วย (°C/°F, bar/psi) บนหน้าจอ | las: | normal |
| Platform Services | User profiles | prof | ค่าที่ client บันทึกต่อผู้ใช้ (layout, favorite) — ปกติไม่ต้องแก้ | — | normal |
| Servers and Redundancy | FrameWorX | frameworx | เครือข่าย server FrameWorX: server ในเครื่อง/ระยะไกล, node, redundancy (server คู่), health monitor | — | high |
| MobileHMI | MobileHMI | hmi | หน้าจอบนมือถือ (MobileHMI): tile, layout, ไอคอน, อุปกรณ์ที่ลงทะเบียน | — | normal |
| Security | Security | security | ผู้ใช้, กลุ่ม, สิทธิ์ (ACL: ใครอ่าน/เขียน/สั่งงานอะไรได้), นโยบายรหัสผ่าน | — | high |
| Project Files | Project Files | files | ไฟล์ที่เก็บในฐานข้อมูลโปรเจกต์ (หน้าจอ .gdfx และไฟล์อื่น) พร้อม version | — | medium |

Security / FrameWorX writes need `confirmRisky=true` (after the user approved the dry-run diff). "limited" = asset-extension data (alarm/historian/FDD attached to asset properties) is read/export only: those entities are loaded by Workbench through MEF extensions that g64 does not host yet; use `alarms` / `hh` instead.

CRUD test 24 Dec 26 (`tests/wb_crud_test.py` = clone→add→update→remove, `tests/wb_crud_new.py` = new item into an empty module; env `G64_PROFILE`): **v11 IcoUnifiedConfig_MCPTEST: every provider PASS** except the asset extensions alarms-ac / hh-ac / fdd (limited). **v10 Config_MCPTEST: PASS** for gdx, gas, assets, frameworx, alarms, hh, melsec, udm, triggers, webservices, alarm-logger, bwx, cfswa, las, rcp, security, alerts, opcua, files; Modbus/BACnet/SNMP/Reports/IoT/BI/MobileHMI/MergeWorX/ScheduleWorX have **no tables** in that project DB (module never set up there) — the import error now lists the real ICONICS messages. v10 quirks: Security Role/User need `UniqueName` (GUID); OPC UA server column is `PrimaryEndPointUri`.

## SQL → GridWorX → GraphWorX (24 Dec 2026)
| Tool | What it does |
|---|---|
| `sql_query` | read-only SQL on a DATA DB (every batch in one transaction, always rolled back) |
| `sql_exec` | tables/SPs/functions/views (split on GO). Profile needs `sqlWrite=true`; ICONICS config DBs refused; DROP TABLE/TRUNCATE/DELETE-without-WHERE need `force`; DROP DATABASE refused. Changed/dropped modules are scripted to `restore.sql` first (new ones → DROP IF EXISTS) = `undo`. `createDatabase=true` |
| `gdx_register` | SPs → GridWorX like Workbench "read the procedure": @RETURN_VALUE + params from sys.parameters, columns from sp_describe_first_result_set, connection created if missing (string copied from an existing one), stale params/columns removed. `sp_x:300` refresh, `:dm` manipulator (sp_cfg_/sp_set_/sp_write_ default). Via wb_apply (snapshot/verify) |
| `db_build` | all of it + a page: sp_page_* → KPI card, sp_list_* → `dbgrid`, sp_trend_* → `dbchart`, `widget:"button"` → write 1 to `db:...<..>.@@Execute`. `grantExecuteTo` gives the GridWorX service account EXECUTE |

Components: `dbgrid` (GdxViewControl + GdxSubscription + GdxGridView, rowClick → #alias), `dbchart` (GdxChartView, Cluster/Stack, Bars/Line/Area/Spline).
Verified: v11 runtime (KPI/grid/chart live from SPs, SP change → param added + column removed); v10 Config_MCPTEST against a real EMS database → rows identical to the hand-made Workbench import (37/37). Button click not yet tested in runtime.
Gotchas: IcoFwxServer runs as NETWORK SERVICE → needs a user + EXECUTE in the data DB; `Data Source=(local)` is wrong when SQL is a named instance; an unset `<#alias#>` is sent literally (no rows).

## Runtime-verified (19 Dec 2026, GENESIS64 11.5 demo licence)
- Pages open in GwxRuntimeApp; ac: values live (svrsim via AssetWorX), lamps, DETAIL popup (table, entry, ON/OFF), nav buttons, header clock.
- AlarmWorX viewer: rows from `ae:/<Project>` with time/source/priority/type/message/ack. Needs the subscription `Fields` (GroupMap = alphabetical rank of EventName+Name, plus Area/AlmsBaseType) and ALL fields declared as grid columns, else rows are empty or shifted.
- Trend viewer: charts, 1 h span and manual pen ranges OK; data needs Hyper Historian collecting.
- Popups: GwxWindowProperties MenuVisible/NavigationBarVisible/StatusBarVisible/ShowContextMenu=False (real-project style).
- Not yet: live `mel:` read — MelPointManagerService (Manual) is not started by FrameWorX; start it elevated, or set it Automatic.

## `@active` database
`local` profile uses `database: "@active"`: each module goes to the DB its runtime reads, from `ProgramData\ICONICS\<ver>\Servers\FwxServer.config.json` (modules can point at different DBs, e.g. Assets/Alarms in a project DB and Security in IcoUnifiedConfig). Writing to IcoUnifiedConfig when the runtime reads another DB changes nothing on screen.

## Alarm types
io_build uses `Alarm Limit - compat` / `Digital - compat`; if a project lacks them it falls back to the project's own types (any type with Hi/LoValue + DataSource; `Digital*`), keeping the limits the type can hold and noting the rest.

## Notes
- The validator's out param is `Ico.Windows.Markup.XamlParseExceptions` (an Exception); real errors are in `.Errors`.
- No dispatcher pumping after load/layout: some ICONICS controls block the UI thread forever once messages run.
- Worker = same exe with `--worker validate|preview <file> <sync 1|0> [png] [maxWidth]`; `G64_TRACE=1` traces stages to stderr.
- Load deadlock with the WPF sync context → host retries without it and adds a warning.
