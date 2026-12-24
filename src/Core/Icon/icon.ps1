# Makes src\Core\Nockle.ico from icon.html: every size is drawn on its own, by Edge.
#   powershell -NoProfile -ExecutionPolicy Bypass -File src\Core\Icon\icon.ps1
$ErrorActionPreference = 'Stop'
$edge = "${env:ProgramFiles(x86)}\Microsoft\Edge\Application\msedge.exe"
$tmp = Join-Path $env:TEMP ("nockle-icon-" + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory $tmp | Out-Null
$page = 'file:///' + "$PSScriptRoot\icon.html".Replace('\', '/').Replace(' ', '%20')
$sizes = 16, 20, 24, 32, 40, 48, 64, 96, 128, 256
Add-Type -AssemblyName System.Drawing
$pictures = foreach ($n in $sizes) {
    $png = "$tmp\$n.png"
    # The window is larger than the picture: Edge won't make one that small.
    Start-Process -Wait $edge "--headless=new", "--disable-gpu", "--hide-scrollbars", "--user-data-dir=`"$tmp\edge`"", "--default-background-color=00000000", "--window-size=600,400", "--screenshot=`"$png`"", "$page`?$n"
    $big = [Drawing.Bitmap]::new($png); $one = $big.Clone([Drawing.Rectangle]::new(0, 0, $n, $n), [Drawing.Imaging.PixelFormat]::Format32bppArgb); $big.Dispose()
    $m = [IO.MemoryStream]::new(); $one.Save($m, [Drawing.Imaging.ImageFormat]::Png); $one.Dispose(); , $m.ToArray()
}
$out = [IO.MemoryStream]::new(); $w = [IO.BinaryWriter]::new($out)
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$sizes.Count)
$at = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $side = [byte]($sizes[$i] % 256)
    $w.Write($side); $w.Write($side); $w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]32); $w.Write([uint32]$pictures[$i].Length); $w.Write([uint32]$at)
    $at += $pictures[$i].Length
}
foreach ($p in $pictures) { $w.Write([byte[]]$p) }
[IO.File]::WriteAllBytes((Join-Path $PSScriptRoot '..\Nockle.ico'), $out.ToArray())
Remove-Item -Recurse -Force $tmp -ErrorAction SilentlyContinue
