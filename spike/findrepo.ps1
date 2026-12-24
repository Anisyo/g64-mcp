param([string]$Dir,[string]$DllList)
$Dlls = $DllList -split ","
[AppDomain]::CurrentDomain.add_AssemblyResolve({ param($s,$e)
  $n = ($e.Name -split ',')[0]; $p = Join-Path $Dir "$n.dll"
  if (Test-Path $p) { [Reflection.Assembly]::LoadFrom($p) } else { $null } })
$st = [Reflection.Assembly]::LoadFrom("$Dir\IcoConfigStorage.dll").GetType('Ico.Config.Storage.DbConfigurationLogic')
foreach ($d in $Dlls) { $a = [Reflection.Assembly]::LoadFrom("$Dir\$d")
  try { $types = $a.GetTypes() } catch [Reflection.ReflectionTypeLoadException] { $types = $_.Exception.Types | ? { $_ } }
  $types | ? { $_ -and !$_.IsAbstract -and $st.IsAssignableFrom($_) } | % { "$d -> $($_.FullName)" } }
$eo = [Reflection.Assembly]::LoadFrom("$Dir\IcoConfigCommon.dll").GetTypes() | ? { $_.Name -in 'ExportOptions','ImportOptions' }
foreach ($t in $eo) { "== $($t.FullName)"; $t.GetConstructors() | % { "  ctor(" + (($_.GetParameters() | % { $_.ParameterType.Name + ' ' + $_.Name }) -join ', ') + ')' }; $t.GetProperties() | % { "  prop $($_.PropertyType.Name) $($_.Name)" } }
