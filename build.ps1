# Rebuilds Nockle into the App folder. A running one is asked to quit first, which also puts the taskbar back.
$ErrorActionPreference = 'Stop'
$exe = "$PSScriptRoot\App\Nockle.exe"
$running = Get-Process Nockle -ErrorAction SilentlyContinue | Where-Object Path -eq $exe
if ($running) {
    & $exe --quit
    $running | Wait-Process -Timeout 10 -ErrorAction SilentlyContinue
    if (Get-Process Nockle -ErrorAction SilentlyContinue | Where-Object Path -eq $exe) { throw 'Nockle is still running. Right-click it, choose Quit Nockle, then try again.' }
}
dotnet publish "$PSScriptRoot\src\Nockle.csproj" -c Release -o "$PSScriptRoot\App" --nologo -v q
if ($LASTEXITCODE) { throw 'Build failed' }
"Built: $exe"
