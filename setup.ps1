# Makes the one file that installs Nockle on any PC: "Setup files\Nockle-Setup.exe". Needs the .NET 11 SDK, and nothing from the internet.
$ErrorActionPreference = 'Stop'
$work = "$PSScriptRoot\src\obj\setup"; $app = "$work\app"; $out = "$PSScriptRoot\Setup files"
if (Test-Path $work) { Remove-Item $work -Recurse -Force }
New-Item -ItemType Directory -Force $app, $out | Out-Null
$version = ([xml](Get-Content "$PSScriptRoot\src\Nockle.csproj")).Project.PropertyGroup.Version

# Nockle itself, told to use only the .NET that comes with it.
dotnet publish "$PSScriptRoot\src\Nockle.csproj" -c Release -o $app --nologo -v q -p:DebugType=none -p:AppHostDotNetSearch=AppRelative -p:AppHostRelativeDotNet=dotnet "-p:IntermediateOutputPath=obj\setup\build\"
if ($LASTEXITCODE) { throw 'Build failed' }

# That .NET: the newest one of the version it is made for, from this PC.
$net = Split-Path (Get-Command dotnet).Source
foreach ($part in 'host\fxr', 'shared\Microsoft.NETCore.App', 'shared\Microsoft.WindowsDesktop.App') {
    $newest = Get-ChildItem "$net\$part" -Directory | Where-Object Name -Match '^11\.0\.\d+$' | Sort-Object { [version]$_.Name } | Select-Object -Last 1
    New-Item -ItemType Directory -Force "$app\dotnet\$part" | Out-Null
    Copy-Item $newest.FullName "$app\dotnet\$part" -Recurse
}
# Without what Nockle has no use for: Windows Forms, other garbage collectors and the tools for finding errors.
# What is left out must not be in .NET's own lists either, or it doesn't start.
$unused = '^(System\.Windows\.Forms.*|WindowsFormsIntegration.*|System\.Design|System\.Drawing\.Design|Microsoft\.VisualBasic\.Forms.*|System\.DirectoryServices|mscordaccore.*|mscordbi|Microsoft\.DiaSymReader.*|clrgc|clrgcexp|createdump)\.(dll|exe)$'
foreach ($dir in Get-ChildItem "$app\dotnet\shared\*" -Directory | Get-ChildItem -Directory) {
    Get-ChildItem $dir.FullName -Recurse -File | Where-Object Name -Match $unused | Remove-Item
    $list = (Get-ChildItem $dir.FullName -Filter *.deps.json).FullName
    $json = Get-Content $list -Raw | ConvertFrom-Json
    foreach ($target in $json.targets.PSObject.Properties.Value) { foreach ($lib in $target.PSObject.Properties.Value) { foreach ($kind in 'runtime', 'native', 'resources') {
        if ($lib.$kind) { foreach ($file in @($lib.$kind.PSObject.Properties.Name)) { if (($file -split '/')[-1] -match $unused) { $lib.$kind.PSObject.Properties.Remove($file) } } }
    } } }
    [IO.File]::WriteAllText($list, ($json | ConvertTo-Json -Depth 20))
}
Copy-Item "$net\LICENSE.txt", "$net\ThirdPartyNotices.txt" "$app\dotnet"
Copy-Item "$PSScriptRoot\LICENSE" "$app\LICENSE.txt"

# The setup runs on the .NET Framework that is part of Windows. Without the packed Nockle inside, it is what removes it.
$old = "$env:windir\Microsoft.NET\Framework64\v4.0.30319"
$sdk = (dotnet --version)
$refs = 'mscorlib', 'System', 'System.Core', 'System.Xaml', 'WPF\WindowsBase', 'WPF\PresentationCore', 'WPF\PresentationFramework' | ForEach-Object { "/reference:$old\$_.dll" }
"[assembly: System.Reflection.AssemblyVersion(`"$version`")] [assembly: System.Reflection.AssemblyTitle(`"Nockle Setup`")] [assembly: System.Reflection.AssemblyProduct(`"Nockle`")]" | Out-File "$work\Version.cs" -Encoding utf8
function Compile($to, $more) {
    dotnet "$net\sdk\$sdk\Roslyn\bincore\csc.dll" /noconfig /nostdlib /nologo /target:winexe /optimize /deterministic "/pathmap:$PSScriptRoot=Nockle" $refs "/win32icon:$PSScriptRoot\src\Core\Nockle.ico" "/win32manifest:$PSScriptRoot\src\app.manifest" "/resource:$PSScriptRoot\src\Core\Nockle.ico,Nockle.ico" $more "/out:$to" "$PSScriptRoot\setup\Setup.cs" "$PSScriptRoot\src\Core\Parts.cs" "$work\Version.cs"
    if ($LASTEXITCODE) { throw 'The setup did not build' }
}
Compile "$app\Remove.exe"
Add-Type -Path "$PSScriptRoot\setup\Pack.cs"
[Pack]::Folder($app, "$work\Nockle.pack")
Compile "$out\Nockle-Setup.exe" "/resource:$work\Nockle.pack,Nockle.pack"
'Made: {0}, version {1}, {2:0} MB' -f "$out\Nockle-Setup.exe", $version, ((Get-Item "$out\Nockle-Setup.exe").Length / 1MB)
