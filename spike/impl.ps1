param([string]$Dir,[string]$Iface)
[AppDomain]::CurrentDomain.add_AssemblyResolve({ param($s,$e)
  $n = ($e.Name -split ',')[0]; $p = Join-Path $Dir "$n.dll"
  if (Test-Path $p) { [Reflection.Assembly]::LoadFrom($p) } else { $null } })
$common = [Reflection.Assembly]::LoadFrom((Join-Path $Dir 'IcoConfigCommon.dll'))
$it = $common.GetType($Iface)
foreach ($f in Get-ChildItem $Dir -Filter 'Ico*Config*.dll') {
  try { $a = [Reflection.Assembly]::LoadFrom($f.FullName) } catch { continue }
  try { $types = $a.GetTypes() } catch [Reflection.ReflectionTypeLoadException] { $types = $_.Exception.Types | ? { $_ } } catch { continue }
  foreach ($t in $types) { if ($t -and !$t.IsInterface -and $it.IsAssignableFrom($t)) {
    "== $($f.Name): $($t.FullName) abstract=$($t.IsAbstract)"
    $t.GetConstructors() | % { "  ctor(" + (($_.GetParameters() | % { $_.ParameterType.Name + ' ' + $_.Name }) -join ', ') + ')' } } }
}
