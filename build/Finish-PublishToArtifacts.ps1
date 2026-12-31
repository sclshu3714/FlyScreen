# 从发布输出目录挑出可执行/安装包，按 ROADMAP §4.2 复制到 artifacts/release：
#   FlyScreen-{version}-{rid}{ext}
#
# UnixBin（独立应用）：只发布单个可执行文件，不打 zip。
# UnixArchive（Linux 安装包）：整个发布目录打成 .tar.gz（含 Fonts/、Licenses/）。
#
# 用法：
#   powershell -File build\Finish-PublishToArtifacts.ps1 -SourceDir ... -Rid win-x64 -Kind Exe
#   powershell -File build\Finish-PublishToArtifacts.ps1 -SourceDir ... -Rid maui-android -Kind Apk
#   powershell -File build\Finish-PublishToArtifacts.ps1 -SourceDir ... -Rid linux-x64 -Kind UnixBin
#   powershell -File build\Finish-PublishToArtifacts.ps1 -SourceDir ... -Rid linux-x64 -Kind UnixArchive
param(
    [Parameter(Mandatory = $true)]
    [string]$SourceDir,

    [Parameter(Mandatory = $true)]
    [string]$Rid,

    [ValidateSet('Exe', 'Apk', 'UnixBin', 'UnixArchive')]
    [string]$Kind = 'Exe',

    [string]$RepoRoot = '',
    [string]$OutDir = '',
    [string]$Version = '',

    # 默认：若 SourceDir 位于 artifacts 且不是 release/flytools，命名完成后删除该暂存目录
    [switch]$KeepSource
)

$ErrorActionPreference = 'Stop'

if (-not $RepoRoot) {
    $RepoRoot = Split-Path -Parent $PSScriptRoot
}

$SourceDir = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($SourceDir)
if (-not (Test-Path -LiteralPath $SourceDir)) {
    throw "发布目录不存在: $SourceDir"
}

function Find-ApkSignerBat {
    $roots = @(
        $env:ANDROID_HOME,
        $env:ANDROID_SDK_ROOT,
        "$env:LOCALAPPDATA\Android\Sdk",
        "${env:ProgramFiles(x86)}\Android\android-sdk",
        "${env:ProgramFiles}\Android\android-sdk",
        'C:\Android\android-sdk'
    ) | Where-Object { $_ -and (Test-Path $_) }

    foreach ($root in $roots) {
        $bt = Join-Path $root 'build-tools'
        if (-not (Test-Path $bt)) { continue }
        $vers = @(Get-ChildItem -LiteralPath $bt -Directory | Sort-Object Name -Descending)
        foreach ($ver in $vers) {
            $bat = Join-Path $ver.FullName 'apksigner.bat'
            if (Test-Path -LiteralPath $bat) { return $bat }
        }
    }
    return $null
}

function Assert-ApkInstallable {
    param([string]$ApkPath)
    $signer = Find-ApkSignerBat
    if ($signer) {
        $prev = $ErrorActionPreference
        $ErrorActionPreference = 'Continue'
        try {
            $javaHome = $null
            $jdkRoot = 'C:\Program Files\Android\openjdk'
            if (Test-Path -LiteralPath $jdkRoot) {
                $jdk = Get-ChildItem -LiteralPath $jdkRoot -Directory -ErrorAction SilentlyContinue |
                    Sort-Object Name -Descending | Select-Object -First 1
                if ($jdk -and (Test-Path -LiteralPath (Join-Path $jdk.FullName 'bin\java.exe'))) {
                    $javaHome = $jdk.FullName
                }
            }
            $prevJava = $env:JAVA_HOME
            try {
                if ($javaHome) { $env:JAVA_HOME = $javaHome }
                & $signer verify --min-sdk-version 24 $ApkPath | Out-Host
                if ($LASTEXITCODE -ne 0) {
                    throw "APK 签名校验失败（未签名或 Sig Block 损坏，安装会报 packageInfo is null）: $ApkPath"
                }
            }
            finally {
                if ($null -eq $prevJava) { Remove-Item Env:JAVA_HOME -ErrorAction SilentlyContinue }
                else { $env:JAVA_HOME = $prevJava }
            }
        }
        finally { $ErrorActionPreference = $prev }
        Write-Host "APK 签名校验通过: $ApkPath"
        return
    }

    $fs = [IO.File]::OpenRead($ApkPath)
    try {
        if ($fs.Length -lt 64) { throw "APK 太小: $ApkPath" }
        $len = [int][Math]::Min(65557, $fs.Length)
        $fs.Seek(-$len, [IO.SeekOrigin]::End) | Out-Null
        $buf = New-Object byte[] $len
        [void]$fs.Read($buf, 0, $len)
        $eocd = -1
        for ($i = $len - 22; $i -ge 0; $i--) {
            if ($buf[$i] -eq 0x50 -and $buf[$i + 1] -eq 0x4b -and $buf[$i + 2] -eq 0x05 -and $buf[$i + 3] -eq 0x06) {
                $eocd = $i
                break
            }
        }
        if ($eocd -lt 0) { throw "APK 不是有效 ZIP: $ApkPath" }
        $cdOff = [BitConverter]::ToUInt32($buf, $eocd + 16)
        $ok = $false
        if ($cdOff -ge 16) {
            $fs.Seek([int64]$cdOff - 16, [IO.SeekOrigin]::Begin) | Out-Null
            $magicBuf = New-Object byte[] 16
            [void]$fs.Read($magicBuf, 0, 16)
            $ok = ([Text.Encoding]::ASCII.GetString($magicBuf) -eq 'APK Sig Block 42')
        }
        if (-not $ok) {
            throw "APK 缺少 v2/v3 签名块（安装会报 packageInfo is null）: $ApkPath"
        }
    }
    finally { $fs.Close() }
}

function Find-PackageFile {
    param([string]$Dir, [string]$Kind)

    $files = @(Get-ChildItem -LiteralPath $Dir -File -Recurse -ErrorAction SilentlyContinue)
    if ($files.Count -eq 0) { throw "目录为空: $Dir" }

    switch ($Kind) {
        'Exe' {
            $exes = @($files | Where-Object { $_.Extension -eq '.exe' })
            if ($exes.Count -eq 0) { throw "未找到 .exe：$Dir" }
            $hit = $exes | Where-Object { $_.Name -match '^(FlyScreen|FlyScreen\.App\.Maui)' } |
                Sort-Object Length -Descending | Select-Object -First 1
            if (-not $hit) { $hit = $exes | Sort-Object Length -Descending | Select-Object -First 1 }
            return $hit.FullName
        }
        'Apk' {
            $apks = @($files | Where-Object { $_.Extension -eq '.apk' })
            if ($apks.Count -eq 0) { throw "未找到 .apk：$Dir" }
            # 只收通过 v2/v3 校验的包。Sort-Object 的 -Descending 会把 Signed 优先级一起反转，
            # 以前可能误选未签名的 com.xxx.apk，小米安装即 packageInfo is null。
            $installable = @()
            foreach ($apk in $apks) {
                try {
                    Assert-ApkInstallable -ApkPath $apk.FullName
                    $installable += $apk
                }
                catch {
                    Write-Host "跳过不可安装 APK: $($apk.FullName) — $($_.Exception.Message)"
                }
            }
            if ($installable.Count -eq 0) {
                throw "未找到已签名可安装的 APK（未签名包安装会报 packageInfo is null）：$Dir"
            }
            $hit = $installable |
                Sort-Object @{
                    Expression = {
                        if ($_.Name -match 'Signed') { 0 }
                        elseif ($_.Name -eq 'FlyScreen.apk') { 1 }
                        else { 2 }
                    }
                    Ascending = $true
                }, @{ Expression = 'Length'; Descending = $true } |
                Select-Object -First 1
            return $hit.FullName
        }
        'UnixBin' {
            $bins = @($files | Where-Object {
                    $_.Extension -eq '' -and
                    $_.Name -notmatch '^(createdump|lib|Microsoft\.|System\.)' -and
                    $_.Length -gt 1MB
                })
            if ($bins.Count -eq 0) {
                $bins = @($files | Where-Object {
                        $_.Extension -in @('', '.dll') -and $_.Length -gt 1MB -and
                        $_.Name -match 'FlyScreen'
                    })
            }
            if ($bins.Count -eq 0) { throw "未找到单文件可执行：$Dir" }
            $hit = $bins | Where-Object { $_.Name -match 'FlyScreen' } |
                Sort-Object Length -Descending | Select-Object -First 1
            if (-not $hit) { $hit = $bins | Sort-Object Length -Descending | Select-Object -First 1 }
            return $hit.FullName
        }
    }
}

# Linux 安装包：目录 → tar.gz。独立应用只交付单个可执行文件。
$packageSource = if ($Kind -eq 'UnixArchive') {
    Write-Host "安装包目录 → tar.gz: $SourceDir"
    $SourceDir
}
else {
    $sourceFile = Find-PackageFile -Dir $SourceDir -Kind $Kind
    Write-Host "选用产物: $sourceFile"
    $sourceFile
}

& {
    $nameArgs = @{
        Source   = $packageSource
        Rid      = $Rid
        RepoRoot = $RepoRoot
    }
    if ($OutDir) { $nameArgs.OutDir = $OutDir }
    if ($Version) { $nameArgs.Version = $Version }
    & (Join-Path $PSScriptRoot 'Name-FlyScreenPackage.ps1') @nameArgs
}

# 命令行直出到 artifacts/{rid} 的场景：命名进 release 后删掉暂存，避免中间目录堆积。
# Setup 任务工作区（setup-work/{jobId}）由 PublishService 统一清理，这里不碰。
if (-not $KeepSource) {
    $artifactsRoot = [IO.Path]::GetFullPath((Join-Path $RepoRoot 'artifacts'))
    $sourceFull = [IO.Path]::GetFullPath($SourceDir)
    $releaseRoot = [IO.Path]::GetFullPath((Join-Path $artifactsRoot 'release'))
    $flytoolsRoot = [IO.Path]::GetFullPath((Join-Path $artifactsRoot 'flytools'))
    $setupWorkRoot = [IO.Path]::GetFullPath((Join-Path $artifactsRoot 'setup-work'))

    $underArtifacts = $sourceFull.StartsWith($artifactsRoot + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase) `
        -or $sourceFull.Equals($artifactsRoot, [StringComparison]::OrdinalIgnoreCase)
    $isProtected = $sourceFull.StartsWith($releaseRoot, [StringComparison]::OrdinalIgnoreCase) `
        -or $sourceFull.StartsWith($flytoolsRoot, [StringComparison]::OrdinalIgnoreCase) `
        -or $sourceFull.StartsWith($setupWorkRoot, [StringComparison]::OrdinalIgnoreCase)

    if ($underArtifacts -and -not $isProtected -and (Test-Path -LiteralPath $sourceFull)) {
        try {
            Remove-Item -LiteralPath $sourceFull -Recurse -Force -ErrorAction Stop
            Write-Host "已清理发布暂存: $sourceFull"
        }
        catch {
            Write-Host "清理发布暂存失败（可稍后运行 build/Clean-Artifacts.ps1）: $sourceFull — $($_.Exception.Message)" -ForegroundColor Yellow
        }
    }
}
