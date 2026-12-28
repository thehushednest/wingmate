# Builds wingmate, puts it in %LOCALAPPDATA%\Wingmate, adds it to the Start menu and, registers it with the AI it finds.
# Needs the .NET 8 SDK: https://dotnet.microsoft.com/download/dotnet/8.0
$ErrorActionPreference = 'Stop'
if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) { throw 'The .NET 8 SDK is missing. Run: winget install Microsoft.DotNet.SDK.8' }
$rid = if ($env:PROCESSOR_ARCHITECTURE -eq 'ARM64') { 'win-arm64' } else { 'win-x64' }
$dest = Join-Path $env:LOCALAPPDATA 'Wingmate'
$exe = Join-Path $dest 'wingmate.exe'
$build = Join-Path $PSScriptRoot 'artifacts\install'

# Left-overs of an earlier version should not come along.
if (Test-Path $build) { Remove-Item $build -Recurse -Force }
foreach ($p in 'Wingmate', 'Wingmate.Start') {
    dotnet publish (Join-Path $PSScriptRoot "$p\$p.csproj") -c Release -r $rid --self-contained false -o $build
    if ($LASTEXITCODE -ne 0) { throw 'The build failed.' }
}
New-Item -ItemType Directory -Force $dest | Out-Null
try { Copy-Item (Join-Path $build '*') $dest -Recurse -Force }
catch { throw "Could not replace $exe. Quit Wingmate (right-click the wing near the clock) and the AI apps that may be using it, and try again. $_" }
Write-Host "Installed: $exe"

$link = (New-Object -ComObject WScript.Shell).CreateShortcut((Join-Path ([Environment]::GetFolderPath('Programs')) 'Wingmate.lnk'))
$link.TargetPath = Join-Path $dest 'wingmate-start.exe'
$link.WorkingDirectory = $dest
$link.Description = 'Let an AI see and operate this PC'
$link.Save()
Write-Host 'Start menu: Wingmate'

if (Get-Command claude -ErrorAction SilentlyContinue) {
    # A missing entry is not an error here.
    $ErrorActionPreference = 'Continue'
    claude mcp get wingmate *> $null
    if ($LASTEXITCODE -ne 0) { claude mcp add --scope user wingmate -- $exe mcp }
} else {
    Write-Host "Claude Code was not found. Other AI apps can use this command: $exe mcp"
}
& $exe doctor
