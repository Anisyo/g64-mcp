param([string]$Dll,[string]$Type,[string]$Db='IcoUnifiedConfig')
$Dir = "C:\Program Files\ICONICS\GENESIS64\Services\Workbench_Server"
[AppDomain]::CurrentDomain.add_AssemblyResolve({ param($s,$e)
  $n = ($e.Name -split ',')[0]; $p = Join-Path $Dir "$n.dll"
  if (Test-Path $p) { [Reflection.Assembly]::LoadFrom($p) } else { $null } })
[void][Runtime.InteropServices.NativeLibrary]::Load("$Dir\runtimes\win-x64\native\Microsoft.Data.SqlClient.SNI.dll")
[void][Reflection.Assembly]::LoadFrom("$Dir\runtimes\win\lib\net9.0\Microsoft.Data.SqlClient.dll")
foreach ($n in 'IcoConfigCommon','IcoConfigStorage',($Dll -replace '\.dll$','')) { [void][Reflection.Assembly]::LoadFrom("$Dir\$n.dll") }
$repo = New-Object $Type
$conn = New-Object Microsoft.Data.SqlClient.SqlConnection("Server=(local)\SQLEXPRESS2019;Database=$Db;Integrated Security=true;TrustServerCertificate=true")
$repo.Connection = $conn
$v = $null; "TryReadStorageVersion: " + $repo.TryReadStorageVersion([ref]$v) + " -> $v"
"Descriptors: " + $repo.Descriptors.Count
$d0 = $repo.Descriptors[0]; "Descriptor type: " + $d0.GetType().FullName
$d0 | Get-Member -MemberType Property | % { "  " + $_.Name }
foreach ($d in $repo.Descriptors) { $et = $d.EntityType
  try { $res = $repo.ReadAll($et, $null, $null, [Threading.CancellationToken]::None, $null); $c = @($res).Count } catch { $c = "ERR " + $_.Exception.GetBaseException().Message }
  "  {0} -> {1}" -f $d.Name, $c }
