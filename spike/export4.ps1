param([string]$Dll,[string]$Type,[string]$Out,[string]$Fmt="Csv",[string]$Db="IcoUnifiedConfig")
$Dir = "C:\Program Files\ICONICS\GENESIS64\Services\Workbench_Server"
[AppDomain]::CurrentDomain.add_AssemblyResolve({ param($s,$e)
  $n = ($e.Name -split ',')[0]; $p = Join-Path $Dir "$n.dll"
  if (Test-Path $p) { [Reflection.Assembly]::LoadFrom($p) } else { $null } })
[void][Runtime.InteropServices.NativeLibrary]::Load("$Dir\runtimes\win-x64\native\Microsoft.Data.SqlClient.SNI.dll")
[void][Reflection.Assembly]::LoadFrom("$Dir\runtimes\win\lib\net9.0\Microsoft.Data.SqlClient.dll")
foreach ($n in 'IcoConfigCommon','IcoConfigStorage','IcoConfigImportExport',($Dll -replace '\.dll$','')) { [void][Reflection.Assembly]::LoadFrom("$Dir\$n.dll") }
$repo = New-Object $Type
$conn = New-Object Microsoft.Data.SqlClient.SqlConnection("Server=(local)\SQLEXPRESS2019;Database=$Db;Integrated Security=true;TrustServerCertificate=true")
$repo.Connection = $conn
$v = $null; "TryReadStorageVersion: " + $repo.TryReadStorageVersion([ref]$v) + " -> $v"

$out=$Out; $fmt=$Fmt
$conns = $repo.Descriptors | ? { $_.DbName -eq 'GDX_Connections' }
"Conn descriptor: $($conns.DbName) / $($conns.ImportExportTypeName)"
$ents = @($repo.ReadAll($conns.EntityType, $null, $null, [Threading.CancellationToken]::None, $null))
$e0 = $ents[0]; "Entity type: " + $e0.GetType().FullName; $e0 | Get-Member -MemberType Property | % { "  " + $_.Name }
$keys = [Ico.Config.IEntityKey[]]@($ents | % { $_.Key })
$opt = New-Object Ico.Config.Tasks.ExportOptions; $opt.Format = $fmt; $opt.Delimiter = ','; 
"ParentKey of conn: " + $e0.ParentKey + " | key: " + $e0.Key + " | keytype " + $e0.Key.GetType().FullName
$opt.SourceParentKey = $e0.ParentKey; $opt.ChildrenOnly = $true; $opt.GenerateRelativePaths = $false
$global:msgs = [Collections.ArrayList]::new()
$prog = [Progress[Ico.Config.TaskProgressInfo]]::new()

$fs = [IO.File]::Create($out)
try { $w = New-Object Ico.Config.ImportExport.ImportExportWrapper($repo); $r = $repo.Export($fs, $opt, [Threading.CancellationToken]::None, $null); "repo.Export -> $r"; $fs.Flush(); "len after repo " + $fs.Length; $w.ExportToStream($opt, $fs) } catch { "ERR " + $_.Exception.GetBaseException() } finally { $fs.Dispose() }
"Size: " + (Get-Item $out).Length
