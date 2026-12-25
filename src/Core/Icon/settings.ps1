# Makes src\Core\Settings.png from settings.html, drawn by Edge.
#   powershell -NoProfile -ExecutionPolicy Bypass -File src\Core\Icon\settings.ps1
$ErrorActionPreference = 'Stop'
$edge = "${env:ProgramFiles(x86)}\Microsoft\Edge\Application\msedge.exe"
$tmp = Join-Path $env:TEMP ("nockle-icon-" + [guid]::NewGuid().ToString('N'))
$to = [IO.Path]::GetFullPath("$PSScriptRoot\..\Settings.png")
$page = 'file:///' + "$PSScriptRoot\settings.html".Replace('\', '/').Replace(' ', '%20')
Start-Process -Wait $edge "--headless=new", "--disable-gpu", "--hide-scrollbars", "--user-data-dir=`"$tmp`"", "--default-background-color=00000000", "--window-size=768,640", "--screenshot=`"$to`"", "`"$page`""
Remove-Item -Recurse -Force $tmp -ErrorAction SilentlyContinue
