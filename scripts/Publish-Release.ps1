param(
    [string]$Version = '0.1.0',
    [string]$PlatformToolset = '',
    [string]$OutputDir = 'dist',
    [switch]$SkipNativeBuild
)

$ErrorActionPreference = 'Stop'
$RepoRoot = Resolve-Path (Join-Path $PSScriptRoot '..')
$OutputPath = if ([System.IO.Path]::IsPathRooted($OutputDir)) { $OutputDir } else { Join-Path $RepoRoot $OutputDir }
$StageDir = Join-Path $OutputPath 'iCasting-Portable-x64'
$NativeOutDir = Join-Path $RepoRoot 'x64\Release'

function Find-MSBuild {
    $vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
    if (Test-Path -LiteralPath $vswhere) {
        $found = & $vswhere -products * -requires Microsoft.Component.MSBuild -latest -find 'MSBuild\**\Bin\amd64\MSBuild.exe' | Select-Object -First 1
        if ($found -and (Test-Path -LiteralPath $found)) { return $found }
    }
    foreach ($candidate in @(
        'C:\Program Files (x86)\Microsoft Visual Studio\18\BuildTools\MSBuild\Current\Bin\amd64\MSBuild.exe',
        'C:\Program Files\Microsoft Visual Studio\18\Community\MSBuild\Current\Bin\amd64\MSBuild.exe',
        'C:\Program Files\Microsoft Visual Studio\2022\BuildTools\MSBuild\Current\Bin\amd64\MSBuild.exe',
        'C:\Program Files\Microsoft Visual Studio\2022\Community\MSBuild\Current\Bin\amd64\MSBuild.exe',
        'C:\Program Files\Microsoft Visual Studio\2022\Enterprise\MSBuild\Current\Bin\amd64\MSBuild.exe'
    )) {
        if (Test-Path -LiteralPath $candidate) { return $candidate }
    }
    $cmd = Get-Command msbuild.exe -ErrorAction SilentlyContinue
    if ($cmd) { return $cmd.Source }
    throw 'MSBuild.exe が見つかりません。Visual Studio または Build Tools をインストールしてください。'
}

function Find-VcRedistCrtDir {
    $roots = @(
        'C:\Program Files (x86)\Microsoft Visual Studio',
        'C:\Program Files\Microsoft Visual Studio'
    )
    $dirs = @()
    foreach ($root in $roots) {
        if (-not (Test-Path -LiteralPath $root)) { continue }
        $found = Get-ChildItem -LiteralPath $root -Directory -Recurse -Filter 'Microsoft.VC*.CRT' -ErrorAction SilentlyContinue |
            Where-Object { $_.FullName -match '\\VC\\Redist\\MSVC\\[^\\]+\\x64\\Microsoft\.VC\d+\.CRT$' }
        if ($found) { $dirs += $found }
    }
    if ($dirs.Count -eq 0) {
        throw 'VC++ 再頒布可能 CRT DLL フォルダ（x64\Microsoft.VC*.CRT）が見つかりません。'
    }
    return ($dirs | Sort-Object FullName -Descending | Select-Object -First 1).FullName
}

if (-not $SkipNativeBuild) {
    $msbuild = Find-MSBuild
    $buildArgs = @(
        (Join-Path $RepoRoot 'AirPlay.sln'),
        '/restore',
        '/p:Configuration=Release',
        '/p:Platform=x64',
        "/p:Version=$Version",
        '/m',
        '/nr:false'
    )
    if ($PlatformToolset) {
        $buildArgs += "/p:PlatformToolset=$PlatformToolset"
    }
    Write-Host "Building AirPlay.sln with $msbuild..."
    & $msbuild @buildArgs
    if ($LASTEXITCODE -ne 0) {
        throw "MSBuild failed with exit code $LASTEXITCODE."
    }
}

Write-Host "Preparing staging directory: $StageDir"
if (Test-Path -LiteralPath $StageDir) {
    Remove-Item -LiteralPath $StageDir -Recurse -Force
}
New-Item -ItemType Directory -Force -Path $StageDir | Out-Null

Write-Host 'Publishing Self-contained iCasting (win-x64, SingleFile)...'
& dotnet publish (Join-Path $RepoRoot 'AirPlayServer\AirPlayServer.csproj') `
    -c Release -r win-x64 --self-contained true `
    -p:Platform=x64 `
    -p:PublishSingleFile=true `
    -p:EnableCompressionInSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=false `
    -p:DebugType=none `
    -p:DebugSymbols=false `
    "-p:Version=$Version" `
    -o $StageDir
if ($LASTEXITCODE -ne 0) {
    throw "dotnet publish failed with exit code $LASTEXITCODE."
}

$nativeDlls = @(
    'AirPlayCore.dll',
    'airplay2dll.dll',
    'dnssd.dll',
    'SDL2.dll',
    'avcodec-62.dll',
    'avutil-60.dll',
    'swscale-9.dll',
    'msys-2.0.dll'
)
Write-Host 'Copying native DLLs...'
foreach ($dll in $nativeDlls) {
    $src = Join-Path $NativeOutDir $dll
    if (-not (Test-Path -LiteralPath $src)) {
        throw "必要なネイティブ DLL が見つかりません: $src"
    }
    Copy-Item -LiteralPath $src -Destination $StageDir -Force
}

$crtDir = Find-VcRedistCrtDir
Write-Host "Copying App-local VC++ CRT DLLs from: $crtDir"
Get-ChildItem -LiteralPath $crtDir -Filter '*.dll' | ForEach-Object {
    Copy-Item -LiteralPath $_.FullName -Destination $StageDir -Force
}

Write-Host 'Verifying app icon assets...'
foreach ($asset in @(
    (Join-Path $RepoRoot 'AirPlayServer\iCasting.ico'),
    (Join-Path $RepoRoot 'AirPlayServer\Assets\iCasting.png')
)) {
    if (-not (Test-Path -LiteralPath $asset)) {
        throw "必要なアイコンリソースが見つかりません: $asset"
    }
}

Write-Host 'Copying licenses and third-party notices...'
Copy-Item -LiteralPath (Join-Path $RepoRoot 'LICENSE'), (Join-Path $RepoRoot 'THIRD_PARTY_NOTICES.md') -Destination $StageDir -Force
$ffmpegLicDir = Join-Path $StageDir 'licenses\ffmpeg'
$plistLicDir = Join-Path $StageDir 'licenses\libplist'
$playfairLicDir = Join-Path $StageDir 'licenses\playfair'
$alacLicDir = Join-Path $StageDir 'licenses\alac'
New-Item -ItemType Directory -Force -Path $ffmpegLicDir, $plistLicDir, $playfairLicDir, $alacLicDir | Out-Null
Copy-Item -LiteralPath (Join-Path $RepoRoot 'external\ffmpeg\licenses\COPYING.LGPLv2.1') -Destination $ffmpegLicDir -Force
Copy-Item -LiteralPath (Join-Path $RepoRoot 'external\ffmpeg\licenses\LICENSE.md') -Destination $ffmpegLicDir -Force
Copy-Item -LiteralPath (Join-Path $RepoRoot 'external\ffmpeg\licenses\FFMPEG_BUILD_INFO-x64.txt') -Destination $ffmpegLicDir -Force
Copy-Item -LiteralPath (Join-Path $RepoRoot 'external\ffmpeg\licenses\COPYING.LGPLv2.1') -Destination $plistLicDir -Force
Copy-Item -LiteralPath (Join-Path $RepoRoot 'AirPlayServerLib\lib\playfair\LICENSE.md') -Destination (Join-Path $playfairLicDir 'COPYING.GPLv3.md') -Force
Copy-Item -LiteralPath (Join-Path $RepoRoot 'external\SDL2\LICENSE.txt') -Destination (Join-Path $StageDir 'licenses\SDL2.txt') -Force
Copy-Item -LiteralPath (Join-Path $RepoRoot 'AirPlayServerLib\lib\alac\LICENSE') -Destination (Join-Path $alacLicDir 'LICENSE') -Force

foreach ($requiredLicense in @(
    'LICENSE',
    'THIRD_PARTY_NOTICES.md',
    'licenses\ffmpeg\COPYING.LGPLv2.1',
    'licenses\ffmpeg\LICENSE.md',
    'licenses\ffmpeg\FFMPEG_BUILD_INFO-x64.txt',
    'licenses\libplist\COPYING.LGPLv2.1',
    'licenses\playfair\COPYING.GPLv3.md',
    'licenses\SDL2.txt',
    'licenses\alac\LICENSE'
)) {
    $fullLic = Join-Path $StageDir $requiredLicense
    if (-not (Test-Path -LiteralPath $fullLic)) {
        throw "配布物に必要なライセンスファイルが欠けています: $requiredLicense"
    }
}

$zipPath = Join-Path $OutputPath 'iCasting-Portable-x64.zip'
$zipShaPath = Join-Path $OutputPath 'iCasting-Portable-x64.sha256'
if (Test-Path -LiteralPath $zipPath) {
    Remove-Item -LiteralPath $zipPath -Force
}
Write-Host "Creating portable ZIP: $zipPath"
Compress-Archive -Path (Join-Path $StageDir '*') -DestinationPath $zipPath -Force
$zipHash = (Get-FileHash -Algorithm SHA256 -LiteralPath $zipPath).Hash.ToLowerInvariant()
Set-Content -LiteralPath $zipShaPath -Value "$zipHash  iCasting-Portable-x64.zip" -NoNewline

$iscc = Join-Path ${env:ProgramFiles(x86)} 'Inno Setup 6\ISCC.exe'
if (Test-Path -LiteralPath $iscc) {
    Write-Host 'Building Inno Setup installer...'
    & $iscc /Q "/DAppVersion=$Version" "/DSourceDir=$StageDir" "/O$OutputPath" (Join-Path $RepoRoot 'installer\iCasting.iss')
    if ($LASTEXITCODE -ne 0) {
        throw "Installer build failed with exit code $LASTEXITCODE."
    }
    $setupPath = Join-Path $OutputPath 'iCasting-Setup-x64.exe'
    $setupShaPath = Join-Path $OutputPath 'iCasting-Setup-x64.sha256'
    $setupHash = (Get-FileHash -Algorithm SHA256 -LiteralPath $setupPath).Hash.ToLowerInvariant()
    Set-Content -LiteralPath $setupShaPath -Value "$setupHash  iCasting-Setup-x64.exe" -NoNewline
} else {
    Write-Host 'Inno Setup (ISCC.exe) は未導入のため、ポータブル ZIP のみ生成しました。'
}

Write-Host 'Done!'
