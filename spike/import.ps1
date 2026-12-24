param([string]$Dll,[string]$Type,[string]$In,[string]$Db)
$Dir = "C:\Program Files\ICONICS\GENESIS64\Services\Workbench_Server"
[AppDomain]::CurrentDomain.add_AssemblyResolve({ param($s,$e)
  $n = ($e.Name -split ',')[0]; $p = Join-Path $Dir "$n.dll"
  if (Test-Path $p) { [Reflection.Assembly]::LoadFrom($p) } else { $null } })
[void][Runtime.InteropServices.NativeLibrary]::Load("$Dir\runtimes\win-x64\native\Microsoft.Data.SqlClient.SNI.dll")
[void][Reflection.Assembly]::LoadFrom("$Dir\runtimes\win\lib\net9.0\Microsoft.Data.SqlClient.dll")
foreach ($n in 'IcoConfigCommon','IcoConfigStorage',($Dll -replace '\.dll$','')) { [void][Reflection.Assembly]::LoadFrom("$Dir\$n.dll") }
if ($Db -notmatch 'MCPTEST') { throw "refusing: test DB only" }
"ImportModes: " + ([Enum]::GetNames([Ico.Config.Tasks.ImportModes]) -join ',')
$repo = New-Object $Type
$repo.Connection = New-Object Microsoft.Data.SqlClient.SqlConnection("Server=(local)\SQLEXPRESS2019;Database=$Db;Integrated Security=true;TrustServerCertificate=true")
$opt = New-Object Ico.Config.Tasks.ImportOptions; $opt.Format = 'Csv'; $opt.Delimiter = ','
$cd = $repo.Descriptors | ? { $_.DbName -eq 'GDX_Connections' }
$c0 = @($repo.ReadAll($cd.EntityType, $null, $null, [Threading.CancellationToken]::None, $null))[0]
$opt.TargetParentKey = $c0.ParentKey; $opt.SupportedVersion = $repo.GetSupportedVersion(); $opt.AllowPartialImport = $false
$vr = 0; $desc = ''
$fs = [IO.File]::OpenRead($In)
try { $repo.CheckImportVersion($fs, $opt, [ref]$vr, [ref]$desc); "CheckImportVersion: $vr $desc"; $fs.Dispose(); $fs = [IO.File]::OpenRead($In)
  $opt.ImportModes = "CreateAndUpdate"
  $repo.Import([IO.Stream[]]@($fs), $opt, [Threading.CancellationToken]::None, $null); "Import OK" }
catch { "ERR " + $_.Exception.GetBaseException().ToString() } finally { $fs.Dispose() }
