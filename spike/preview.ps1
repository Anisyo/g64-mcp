param([string]$ListFile)
$Files = Get-Content -LiteralPath $ListFile -Encoding utf8
Add-Type -AssemblyName PresentationFramework, PresentationCore, WindowsBase
$dir = "C:\Program Files\ICONICS\GENESIS64\Clients\GraphWorX"
[AppDomain]::CurrentDomain.add_AssemblyResolve({ param($s,$e)
  $n = ($e.Name -split ',')[0]; $p = Join-Path $dir "$n.dll"
  if (Test-Path $p) { [Reflection.Assembly]::LoadFrom($p) } else { $null } })
foreach ($n in 'IcoWPF','GwxRuntimeCore','GwxControls') { [void][Reflection.Assembly]::LoadFrom("$dir\$n.dll") }
[Console]::Error.WriteLine('start')
[Threading.SynchronizationContext]::SetSynchronizationContext((New-Object System.Windows.Threading.DispatcherSynchronizationContext([System.Windows.Threading.Dispatcher]::CurrentDispatcher)))
function PumpOld { $fr = New-Object System.Windows.Threading.DispatcherFrame; [void][System.Windows.Threading.Dispatcher]::CurrentDispatcher.BeginInvoke([System.Windows.Threading.DispatcherPriority]::Background, [Action]{ $fr.Continue = $false }); [System.Windows.Threading.Dispatcher]::PushFrame($fr) }
foreach ($f in $Files) {
  $sw = [Diagnostics.Stopwatch]::StartNew()
  $r = New-Object Ico.Windows.Markup.XamlReaderEx
  $errs = $null
  $fs = [IO.File]::OpenRead($f)
  try {
    $pc = New-Object System.Windows.Markup.ParserContext
    $pc.BaseUri = [Uri]$f
    $obj = $r.Load($fs, $pc, $false, [ref]$errs)
    [System.Windows.Threading.Dispatcher]::CurrentDispatcher.Invoke([Action]{}, [System.Windows.Threading.DispatcherPriority]::ApplicationIdle)
    $cnt = if ($errs) { $errs.Count } else { 0 }
    "{0} | root={1} | errors={2} | {3} ms" -f (Split-Path $f -Leaf), $obj.GetType().Name, $cnt, $sw.ElapsedMilliseconds
    $el = [System.Windows.FrameworkElement]$obj
    $w = if ($el.Width -gt 0) { $el.Width } else { 1920 }; $h = if ($el.Height -gt 0) { $el.Height } else { 1080 }
    $el.Measure([System.Windows.Size]::new($w,$h)); $el.Arrange([System.Windows.Rect]::new(0,0,$w,$h)); $el.UpdateLayout()
    [System.Windows.Threading.Dispatcher]::CurrentDispatcher.Invoke([Action]{}, [System.Windows.Threading.DispatcherPriority]::ApplicationIdle)
    $bmp = [System.Windows.Media.Imaging.RenderTargetBitmap]::new([int]$w,[int]$h,96,96,[System.Windows.Media.PixelFormats]::Pbgra32); $bmp.Render($el)
    $enc = [System.Windows.Media.Imaging.PngBitmapEncoder]::new(); $enc.Frames.Add([System.Windows.Media.Imaging.BitmapFrame]::Create($bmp))
    $png = Join-Path $PSScriptRoot ((Split-Path $f -LeafBase) + '.png'); $ps = [IO.File]::Create($png); $enc.Save($ps); $ps.Dispose(); "   png $png ${w}x${h}"
    if ($errs) { $errs | select -First 5 | % { "   - " + $_.Message } }
  } catch { "{0} | EXCEPTION {1}" -f (Split-Path $f -Leaf), $_.Exception.GetBaseException().Message }
  finally { $fs.Dispose() }
}
