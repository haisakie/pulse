param(
    [Parameter(Mandatory = $true)][string]$Zip,      # where to write ffmpeg-win64.zip (attached to the release)
    [Parameter(Mandatory = $true)][string]$HashOut   # where to write its SHA-256 (built into Pulse)
)
# Packages FFmpeg (as Vanta Encoder) for Pulse's opt-in Clips feature. Pulse doesn't carry FFmpeg: it downloads this zip from its own
# release only when the user turns Clips on, and checks it against the SHA-256 built into that same Pulse release.
# Source: BtbN/FFmpeg-Builds (GPL build, the newest stable release line), run by Pulse as a separate program.
$ErrorActionPreference = 'Stop'

# If FFmpeg's own site is down (it timed out once and broke a whole release), reuse the exact zip from Pulse's previous
# release instead: it's the same kind of file, already published and checked, and Pulse verifies it by hash either way.
function Use-PreviousRelease([string]$why) {
    $repo = if ($env:GITHUB_REPOSITORY) { $env:GITHUB_REPOSITORY } else { 'haisakie/pulse' }
    Write-Host "::warning::FFmpeg source unavailable ($why). Reusing ffmpeg-win64.zip from $repo's newest release that has it."
    New-Item -ItemType Directory -Force (Split-Path $Zip), (Split-Path $HashOut) | Out-Null
    $h = @{ 'User-Agent' = 'PulseOptimizer-build' }
    if ($env:GH_TOKEN) { $h['Authorization'] = "Bearer $env:GH_TOKEN" }
    for ($try = 1; ; $try++) {
        try {
            # Not "latest": while a release is being built, the latest release is this one, with nothing attached yet.
            $from = Invoke-RestMethod -Uri "https://api.github.com/repos/$repo/releases?per_page=20" -Headers $h |
                Where-Object { -not $_.draft -and ($_.assets | Where-Object { $_.name -eq 'ffmpeg-win64.zip' -and $_.state -eq 'uploaded' }) } |
                Select-Object -First 1
            if (-not $from) { throw "no earlier release has ffmpeg-win64.zip" }
            $url = ($from.assets | Where-Object { $_.name -eq 'ffmpeg-win64.zip' } | Select-Object -First 1).browser_download_url
            Invoke-WebRequest -Uri $url -OutFile $Zip -UseBasicParsing
            Write-Host "Reused ffmpeg-win64.zip from $($from.tag_name)"
            break
        }
        catch { if ($try -ge 5) { throw "Neither FFmpeg's source nor Pulse's previous release could be downloaded: $why / $($_.Exception.Message)" }; Start-Sleep -Seconds (15 * $try) }
    }
    $hash = (Get-FileHash $Zip -Algorithm SHA256).Hash.ToLower()
    "$hash ffmpeg-win64.zip (reused from $($from.tag_name))" | Set-Content $HashOut -Encoding ascii
    Write-Host "ffmpeg-win64.zip (reused): $hash"
    exit 0
}

$headers = @{ 'User-Agent' = 'PulseOptimizer-build' }
if ($env:GH_TOKEN) { $headers['Authorization'] = "Bearer $env:GH_TOKEN" }
if ($env:PULSE_TEST_FALLBACK -eq '1') { Use-PreviousRelease 'test' }   # lets CI check the fallback path
# Vanta's own build first: the same FFmpeg plus the HDR step (tools/encoder, built by the "Vanta Encoder" workflow onto
# the vanta-encoder pre-release). Without it (not built yet, or GitHub busy), BtbN's build as before: Vanta asks the
# encoder whether it has the HDR step and simply records HDR screens the old way if not.
$repo = if ($env:GITHUB_REPOSITORY) { $env:GITHUB_REPOSITORY } else { 'haisakie/pulse' }
$asset = $null
$patched = $false
try {
    $own = Invoke-RestMethod -Uri "https://api.github.com/repos/$repo/releases/tags/vanta-encoder" -Headers $headers
    $asset = $own.assets | Where-Object { $_.name -match '^ffmpeg-n\d+\.\d+.*-win64-gpl-.*-vanta-hdr\.zip$' -and $_.state -eq 'uploaded' } | Select-Object -First 1
    if ($asset) { $patched = $true; Write-Host "FFmpeg: Vanta's own build $($asset.name)" }
} catch { Write-Host "No Vanta Encoder build to use ($($_.Exception.Message)); using BtbN's" }

# BtbN replaces its "latest" release every day; for a few minutes in between it doesn't exist (a 404 broke a release).
# Then the newest dated build ("autobuild-…") is the same thing under another name.
$release = $null
for ($try = 1; -not $release -and -not $patched; $try++) {
    try { $release = Invoke-RestMethod -Uri 'https://api.github.com/repos/BtbN/FFmpeg-Builds/releases/tags/latest' -Headers $headers }
    catch {
        try {
            $release = Invoke-RestMethod -Uri 'https://api.github.com/repos/BtbN/FFmpeg-Builds/releases?per_page=5' -Headers $headers |
                Where-Object { -not $_.draft -and $_.tag_name -like 'autobuild-*' -and ($_.assets | Where-Object { $_.name -match '-win64-gpl-\d+\.\d+\.zip$' }) } |
                Select-Object -First 1
            if ($release) { Write-Host "BtbN's 'latest' release is missing for now; using $($release.tag_name)"; break }
        } catch { }
        if ($try -ge 6) { Use-PreviousRelease $_.Exception.Message }
        Write-Host "GitHub API busy ($($_.Exception.Message)), retrying in $(20 * $try)s"
        if ($try -eq 3) { $headers.Remove('Authorization') }   # try the other rate-limit pool
        Start-Sleep -Seconds (20 * $try)
    }
}
# Stable builds only (n<major>.<minor>…-win64-gpl-<major>.<minor>.zip): "latest" names them -latest-, dated builds by commit.
if (-not $patched) {
$asset = $release.assets |
    Where-Object { $_.name -match '^ffmpeg-n(\d+)\.(\d+)[-.][^/]*-win64-gpl-\d+\.\d+\.zip$' } |
    Sort-Object { [int]($_.name -replace '^ffmpeg-n(\d+)\.(\d+).*', '$1') }, { [int]($_.name -replace '^ffmpeg-n(\d+)\.(\d+).*', '$2') } |
    Select-Object -Last 1
}
if (-not $asset) { Use-PreviousRelease "no stable win64 GPL build listed" }
Write-Host "FFmpeg: $($asset.name)"

$work = Join-Path ([IO.Path]::GetTempPath()) "pulse-ffmpeg"
Remove-Item -Recurse -Force $work -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force $work, "$work/pack" | Out-Null
# GitHub's download servers sometimes time out (504); retry instead of failing the whole release.
for ($try = 1; ; $try++) {
    try { Invoke-WebRequest -Uri $asset.browser_download_url -OutFile "$work/src.zip" -UseBasicParsing; break }
    catch {
        if ($try -ge 6) { Use-PreviousRelease $_.Exception.Message }
        Write-Host "Download failed ($($_.Exception.Message)), retrying in $(15 * $try)s"
        Start-Sleep -Seconds (15 * $try)
    }
}
Expand-Archive "$work/src.zip" -DestinationPath "$work/src"
$exe = Get-ChildItem "$work/src" -Recurse -Filter ffmpeg.exe | Select-Object -First 1
$license = Get-ChildItem "$work/src" -Recurse -Filter LICENSE.txt | Select-Object -First 1
# Vanta Encoder: the same FFmpeg program under Vanta's name and icon (like Medal's "Medal Encoder"), so Task Manager
# shows "Vanta Encoder" instead of an unexplained ffmpeg.exe. Only the file's name, icon and version text change (with
# rcedit); the program itself is FFmpeg's, as built.
$encoder = "$work/pack/VantaEncoder.exe"
Copy-Item $exe.FullName $encoder
$rcedit = "$work/rcedit.exe"
$icon = Join-Path $PSScriptRoot '../src/PulseOptimizer/app.ico'
try {
    for ($try = 1; ; $try++) {
        try { Invoke-WebRequest -Uri 'https://github.com/electron/rcedit/releases/download/v2.0.0/rcedit-x64.exe' -OutFile $rcedit -UseBasicParsing; break }
        catch { if ($try -ge 4) { throw }; Start-Sleep -Seconds (10 * $try) }
    }
    $ver = ($asset.name -replace '^ffmpeg-n(\d+\.\d+).*', '$1')
    & $rcedit $encoder --set-icon $icon `
        --set-version-string FileDescription 'Vanta Encoder' `
        --set-version-string ProductName 'Vanta Encoder' `
        --set-version-string CompanyName 'Vanta' `
        --set-version-string InternalName 'VantaEncoder' `
        --set-version-string OriginalFilename 'VantaEncoder.exe' `
        --set-version-string LegalCopyright 'FFmpeg (ffmpeg.org), GNU GPL. Packaged for Vanta.' `
        --set-version-string Comments "FFmpeg $ver, used by Vanta's Clips to record and encode video."
    if ($LASTEXITCODE -ne 0) { throw "rcedit exited with $LASTEXITCODE" }
    Write-Host "Vanta Encoder: name and icon set"
} catch {
    # The name still changes; only the icon and description stay FFmpeg's.
    Write-Host "::warning::Couldn't brand Vanta Encoder ($($_.Exception.Message)); it ships renamed only."
}
if ($license) { Copy-Item $license.FullName "$work/pack/LICENSE.txt" }
@"
Vanta Encoder: FFmpeg for Vanta's Clips feature.

VantaEncoder.exe is FFmpeg, free software by the FFmpeg developers (https://ffmpeg.org), licensed under the GNU GPL
(see LICENSE.txt). $(if ($patched) { "It is $($asset.name): FFmpeg's release source built with the scripts of
https://github.com/BtbN/FFmpeg-Builds (commit in btbn-build-scripts-commit.txt), plus one change by Vanta, included as
vanta-gfxcapture-hdr.patch: the window and screen capture can bring an HDR screen back to normal brightness." } else { "It is the build $($asset.name) from https://github.com/BtbN/FFmpeg-Builds, whose page links the
exact source code and build scripts." }) Vanta only renamed the file and gave it Vanta's icon and description. Vanta runs
it as a separate program; it is not part of Vanta's own code.
"@ | Set-Content "$work/pack/README.txt" -Encoding utf8
foreach ($extra in 'vanta-gfxcapture-hdr.patch', 'btbn-build-scripts-commit.txt') {
    $f = Get-ChildItem "$work/src" -Recurse -Filter $extra | Select-Object -First 1
    if ($f) { Copy-Item $f.FullName "$work/pack/$extra" }
}

New-Item -ItemType Directory -Force (Split-Path $Zip), (Split-Path $HashOut) | Out-Null
Remove-Item $Zip -ErrorAction SilentlyContinue
Compress-Archive -Path "$work/pack/*" -DestinationPath $Zip -CompressionLevel Optimal
$hash = (Get-FileHash $Zip -Algorithm SHA256).Hash.ToLower()
"$hash $($asset.name)" | Set-Content $HashOut -Encoding ascii
Write-Host "ffmpeg-win64.zip: $hash ($([math]::Round((Get-Item $Zip).Length / 1MB)) MB)"
