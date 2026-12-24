param([string]$Dll,[string]$Type)
$Dir = "C:\Program Files\ICONICS\GENESIS64\Services\Workbench_Server"
[AppDomain]::CurrentDomain.add_AssemblyResolve({ param($s,$e)
  $n = ($e.Name -split ',')[0]; $p = Join-Path $Dir "$n.dll"
  if (Test-Path $p) { [Reflection.Assembly]::LoadFrom($p) } else { $null } })
$a = [Reflection.Assembly]::LoadFrom((Join-Path $Dir $Dll))
$t = $a.GetType($Type)
"implements: " + (($t.GetInterfaces() | % FullName) -join ', ')
while ($t -and $t.FullName -ne 'System.Object') {
  "== $($t.FullName)"
  $t.GetMembers([Reflection.BindingFlags]'Public,NonPublic,Instance,Static,DeclaredOnly') | ? { $_.MemberType -in 'Method','Property','Constructor','Field' -and $_.Name -notmatch '^(get_|set_|add_|remove_|<)' } | % {
    if ($_.MemberType -eq 'Property') { "  prop $($_.PropertyType.Name) $($_.Name)" } elseif ($_.MemberType -eq 'Field') { "  field $($_.FieldType.Name) $($_.Name)" }
    else { "  $($_.MemberType) $($_.Name)(" + (($_.GetParameters() | % { $_.ParameterType.Name + ' ' + $_.Name }) -join ', ') + ')' } }
  $t = $t.BaseType }
