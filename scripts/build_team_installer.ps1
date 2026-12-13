# Build on Windows using Inno Setup 6.7.3. Only the build machine needs this tool.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$PlayerRoot,
    [Parameter(Mandatory)][string]$EngineNotices,
    [ValidateSet('M0', 'M1', 'M3')][string]$Milestone = 'M3',
    [string]$GestureRoot,
    [string]$ProductRevision,
    [string]$SourceManifest,
    [string]$OutputRoot,
    [string]$Iscc = "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe"
)
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
$milestoneName = $Milestone.ToUpperInvariant()
$slug = $milestoneName.ToLowerInvariant()
if (!$OutputRoot) { $OutputRoot = Join-Path $repo "dist/team-$slug" }
if ($milestoneName -ne 'M0' -and !$ProductRevision) {
    throw 'Use -ProductRevision to identify the Player source commit.'
}
if ($ProductRevision -and $ProductRevision -notmatch '\A[0-9a-f]{40}\z') {
    throw 'ProductRevision must be the full Git commit SHA.'
}

$player = (Resolve-Path -LiteralPath $PlayerRoot).ProviderPath
if (!$GestureRoot) { $GestureRoot = Join-Path $player 'Gesture' }
$gesture = (Resolve-Path -LiteralPath $GestureRoot).ProviderPath
$notices = (Resolve-Path -LiteralPath $EngineNotices).ProviderPath
$compiler = (Resolve-Path -LiteralPath $Iscc).ProviderPath
foreach ($file in 'Hyperway.exe','Hyperway_Data/Managed/Hyperway.Runtime.dll','Hyperway_Data/app.info','version.txt') {
    if (!(Test-Path -PathType Leaf -LiteralPath (Join-Path $player $file))) { throw "Missing Player file $file" }
}
$appInfo = Get-Content -Encoding utf8 -LiteralPath (Join-Path $player 'Hyperway_Data/app.info')
if ($appInfo[1] -cne '维途') { throw 'Player application name must be 维途.' }
$version = (Get-Content -Raw -Encoding utf8 -LiteralPath (Join-Path $player 'version.txt')).Trim()
if ($version -notmatch '\A[0-9]+\.[0-9]+\.[0-9]+\z') {
    throw 'Player version.txt must contain a numeric major.minor.patch version.'
}
foreach ($file in 'HyperwayGesture.exe','ThirdParty/inventory.json','ThirdParty/Python-LICENSE.txt','_internal/python311.dll','_internal/cv2/cv2.pyd') {
    if (!(Test-Path -PathType Leaf -LiteralPath (Join-Path $gesture $file))) { throw "Missing gesture file $file" }
}
$model = Join-Path $gesture '_internal/gesture_recognizer.task'
$modelSha = (Get-FileHash -LiteralPath $model).Hash.ToLowerInvariant()
if ($modelSha -ne '97952348cf6a6a4915c2ea1496b4b37ebabc50cbbf80571435643c455f2b0482') {
    throw 'The bundled gesture model differs from the reviewed model.'
}
if (!(Test-Path -PathType Leaf -LiteralPath $notices)) { throw 'Supply the Tuanjie runtime notices file.' }

$inputs = Join-Path $repo 'build/team-installer-inputs'
$null = New-Item -ItemType Directory -Force -Path $inputs, $OutputRoot
function Get-VerifiedInput($name, $url, $sha256) {
    $path = Join-Path $inputs $name
    if (!(Test-Path -LiteralPath $path -PathType Leaf)) {
        $null = New-Item -ItemType Directory -Force -Path (Split-Path -Parent $path)
        Invoke-WebRequest -Uri $url -OutFile $path
    }
    if ((Get-FileHash -LiteralPath $path).Hash -ne $sha256) { throw "Unexpected SHA-256 for $name" }
}
Get-VerifiedInput 'ChineseSimplified.isl' 'https://raw.githubusercontent.com/jrsoftware/issrc/is-6_7_3/Files/Languages/Unofficial/ChineseSimplified.isl' '7d544b9bb1d142cfa11f2e5d3cc8abe2e55f8e066c5124e3772675aa236e1278'
Get-VerifiedInput 'flatbuffers-LICENSE.txt' 'https://raw.githubusercontent.com/google/flatbuffers/v25.12.19/LICENSE' 'cfc7749b96f63bd31c3c42b5c471bf756814053e847c10f3eb003417bc523d30'

if ($milestoneName -ne 'M0') {
    Get-VerifiedInput 'PortAudio-LICENSE.txt' 'https://raw.githubusercontent.com/PortAudio/portaudio/v19.7.0/LICENSE.txt' 'ec52a1952d701f94e5135719a47376da4ee0b4a0201f1cafb49f61db6480ac3d'
    $ffmpeg = Join-Path $gesture '_internal/cv2/opencv_videoio_ffmpeg500_64.dll'
    $ffmpegSha = '7aabff029d1fa47cf56ede4dbbe05dc62da3208f07cd16471d4c966a33f9aa31'
    if ((Get-FileHash -LiteralPath $ffmpeg).Hash -ne $ffmpegSha) {
        throw 'The OpenCV FFmpeg plugin must match the pinned corresponding sources.'
    }

    $upstream = 'https://raw.githubusercontent.com/opencv/opencv_3rdparty/664c0098dcb47b361f20c1d6a518653c23f5f2b5/sources'
    $sourceHashes = @{
        'opencv_ffmpeg.tar.xz' = 'b8ed5b293311441de369160f047f277b606452fb604f5c35a7ea1edcb3ba6539'
        'opencv/opencv-videoio-ffmpeg.tar.xz' = '8ca839350bbf7be6bf10c82f538303d59718ebf71aef32644c60132bd142f893'
        'build/ffmpeg/ffmpeg-src-n7.1.tar.xz' = '65dcebb9ab64dea97f37bdd25a1b43dba807cb8d7c67e9a111729d836354fd8c'
        'build/libvpx/libvpx-src-v1.16.0.tar.xz' = '60ea79ec7a99e5e7750482c1288b3a3015b4824df45be13bb208f3bd35dde003'
        'build/aom/aom-src-v3.14.1.tar.xz' = 'f3dbb5ee8367f948ae4c90f09e8fac703dc064ab4529bf854e208633a4e9e3c7'
        'build/openh264/openh264-api-headers-v2.5.0.tar.xz' = '0040f94d11d0039505328a90b2ff48968db873e9e7967307631bf40ef5679275'
    }
    foreach ($source in $sourceHashes.Keys) {
        Get-VerifiedInput "opencv-ffmpeg/$source" "$upstream/$source" $sourceHashes[$source]
    }
}

$buildRecord = ''
if ($ProductRevision) {
    $exe = Join-Path $player 'Hyperway.exe'
    $assembly = Join-Path $player 'Hyperway_Data/Managed/Hyperway.Runtime.dll'
    $buildRecord = Join-Path $inputs "Hyperway-$milestoneName-$ProductRevision.txt"
    $sourceRecord = "Public source snapshot: $($ProductRevision.ToLowerInvariant())"
    if ($SourceManifest) {
        $SourceManifest = (Resolve-Path -LiteralPath $SourceManifest).ProviderPath
        $digest = (Get-FileHash -LiteralPath $SourceManifest).Hash.ToLowerInvariant()
        $sourceRecord = "Base commit: $ProductRevision; local build input manifest SHA-256: $digest"
    }
    @(
        "维途 $version"
        $sourceRecord
        "Hyperway.exe SHA-256: $((Get-FileHash -LiteralPath $exe).Hash.ToLowerInvariant())"
        "Hyperway.Runtime.dll SHA-256: $((Get-FileHash -LiteralPath $assembly).Hash.ToLowerInvariant())"
        "gesture_recognizer.task SHA-256: $modelSha"
    ) | Set-Content -Encoding utf8 -LiteralPath $buildRecord
}

$output = (Resolve-Path -LiteralPath $OutputRoot).ProviderPath
$guide = Join-Path $repo "packaging/windows/Play.txt"
$compilerArgs = @(
    "/DPlayerRoot=$player", "/DGestureRoot=$gesture", "/DLicenseInputs=$inputs"
    "/DEngineNotices=$notices", "/DOutputRoot=$output", "/DGuideFile=$guide"
    "/DMilestone=$milestoneName", "/DTrialVersion=$version"
    "/DBuildRecord=$buildRecord", "/DSourceManifest=$SourceManifest", (Join-Path $repo 'packaging/windows/team.iss')
)
& $compiler @compilerArgs
if ($LASTEXITCODE -ne 0) { throw "Installer compilation failed ($LASTEXITCODE)." }
$file = Get-Item -LiteralPath (Join-Path $output "Weitu-Windows-x64-Setup.exe")
(Get-FileHash -LiteralPath $file.FullName).Hash.ToLowerInvariant() + '  ' + $file.Name |
    Set-Content -Encoding ascii -LiteralPath (Join-Path $output 'SHA256SUMS.txt')
Write-Output $file.FullName
