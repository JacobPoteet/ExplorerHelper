<#
.SYNOPSIS
    Build Explorer Helper from this checkout and install it for the current user.

.DESCRIPTION
    Publishes the self-contained single-file exe, as build.ps1 does, and mirrors it into
    %LOCALAPPDATA%\Programs\ExplorerHelper, the folder the release installer uses. It then
    writes the same HKCU "Clean this folder" context-menu keys and Start menu shortcut, so
    right-clicking a folder opens this build. Run it again after pulling; no version bump or
    release is involved.

    Settings live in %APPDATA%\ExplorerHelper and are never touched. An installer copy is
    overwritten in place, and its uninstaller still removes it.

    The script refuses to run while Explorer Helper is open, since the exe can't be replaced
    while it runs.

.PARAMETER Launch
    Start Explorer Helper once the install finishes (it shows its folder picker).
#>
param([switch]$Launch)

$ErrorActionPreference = "Stop"

$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root "src\ExplorerHelper\ExplorerHelper.csproj"
$staging = Join-Path $root "artifacts\local-install"
$target = Join-Path $env:LOCALAPPDATA "Programs\ExplorerHelper"
$exe = Join-Path $target "ExplorerHelper.exe"

$running = Get-Process -Name ExplorerHelper -ErrorAction SilentlyContinue
if ($running) {
    Write-Host "Explorer Helper is running (PID $($running.Id -join ', ')). Close it first." -ForegroundColor Yellow
    exit 1
}

$commit = (git -C $root rev-parse --short HEAD).Trim()
$branch = (git -C $root branch --show-current).Trim()
$dirty = [bool](git -C $root status --porcelain)
$label = if ($dirty) { "$commit with uncommitted changes" } else { $commit }

Write-Host "Publishing Explorer Helper from $branch at $label..." -ForegroundColor Cyan
if (Test-Path $staging) { Remove-Item $staging -Recurse -Force }
# SourceRevisionId lands in the informational version, so the installed exe records its commit.
dotnet publish $project -c Release -r win-x64 --self-contained -p:PublishSingleFile=true `
    -p:SourceRevisionId=$commit -o $staging --nologo
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

# /MIR removes files a newer build no longer ships. /XF spares the uninstaller a release
# installer left here. Robocopy exit codes below 8 mean success.
robocopy $staging $target /MIR /XF "unins*" /NFL /NDL /NJH /NJS /NP | Out-Null
if ($LASTEXITCODE -ge 8) {
    Write-Error "Copying into $target failed (robocopy exit $LASTEXITCODE)."
    exit 1
}

Set-Content -Path (Join-Path $target "install.txt") -Encoding ASCII -Value @(
    "branch: $branch"
    "commit: $label"
    "installed: $(Get-Date -Format 'yyyy-MM-dd HH:mm')"
)

# The same keys installer\ExplorerHelper.iss writes. A folder passes itself as %1; the
# background of an open folder passes the folder as %V.
foreach ($entry in @(
        @{ Key = "HKCU:\Software\Classes\Directory\shell\ExplorerHelper"; Arg = "%1" },
        @{ Key = "HKCU:\Software\Classes\Directory\Background\shell\ExplorerHelper"; Arg = "%V" })) {
    New-Item -Path "$($entry.Key)\command" -Force | Out-Null
    Set-ItemProperty -Path $entry.Key -Name "(default)" -Value "Clean this folder"
    Set-ItemProperty -Path $entry.Key -Name "Icon" -Value $exe
    Set-ItemProperty -Path "$($entry.Key)\command" -Name "(default)" -Value "`"$exe`" `"$($entry.Arg)`""
}

$shortcut = Join-Path ([Environment]::GetFolderPath("Programs")) "Explorer Helper.lnk"
$shell = New-Object -ComObject WScript.Shell
$link = $shell.CreateShortcut($shortcut)
$link.TargetPath = $exe
$link.WorkingDirectory = $target
$link.Description = "Clean and organize folders from the Explorer context menu"
$link.Save()

Write-Host "Installed $label to $target. Right-click a folder > Clean this folder." -ForegroundColor Green

if ($Launch) { Start-Process $exe -WorkingDirectory $target }
exit 0
