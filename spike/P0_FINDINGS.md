# g64-mcp — P0 spike findings (18 Dec 2026, GENESIS64 v11.5 on this PC)

## Runtime
- v11.5 = **.NET 10** (GwxRuntimeApp.runtimeconfig.json tfm net10.0 + WindowsDesktop). pwsh 7.7 (.NET 11) loads the DLLs fine.
- v10.97 = .NET Framework 4.x → needs a separate worker (Windows PowerShell 5.1 / net48) on a v10 machine.
- No .NET SDK installed here (runtimes only). Spike scripts = pwsh; real worker can stay pwsh or get a C# build later.

## GraphWorX (.gdfx)
- Validator: `Ico.Windows.Markup.XamlReaderEx` in `Clients\GraphWorX\IcoWPF.dll`; instance
  `Load(Stream, ParserContext, abortOnFirstError=false, out XamlParseExceptions)`. Preload IcoWPF, GwxRuntimeCore, GwxControls + AssemblyResolve to the GraphWorX folder; `Add-Type PresentationFramework`; run `-STA`.
- Needs `DispatcherSynchronizationContext` set, otherwise AwxGridView (alarm grid) fails and Rwx (ReportWorX) mock VM crashes the process from a thread-pool thread.
- With the sync context, one customer display deadlocks inside Load → **run every file in its own process with a timeout**.
- v11 reader loads v10.97 files: 35 customer/reference files tested, all 0 errors (excluding the deadlock case).
- Offline preview works: Measure/Arrange + RenderTargetBitmap → PNG, real controls render (pie, grid). See preview_sample_v10.png.
- Dispatcher flush: `Dispatcher.Invoke(noop, Background, None, 500 ms)` — ApplicationIdle never comes on busy pages.

## Workbench (IcoUnifiedConfig) — headless, no WB.exe
- Provider repos live in `Services\Workbench_Server\*Configuration.dll`, all derive `Ico.Config.Storage.DbConfigurationLogic`:
  Gdx `Ico.Gdx.Configuration.v1.GdxRepository` · Gas (Global Alias) `Ico.Gas.Configuration.v1.GasRepository` ·
  AssetWorX `Ico.Fwx.Configuration.v2.FwxRepository` · Alarms `Ico.Alms.Configuration.v1.AlmsRepository` (+AlmsAcRepository) ·
  HH `Ico.HH.Configuration.v1.HHRepository` (+HhacRepository) · MELSEC `Melco.Configuration.v1.MelcoRepository` ·
  Modbus `Ico.Modbus.Configuration.v2.ModbusRepository` · OPC UA `Ico.OpcUa.Configuration.v1.OpcUaRepository` ·
  BACnet `Ico.Bac.Configuration.v2.BacRepository` · UDM `Ico.Udm.Configuration.v1.UdmRepository` ·
  Security `Ico.Security.Configuration.v1.SecurityRepository` · Alert, Rwx, Schwx, Trg, File, Hmi, Snmp, Iot, Ws, Alml, Wb.
- SqlClient: the root `Microsoft.Data.SqlClient.dll` is a stub ("not supported on this platform"). Load
  `runtimes\win\lib\net9.0\Microsoft.Data.SqlClient.dll` and `NativeLibrary.Load(runtimes\win-x64\native\Microsoft.Data.SqlClient.SNI.dll)`.
- `repo.Connection = new SqlConnection(cs)` (closed; repo opens it). `TryReadStorageVersion` → Gdx 1.9.
- **Read**: `repo.Descriptors` (EntityDescriptor: DbName, EntityType, ImportExportTypeName…) + `ReadAll(entityType, null, null, ct, null)` — counts match SQL tables.
- **Export**: `ExportOptions{Format=Csv, Delimiter=',', SourceParentKey=<root key = ParentKey of a top entity>, ChildrenOnly=true}` → `repo.Export(stream, opt, ct, null)`. Without SourceParentKey/SourceKeys-only → empty file. Output = UTF-16 LE BOM CSV, identical to WB export, ends with `#VersionTable`.
- **Import**: `ImportOptions{Format=Csv, Delimiter=',', ImportModes=CreateAndUpdate, TargetParentKey=<root key>, SupportedVersion=repo.GetSupportedVersion()}`; `CheckImportVersion` closes the stream → reopen; `repo.Import(Stream[], opt, ct, null)`.
  Tested on `IcoUnifiedConfig_MCPTEST` (restored copy): +1 DataObject +1 Command, no duplicates. Missing TargetParentKey → NullReference.
- Minimal CSV without `#VersionTable` → "Cannot retrieve the import file version" (that's why "minimal file imports nothing").
- Also available: Create/Update/Delete/Copy/Multiply/Find/Replace on the repo (entity-level API) — not yet tried.

## Test assets
- Test DB: `(local)\SQLEXPRESS2019` → `IcoUnifiedConfig_MCPTEST` (copy of IcoUnifiedConfig, 18 Dec). Backup: `MSSQL\Backup\IcoUnifiedConfig_mcp_20261218.bak`.
- v10 SQL on the VM not reachable on 18 Dec (VM off?) → v10 test pending (P5).
