param([string]$Dir,[string]$Dll,[string]$Pattern)
[AppDomain]::CurrentDomain.add_AssemblyResolve({ param($s,$e)
  $n = ($e.Name -split ',')[0]; $p = Join-Path $Dir "$n.dll"
  if (Test-Path $p) { [Reflection.Assembly]::LoadFrom($p) } else { $null } })
$a = [Reflection.Assembly]::LoadFrom((Join-Path $Dir $Dll))
try { $types = $a.GetTypes() } catch [Reflection.ReflectionTypeLoadException] { $types = $_.Exception.Types | ? { $_ } }
foreach ($t in $types | ? { $_.FullName -match $Pattern }) {
  "== $($t.FullName) : $($t.BaseType)"
  $t.GetConstructors() | % { "  ctor(" + (($_.GetParameters() | % { $_.ParameterType.FullName + ' ' + $_.Name }) -join ', ') + ')' }
  $t.GetProperties() | % { "  prop " + $_.PropertyType.Name + ' ' + $_.Name }
}
