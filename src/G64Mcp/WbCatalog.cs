using System.ComponentModel;
using System.Text.Json;
using ModelContextProtocol.Server;

namespace G64Mcp;

/// <summary>What every Workbench menu is for (tree = Clients\Workbench_Client\WbAppGroupDefinition.xml, GENESIS64 11.5) and which g64 provider key edits it.</summary>
[McpServerToolType]
public static class WbCatalog
{
    public sealed record Module(string Menu, string Name, string? Key, string Purpose, string Th, string Points, string MttUse, string Risk = "normal");

    public static readonly Module[] Modules =
    {
        // ---- Assets ----
        new("Assets", "AssetWorX (Asset Catalog)", "assets",
            "Equipment hierarchy (site/area/line/machine), equipment classes = templates, properties bound to real tags, commands. One place to browse a plant; screens bind to ac: and can be reused per equipment.",
            "โครงสร้างโรงงานเป็นต้นไม้ (โรงงาน > พื้นที่ > ไลน์ > เครื่อง) แต่ละเครื่องมี property ผูกกับ tag จริง ใช้ class เป็นแม่แบบ หน้าจอผูกกับ ac: แล้วใช้ซ้ำกับทุกเครื่องได้",
            "ac:", "io_build สร้างให้จาก IO list; ทุกงาน EMS/OEE ใช้เป็นแกนข้อมูล"),
        new("Assets", "Alarms on assets", "alarms-ac",
            "Alarm definitions attached to asset properties (the alarm lives with the equipment/class).",
            "alarm ที่ผูกกับ property ของเครื่องใน AssetWorX (ตั้งที่ class ครั้งเดียว ได้ทุกเครื่อง)", "ae:", "ใช้เมื่อทำ alarm แบบ template ต่อ class. g64: ยังเขียนไม่ได้ (entity ของ extension อยู่ใน Workbench_Server\\HHConfiguration/MEF) — ใช้ provider alarms แทน", "limited"),
        new("Assets", "Historian on assets", "hh-ac",
            "Hyper Historian logging switched on per asset property.",
            "เปิดเก็บประวัติ Hyper Historian ราย property ของเครื่อง", "hh:", "เก็บประวัติแบบ template ต่อ class. g64: ยังเขียนไม่ได้ — ใช้ provider hh แทน (io_build ทำแล้ว)", "limited"),
        // ---- Analytics ----
        new("Analytics", "BI Server", "bi",
            "Data flows that pull from SQL / Hyper Historian / alarms / assets, transform and store into data models (tables, relations) for KPIWorX dashboards and reports.",
            "ดึงข้อมูลจาก SQL / Historian / Alarm มาแปลงและเก็บเป็น data model ใช้ทำ dashboard KPIWorX และรายงาน (คล้าย ETL)", "bi:", "dashboard ผู้บริหาร / KPI หลายแหล่งข้อมูล (ต้องมี licence BI)"),
        new("Analytics", "FDDWorX (Fault Detection & Diagnostics)", "fdd",
            "Rules on equipment classes that detect faults (e.g. valve stuck, simultaneous heating+cooling) with cost/priority; results appear as faults on the assets.",
            "กฎตรวจจับความผิดปกติของเครื่อง (เช่น วาล์วค้าง, ทำความร้อนพร้อมเย็น) ผูกกับ class ใน Assets แสดงเป็น fault พร้อมความเสียหาย", "fdd:/ac:", "งาน BMS/HVAC ที่ลูกค้าอยากได้ fault detection (ต้องมี licence AnalytiX). g64: อ่าน/export ได้, เขียนกฎ FDD ยังไม่ได้", "limited"),
        new("Analytics", "Energy AnalytiX / AnalytiX / Events", null,
            "Packaged energy/facility analytics built on AssetWorX classes + Hyper Historian; configured through Assets, not a separate store.",
            "ชุดวิเคราะห์พลังงาน/อาคารสำเร็จรูป ทำงานบน Assets + Hyper Historian (ตั้งค่าผ่าน Assets ไม่มีฐานข้อมูลแยก)", "ac:/hh:", "EMS แบบสำเร็จรูปของ ICONICS — MTT ทำ EMS ด้วย SQL/GridWorX เองเป็นหลัก"),
        // ---- Data Connectivity ----
        new("Data Connectivity", "MELSEC (Mitsubishi connector)", "melsec",
            "Direct connection to MELSEC PLC / GOT / FREQROL: devices (CPU, IP, route), tag groups, tags with device addresses.",
            "ต่อ PLC Mitsubishi / GOT / อินเวอร์เตอร์ FREQROL ตรง: ตั้ง device (CPU, IP) และ tag (D100, M0 …)", "mel:", "io_build สร้าง device+tag จาก IO list (คอลัมน์ PLC/Address)"),
        new("Data Connectivity", "Databases (GridWorX)", "gdx",
            "SQL Server/OLE DB connections and data objects (queries / stored procedures with parameters and result columns); data sources read, data manipulators write.",
            "เชื่อม SQL Server: connection + data object (query/SP พร้อม parameter และ column) ใช้อ่านตาราง/กราฟ และเขียนผ่าน SP", "db:", "gdx_register / db_build (EMS, OEE, report, setting page)"),
        new("Data Connectivity", "OPC UA", "opcua",
            "Connections to OPC UA servers (endpoint, security, certificates) so their tags are browsable as ua: points.",
            "เชื่อมต่อ OPC UA server (endpoint, security, certificate) แล้วอ่าน tag ผ่าน ua:", "ua:", "ต่อ KEPServer / MX OPC UA / PLC ที่มี OPC UA ในตัว"),
        new("Data Connectivity", "Modbus", "modbus",
            "Modbus TCP/RTU channels, devices, data items (register address, type, scaling), device templates, built-in alarm definitions.",
            "Modbus TCP/RTU: channel, device, register (address, ชนิด, scaling) และ template ต่อรุ่นอุปกรณ์", "modbus:", "power meter / อินเวอร์เตอร์ / gateway ในงาน EMS"),
        new("Data Connectivity", "BACnet", "bacnet",
            "BACnet/IP networks, discovered devices and objects, COV/recipients.",
            "BACnet/IP: network, device และ object ที่ discover ได้", "bac:", "งาน BMS / อาคาร (เช่น Azbil savic-net)"),
        new("Data Connectivity", "SNMP", "snmp",
            "SNMP networks/devices/tags, MIB browser items, traps.",
            "SNMP: อ่านสถานะอุปกรณ์เครือข่าย / UPS / switch และรับ trap", "snmp:", "monitor switch/UPS ในงาน Data Center"),
        new("Data Connectivity", "IoT / MQTT", "iot",
            "Publish tags to MQTT brokers / Azure / AWS (publish groups, encoders) and subscribe to topics.",
            "ส่ง tag ขึ้น MQTT broker / Azure / AWS และ subscribe topic กลับมา", "iot:", "ส่งข้อมูลขึ้น cloud "),
        new("Data Connectivity", "Web Services (REST/SOAP)", "webservices",
            "REST/SOAP services and methods with parameters, mapped to ws: tags; refresh triggers.",
            "เรียก REST/SOAP API ภายนอกเป็น tag (ws:) เช่นส่งอีเมล / ดึงข้อมูลจากระบบอื่น", "ws:", "เช่น API ส่งอีเมลของระบบอื่น"),
        // ---- Alarms and Notifications ----
        new("Alarms and Notifications", "Alarm Server (AlarmWorX)", "alarms",
            "Alarm areas, sources (tag + type), alarm types (limit/digital/deviation…) with inputs, triggers, sub-conditions and messages.",
            "ตั้ง alarm: area, source (tag + ชนิด alarm), ชนิด alarm (limit/digital) พร้อม limit, ข้อความ, priority", "ae:", "io_build สร้าง alarm จาก IO list"),
        new("Alarms and Notifications", "Alarm Logger", "alarm-logger",
            "Logs alarm/event history into SQL (collections, subscriptions, fields, storage, data exports).",
            "เก็บประวัติ alarm ลง SQL (ดูย้อนหลัง / ทำรายงาน alarm)", "ae: history", "ทุกงานที่ต้องมี alarm history"),
        new("Alarms and Notifications", "AlertWorX (notifications)", "alerts",
            "Email / SMS / voice / Twilio / WhatsApp notification providers and templates, triggered by alarms.",
            "ส่งแจ้งเตือน Email / SMS / WhatsApp ตาม alarm พร้อม template ข้อความ", "—", "แจ้งเตือนช่างเมื่อเครื่องหยุด"),
        new("Alarms and Notifications", "CFSWorX (workforce)", "cfswa",
            "Users, groups, contact info, on-call/escalation and mobile health for routing alarms to field staff.",
            "รายชื่อช่าง กลุ่ม เบอร์/อีเมล และลำดับการแจ้งเตือน (escalation) ส่ง alarm ไปหาคนที่เวร", "—", "งานที่ต้องจัดเวรรับแจ้งเตือน (ต้องมี licence CFSWorX)"),
        // ---- Historical Data ----
        new("Historical Data", "Hyper Historian", "hh",
            "Tag logging: folders, tags, collector/logging groups (rate, deadband), aggregates, calculated tags, SPC, storage.",
            "เก็บประวัติค่า tag: folder, tag, collector group (ความถี่, deadband), aggregate, calculated tag", "hh:", "io_build เปิดเก็บค่า (Historize=Y) ใช้กับกราฟ trend"),
        new("Historical Data", "MergeWorX", "mgx",
            "Merges historical data from several historians/plugins into one merged tag.",
            "รวมข้อมูลประวัติจากหลายแหล่ง (หลาย historian) เป็น tag เดียว", "mgx:", "ใช้น้อย — เมื่อย้าย/รวม historian"),
        // ---- Bridging ----
        new("Bridging", "BridgeWorX", "bwx",
            "Workflows that move data between sources on triggers (e.g. PLC values → SQL insert, SQL → PLC recipe), with templates and registers.",
            "workflow ย้ายข้อมูลระหว่างระบบตาม trigger เช่น ค่า PLC → INSERT SQL, SQL → เขียนลง PLC", "bwx:", "แทนการเขียน PLC→SQL เอง (ต้องมี licence BridgeWorX)"),
        // ---- Reports ----
        new("Reports", "ReportWorX", "reports",
            "Excel/report templates bound to live/historical data, triggers (scheduled/event), generated reports and delivery.",
            "รายงานจากแม่แบบ Excel ผูกข้อมูลจริง/ประวัติ สั่งออกตามเวลาหรือ event และส่งอีเมล", "—", "รายงานพลังงาน/ผลิตรายวัน-รายเดือน"),
        // ---- Actions ----
        new("Actions", "Triggers", "triggers",
            "Time, data-change, alarm, database, file and event triggers that other modules (reports, bridging, GridWorX) fire on.",
            "ตัวกระตุ้น: ตามเวลา, ค่าเปลี่ยน, alarm, ไฟล์ ให้โมดูลอื่นใช้ (report, bridging, GridWorX refresh)", "—", "สั่ง report ตอน 08:00 / refresh ตามเหตุการณ์"),
        new("Actions", "ScheduleWorX", "scheduler",
            "Schedules (weekly/exception), holidays, registers and value sets that drive points by calendar.",
            "ตารางเวลา (ราย สัปดาห์/วันหยุด) สั่งเปิด-ปิดหรือเปลี่ยนค่าตามปฏิทิน", "sch:", "ตารางเปิดปิดไฟ/แอร์ (งานอาคาร)"),
        // ---- Platform Services ----
        new("Platform Services", "Data Manager (UDM)", "udm",
            "Expressions (calculated points), registers (memory points), value sets, groups, alarm subscriptions.",
            "สร้าง point คำนวณ (expression), ตัวแปรในหน่วยความจำ (register), value set", "udm:", "คำนวณค่ารวม / สถานะเครื่อง โดยไม่ต้องแก้ PLC"),
        new("Platform Services", "Recipes", "rcp",
            "Recipe types (list of points) and recipes (value sets) downloaded to equipment.",
            "สูตรการผลิต: ชนิดสูตร (ชุด tag) และค่าของแต่ละสูตร สั่ง download ลงเครื่อง", "rcp:", "เปลี่ยนรุ่นการผลิต (เช่น ค่า setting ต่อ model)"),
        new("Platform Services", "Global Aliasing", "gas",
            "Global aliases (#Name) with values and themes used across displays.",
            "alias กลาง (#Name) และ theme ที่ใช้ร่วมกันทุกหน้าจอ", "gas:", "เปลี่ยนค่าทั้งระบบที่เดียว (เช่น ชื่อ server, line)"),
        new("Platform Services", "Language aliasing + units", "las",
            "Languages, translated alias texts, unit bindings and conversions for multi-language / multi-unit displays.",
            "หลายภาษา (ข้อความแปล) และแปลงหน่วย (°C/°F, bar/psi) บนหน้าจอ", "las:", "หน้าจอ ไทย/อังกฤษ/ญี่ปุ่น"),
        new("Platform Services", "User profiles", "prof",
            "Per-user client settings saved by GENESIS64 clients (layouts, favorites).",
            "ค่าที่ client บันทึกต่อผู้ใช้ (layout, favorite) — ปกติไม่ต้องแก้", "—", "ไม่ค่อยใช้"),
        // ---- Servers and Redundancy ----
        new("Servers and Redundancy", "FrameWorX", "frameworx",
            "FrameWorX server network: local/remote servers, nodes, platform services, configuration files, redundancy pairs, health monitoring.",
            "เครือข่าย server FrameWorX: server ในเครื่อง/ระยะไกล, node, redundancy (server คู่), health monitor", "—", "ตั้ง client ต่อ server, ระบบ redundant", "high"),
        // ---- MobileHMI ----
        new("MobileHMI", "MobileHMI", "hmi",
            "MobileHMI tiles, smart tiles, layouts, icons, registered devices, OEM settings for the mobile app.",
            "หน้าจอบนมือถือ (MobileHMI): tile, layout, ไอคอน, อุปกรณ์ที่ลงทะเบียน", "—", "ดูสถานะผ่านมือถือ"),
        // ---- Security ----
        new("Security", "Security", "security",
            "Users, groups/roles, ACLs (who can read/write/run what), account and password policies, global settings.",
            "ผู้ใช้, กลุ่ม, สิทธิ์ (ACL: ใครอ่าน/เขียน/สั่งงานอะไรได้), นโยบายรหัสผ่าน", "—", "login operator/engineer/admin — ผิดแล้วล็อกตัวเองออกได้", "high"),
        // ---- Project Files ----
        new("Project Files", "Project Files", "files",
            "Files stored inside the project database (displays and other files) with versions; served to clients from the DB.",
            "ไฟล์ที่เก็บในฐานข้อมูลโปรเจกต์ (หน้าจอ .gdfx และไฟล์อื่น) พร้อม version", "—", "ถ้าเก็บหน้าจอใน DB แทนโฟลเดอร์ share", "medium"),
    };

    [McpServerTool(Name = "wb_guide", ReadOnly = true, Idempotent = true)]
    [Description("What every Workbench menu (Assets, Analytics, Data Connectivity, Alarms and Notifications, Historical Data, Bridging, Reports, Actions, Platform Services, Servers and Redundancy, MobileHMI, Security, Project Files) is for, " +
        "the g64 provider key that reads/writes it (wb_list / wb_export / wb_apply / wb_schema), the point prefix it serves, how MTT uses it, and the risk of editing it. Filter by menu or key.")]
    public static string Guide([Description("Menu name or provider key (part of it); empty = all")] string? filter = null) =>
        JsonSerializer.Serialize(Modules.Where(m => filter == null || m.Menu.Contains(filter, StringComparison.OrdinalIgnoreCase) || (m.Key ?? "").Equals(filter, StringComparison.OrdinalIgnoreCase) || m.Name.Contains(filter, StringComparison.OrdinalIgnoreCase))
            .GroupBy(m => m.Menu).Select(g => new { menu = g.Key, modules = g.Select(m => new { m.Name, provider = m.Key, m.Purpose, th = m.Th, points = m.Points, mtt = m.MttUse, risk = m.Risk }) }), GdfxTools.Json);
}
