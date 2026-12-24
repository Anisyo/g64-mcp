param([string]$Dll, [string]$Pattern)
$dir = "C:\Program Files\ICONICS\GENESIS64\Clients\GraphWorX"
[AppDomain]::CurrentDomain.add_AssemblyResolve({ param($s,$e)
  $n = ($e.Name -split ',')[0]; $p = Join-Path $dir "$n.dll"
  if (Test-Path $p) { [Reflection.Assembly]::LoadFrom($p) } else { $null } })
$a = [Reflection.Assembly]::LoadFrom((Join-Path $dir $Dll))
try { $types = $a.GetTypes() } catch [Reflection.ReflectionTypeLoadException] { $types = $_.Exception.Types | ? { $_ } }
foreach ($t in $types | ? { $_.FullName -match $Pattern }) {
  "== $($t.FullName)"
  $t.GetMethods([Reflection.BindingFlags]'Public,Static,Instance,DeclaredOnly') | % { "  " + $(if($_.IsStatic){'static '}) + $_.ReturnType.Name + ' ' + $_.Name + '(' + (($_.GetParameters() | % { $_.ParameterType.Name + ' ' + $_.Name }) -join ', ') + ')' }
}
