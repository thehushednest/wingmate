# Hides open consoles and photographs the small window in every state, on a machine where nobody is looking. Used by the automatic checks.
$ErrorActionPreference = "Stop"
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
$exe = Join-Path $PSScriptRoot "Wingmate\bin\Debug\net8.0-windows10.0.19041.0\wingmate.exe"
(New-Object -ComObject Shell.Application).MinimizeAll(); Start-Sleep 1
$out = New-Item -ItemType Directory -Force pictures
function Shot($name) {
    $b = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
    $p = New-Object System.Drawing.Bitmap $b.Width, $b.Height
    $g = [System.Drawing.Graphics]::FromImage($p)
    $g.CopyFromScreen($b.Location, [System.Drawing.Point]::Empty, $b.Size)
    $p.Save((Join-Path $out.FullName "$name.png")); $g.Dispose(); $p.Dispose()
}
# Only the demo can be photographed: the real window keeps itself out of pictures.
$demo = Start-Process $exe "demo 4" -PassThru -WindowStyle Hidden; Start-Sleep -Milliseconds 3500
foreach ($i in 1..12) { if ($demo.HasExited) { break }; Shot "demo-$i"; Start-Sleep -Milliseconds 2600 }
if (-not $demo.WaitForExit(15000)) { Stop-Process -Id $demo.Id -Force; exit 1 }
exit $demo.ExitCode
