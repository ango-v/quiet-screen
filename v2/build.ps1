$ErrorActionPreference = 'Stop'
$root = 'D:\DoubaoWork\静屏'
$v2 = Join-Path $root 'v2'
$src = Join-Path $root 'src'

Get-Process QuietScreen -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 250

$files = @()
$files += Get-ChildItem -LiteralPath $v2 -Filter *.cs | ForEach-Object { $_.FullName }
foreach ($n in @('Native.cs', 'Ui.cs', 'Blanker.cs', 'CountdownWindow.cs', 'IconFactory.cs', 'Log.cs')) {
    $files += (Join-Path $src $n)
}

$out = Join-Path $v2 'QuietScreen.exe'
$csc = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$args = @('/nologo', '/target:winexe', '/unsafe+', '/optimize+', '/codepage:65001', "/out:$out",
    '/r:System.dll', '/r:System.Drawing.dll', '/r:System.Windows.Forms.dll', '/r:System.Core.dll',
    '/r:System.Management.dll')
$ico = Join-Path $root 'app.ico'
if (Test-Path -LiteralPath $ico) { $args += "/win32icon:$ico" }

& $csc @args $files
"exit=$LASTEXITCODE"
if ($LASTEXITCODE -eq 0) { (Get-Item -LiteralPath $out).Length }
