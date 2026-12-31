# 补齐 *-Signed.apk / FlyScreen.apk。必须以 apksigner v2/v3 可安装为准；
# 仅有 META-INF/*.RSA 的 v1 包在 Android 11+ / 小米上会报 packageInfo is null。
# 选定 RuntimeIdentifier 后 APK 落在 OutDir/<rid>/，必须递归查找，不能只看根目录。
# 切勿用 Zip 改写 .apk（会破坏 APK Sig Block）。
param(
    [Parameter(Mandatory = $true)]
    [string]$OutDir,

    [string]$PackageId = 'com.xuanniao.flyscreen',

    [string]$IntermediateDir = '',

    [string]$KeyStore = '',

    [string]$KeyStorePass = 'flyscreen',

    [string]$KeyAlias = 'flyscreen',

    [string]$KeyPass = 'flyscreen',

    # VS 存档在 MSBuild 返回后会把 *-Signed.apk 改名为包名。此开关在改名完成后把文件拷回。
    [switch]$RestoreAfterVisualStudio,

    [switch]$ApplyIdeRestore,

    # 发布路径：找不到可安装 APK 时失败，避免把未签名包送进 artifacts/release。
    [switch]$RequireSigned
)

$ErrorActionPreference = 'Stop'
$OutDir = $OutDir.Trim().Trim('"').TrimEnd('\', '/')
$PackageId = $PackageId.Trim().Trim('"')
$IntermediateDir = if ($IntermediateDir) { $IntermediateDir.Trim().Trim('"').TrimEnd('\', '/') } else { '' }
$KeyStore = if ($KeyStore) { $KeyStore.Trim().Trim('"') } else { '' }

function Get-SearchRoots {
    $roots = @()
    if ($OutDir) { $roots += $OutDir }
    if ($IntermediateDir) {
        $roots += $IntermediateDir
        # 传入 .../android/bin 时上溯到 TFM，才能扫到 android-arm64/android/bin
        $parent = Split-Path -Parent $IntermediateDir
        if ($parent) { $roots += $parent }
        $tfm = Split-Path -Parent $parent
        if ($tfm) { $roots += $tfm }
    }
    $roots | Where-Object { $_ -and (Test-Path -LiteralPath $_) } | Select-Object -Unique
}

# 签名前仅剥离磁盘 Tools 安装态；勿 Zip 改写 .apk（会破坏 Sig Block）
$stripScript = Join-Path $PSScriptRoot 'Strip-ToolsInstallState.ps1'
if (Test-Path -LiteralPath $stripScript) {
    foreach ($root in @(Get-SearchRoots)) {
        & $stripScript -Root $root
    }
}

function Start-RestoreAfterVisualStudio {
    if (-not $RestoreAfterVisualStudio) { return }
    $self = $PSCommandPath
    if (-not $self) { $self = $MyInvocation.ScriptName }
    $exe = "$env:SystemRoot\System32\WindowsPowerShell\v1.0\powershell.exe"
    # Win32_Process 不在 MSBuild 的作业里，生成结束不会把补回进程一起杀掉。
    $cmd = "`"$exe`" -NoProfile -ExecutionPolicy Bypass -File `"$self`" -OutDir `"$OutDir`" -PackageId `"$PackageId`" -ApplyIdeRestore"
    $started = $false
    try {
        $result = Invoke-CimMethod -ClassName Win32_Process -MethodName Create -Arguments @{ CommandLine = $cmd }
        $started = ($result.ReturnValue -eq 0)
    }
    catch { }
    if (-not $started) {
        Start-Process -FilePath $exe -WindowStyle Hidden -ArgumentList @(
            '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $self,
            '-OutDir', $OutDir, '-PackageId', $PackageId, '-ApplyIdeRestore'
        ) | Out-Null
    }
}

function Find-JavaHomeForApkSigner {
    # sideload keystore 是 PKCS12（现代算法）。系统 JAVA_HOME 若指向 JDK 8，
    # apksigner 会报 Invalid keystore format，重签失败，未签名包装到手机就是 packageInfo is null。
    $candidates = @()
    if ($env:JAVA_HOME) { $candidates += $env:JAVA_HOME.Trim().Trim('"') }
    $candidates += @(
        Get-ChildItem 'C:\Program Files\Android\openjdk' -Directory -ErrorAction SilentlyContinue |
            Sort-Object Name -Descending |
            ForEach-Object { $_.FullName }
    )
    $candidates += @(
        "${env:ProgramFiles}\Android\Android Studio\jbr",
        "${env:ProgramFiles}\Microsoft\jdk-21*",
        "${env:ProgramFiles}\Java\jdk-21*",
        "${env:ProgramFiles}\Java\jdk-17*"
    )
    foreach ($raw in $candidates) {
        if (-not $raw) { continue }
        $homes = @()
        if ($raw.Contains('*')) {
            $homes = @(Get-Item $raw -ErrorAction SilentlyContinue | ForEach-Object { $_.FullName })
        }
        else { $homes = @($raw) }
        foreach ($javaHomeDir in $homes) {
            $java = Join-Path $javaHomeDir 'bin\java.exe'
            if (-not (Test-Path -LiteralPath $java)) { continue }
            $prev = $ErrorActionPreference
            $ErrorActionPreference = 'Continue'
            try {
                $verText = & $java -version 2>&1 | Out-String
            }
            finally { $ErrorActionPreference = $prev }
            if ($verText -match 'version "1\.(\d+)') {
                if ([int]$Matches[1] -lt 11) { continue }
            }
            elseif ($verText -match 'version "(\d+)') {
                if ([int]$Matches[1] -lt 11) { continue }
            }
            return $javaHomeDir
        }
    }
    return $null
}

function Invoke-WithApkSignerJava {
    param([scriptblock]$Action)
    $javaHome = Find-JavaHomeForApkSigner
    $prev = $env:JAVA_HOME
    try {
        if ($javaHome) { $env:JAVA_HOME = $javaHome }
        & $Action
    }
    finally {
        if ($null -eq $prev) { Remove-Item Env:JAVA_HOME -ErrorAction SilentlyContinue }
        else { $env:JAVA_HOME = $prev }
    }
}

function Get-KeyStoreType {
    param([string]$Store)
    if (-not (Test-Path -LiteralPath $Store)) { return $null }
    $fs = [IO.File]::OpenRead($Store)
    try {
        if ($fs.Length -lt 2) { return $null }
        $b0 = $fs.ReadByte(); $b1 = $fs.ReadByte()
        if ($b0 -eq 0x30 -and $b1 -eq 0x82) { return 'PKCS12' }
        if ($b0 -eq 0xFE -and $b1 -eq 0xED) { return 'JKS' }
        return $null
    }
    finally { $fs.Close() }
}

function Find-BuildTool {
    param([string]$FileName)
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
            $hit = Join-Path $ver.FullName $FileName
            if (Test-Path -LiteralPath $hit) { return $hit }
        }
    }
    return $null
}

function Test-ApkSigBlockV2 {
    param([string]$ApkPath)
    if (-not (Test-Path -LiteralPath $ApkPath)) { return $false }
    $fs = [IO.File]::OpenRead($ApkPath)
    try {
        if ($fs.Length -lt 64) { return $false }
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
        if ($eocd -lt 0) { return $false }
        $cdOff = [BitConverter]::ToUInt32($buf, $eocd + 16)
        # cdOff 是文件绝对偏移，按绝对偏移读 APK Sig Block 魔数
        if ($cdOff -ge 16 -and $cdOff -le $fs.Length) {
            $magicFs = [IO.File]::OpenRead($ApkPath)
            try {
                $magicFs.Seek([int64]$cdOff - 16, [IO.SeekOrigin]::Begin) | Out-Null
                $magicBuf = New-Object byte[] 16
                [void]$magicFs.Read($magicBuf, 0, 16)
                $magic = [Text.Encoding]::ASCII.GetString($magicBuf)
                return $magic -eq 'APK Sig Block 42'
            }
            finally { $magicFs.Close() }
        }
        return $false
    }
    catch { return $false }
    finally { $fs.Close() }
}

function Test-ApkInstallable {
    param([string]$ApkPath)
    if (-not (Test-Path -LiteralPath $ApkPath)) { return $false }
    if ((Get-Item -LiteralPath $ApkPath).Length -lt 1024) { return $false }

    $apksigner = Find-BuildTool 'apksigner.bat'
    if ($apksigner) {
        $prev = $ErrorActionPreference
        $ErrorActionPreference = 'Continue'
        try {
            Invoke-WithApkSignerJava {
                & $apksigner verify --min-sdk-version 24 $ApkPath 1>$null 2>$null
            }
            if ($LASTEXITCODE -eq 0) { return $true }
        }
        finally { $ErrorActionPreference = $prev }
        return $false
    }

    # 无 SDK 时退回 Sig Block；绝不能把仅 v1（META-INF/*.RSA）当成可安装
    return Test-ApkSigBlockV2 $ApkPath
}

function Get-ApkFiles {
    param([string[]]$Roots)
    $files = @()
    foreach ($root in $Roots) {
        $files += @(Get-ChildItem -LiteralPath $root -Filter '*.apk' -File -Recurse -ErrorAction SilentlyContinue)
    }
    $files |
        Where-Object { $_.Length -ge 1024 } |
        Sort-Object FullName -Unique
}

function Publish-SignedCopies {
    param([string]$SignedPath)
    $plain = Join-Path $OutDir "$PackageId.apk"
    $signed = Join-Path $OutDir "$PackageId-Signed.apk"
    $stable = Join-Path $OutDir 'FlyScreen.apk'
    if (-not (Test-Path -LiteralPath $OutDir)) {
        New-Item -ItemType Directory -Force -Path $OutDir | Out-Null
    }
    if (-not [string]::Equals(
            [IO.Path]::GetFullPath($SignedPath),
            [IO.Path]::GetFullPath($signed),
            [StringComparison]::OrdinalIgnoreCase)) {
        Copy-Item -LiteralPath $SignedPath -Destination $signed -Force
    }
    Copy-Item -LiteralPath $signed -Destination $stable -Force
    # 安装/存档常拿不带 -Signed 的包名；必须用已签名字节覆盖
    Copy-Item -LiteralPath $signed -Destination $plain -Force
}

function Invoke-ZipAlign {
    param([string]$ApkPath)
    $zipalign = Find-BuildTool 'zipalign.exe'
    if (-not $zipalign) { return $true }
    $prev = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        & $zipalign -c -p 4 $ApkPath 1>$null 2>$null
        if ($LASTEXITCODE -eq 0) { return $true }
        $aligned = "$ApkPath.aligned"
        if (Test-Path -LiteralPath $aligned) { Remove-Item -LiteralPath $aligned -Force }
        & $zipalign -p -f 4 $ApkPath $aligned
        if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $aligned)) {
            Write-Warning "Ensure-MauiSignedApk: zipalign 失败 $ApkPath"
            return $false
        }
        Move-Item -LiteralPath $aligned -Destination $ApkPath -Force
        return $true
    }
    finally { $ErrorActionPreference = $prev }
}

function Invoke-SignApk {
    param([string]$ApkPath, [string]$Store, [string]$StorePass, [string]$Alias, [string]$Pass)
    $apksigner = Find-BuildTool 'apksigner.bat'
    if (-not $apksigner) {
        Write-Warning 'Ensure-MauiSignedApk: 未找到 apksigner，无法重新签名'
        return $false
    }
    if (-not (Test-Path -LiteralPath $Store)) {
        Write-Warning "Ensure-MauiSignedApk: keystore 不存在: $Store"
        return $false
    }
    if (-not (Invoke-ZipAlign $ApkPath)) { return $false }
    $ksType = Get-KeyStoreType $Store
    Write-Host "Ensure-MauiSignedApk: apksigner sign → $ApkPath"
    $script:FsApkSignOk = $false
    Invoke-WithApkSignerJava {
        $signArgs = @(
            'sign', '--ks', $Store, '--ks-key-alias', $Alias,
            '--ks-pass', "pass:$StorePass", '--key-pass', "pass:$Pass",
            '--v1-signing-enabled', 'true', '--v2-signing-enabled', 'true', '--v3-signing-enabled', 'true',
            $ApkPath
        )
        if ($ksType) {
            $signArgs = @(
                'sign', '--ks', $Store, '--ks-type', $ksType, '--ks-key-alias', $Alias,
                '--ks-pass', "pass:$StorePass", '--key-pass', "pass:$Pass",
                '--v1-signing-enabled', 'true', '--v2-signing-enabled', 'true', '--v3-signing-enabled', 'true',
                $ApkPath
            )
        }
        & $apksigner @signArgs
        $script:FsApkSignOk = ($LASTEXITCODE -eq 0)
        if ($script:FsApkSignOk) {
            & $apksigner verify --min-sdk-version 24 $ApkPath
            $script:FsApkSignOk = ($LASTEXITCODE -eq 0)
        }
    }
    if (-not $script:FsApkSignOk) {
        Write-Warning "Ensure-MauiSignedApk: apksigner sign/verify 失败"
        return $false
    }
    return $true
}

function Complete-Ensure {
    param([int]$Code, [string]$Message)
    if ($Message) {
        if ($Code -eq 0) { Write-Host $Message }
        else { Write-Warning $Message }
    }
    if ($Code -ne 0 -and $RequireSigned) { exit $Code }
    if ($Code -ne 0) { exit 0 }
    Start-RestoreAfterVisualStudio
    exit 0
}

if ($ApplyIdeRestore) {
    $plainWait = Join-Path $OutDir "$PackageId.apk"
    $signedWait = Join-Path $OutDir "$PackageId-Signed.apk"
    $stableWait = Join-Path $OutDir 'FlyScreen.apk'
    $archiveRoot = Join-Path $env:LOCALAPPDATA 'Xamarin\Mono for Android\Archives'
    for ($i = 0; $i -lt 80; $i++) {
        $hasPlain = Test-Path -LiteralPath $plainWait
        $hasSigned = Test-Path -LiteralPath $signedWait
        # IDE 会把 *-Signed.apk 改名为包名。包名还在、Signed 不在时，把同一份字节拷回去。
        if ($hasPlain -and -not $hasSigned) {
            $len1 = (Get-Item -LiteralPath $plainWait).Length
            Start-Sleep -Milliseconds 400
            if ((Test-Path -LiteralPath $signedWait) -or -not (Test-Path -LiteralPath $plainWait)) { continue }
            $len2 = (Get-Item -LiteralPath $plainWait).Length
            if ($len1 -ne $len2 -or $len2 -lt 1024) { continue }
            if (-not (Test-ApkInstallable $plainWait)) { continue }
            Copy-Item -LiteralPath $plainWait -Destination $signedWait -Force
            Copy-Item -LiteralPath $plainWait -Destination $stableWait -Force
            if (Test-Path -LiteralPath $archiveRoot) {
                $hit = Get-ChildItem -LiteralPath $archiveRoot -Recurse -Filter "$PackageId.apk" -ErrorAction SilentlyContinue |
                    Where-Object { $_.LastWriteTime -gt (Get-Date).AddMinutes(-5) -and $_.Length -eq $len2 } |
                    Sort-Object LastWriteTime -Descending |
                    Select-Object -First 1
                if ($hit) {
                    Copy-Item -LiteralPath $plainWait -Destination (Join-Path $hit.DirectoryName "$PackageId-Signed.apk") -Force
                    Copy-Item -LiteralPath $plainWait -Destination (Join-Path $hit.DirectoryName 'FlyScreen.apk') -Force
                }
            }
            exit 0
        }
        Start-Sleep -Milliseconds 250
    }
    exit 0
}

if ([string]::IsNullOrWhiteSpace($OutDir)) {
    Complete-Ensure -Code 1 -Message 'Ensure-MauiSignedApk: OutDir 为空'
}
if (-not (Test-Path -LiteralPath $OutDir)) {
    New-Item -ItemType Directory -Force -Path $OutDir | Out-Null
}

if ([string]::IsNullOrWhiteSpace($KeyStore)) {
    $KeyStore = Join-Path $PSScriptRoot 'android\flyscreen-sideload.keystore'
}

$plain = Join-Path $OutDir "$PackageId.apk"
$signed = Join-Path $OutDir "$PackageId-Signed.apk"
$stable = Join-Path $OutDir 'FlyScreen.apk'
$idsig = Join-Path $OutDir "$PackageId-Signed.apk.idsig"

$roots = @(Get-SearchRoots)
$apks = @(Get-ApkFiles -Roots $roots)

# 根目录 Signed 已可安装：铺到稳定文件名后结束
if ((Test-Path -LiteralPath $signed) -and (Test-ApkInstallable $signed)) {
    Publish-SignedCopies -SignedPath $signed
    Complete-Ensure -Code 0 -Message "Ensure-MauiSignedApk: Signed 已有效 → $signed"
}

# 任意位置已有 v2/v3 可安装包：拷到输出根
$ready = $apks |
    Where-Object { Test-ApkInstallable $_.FullName } |
    Sort-Object @{ Expression = { if ($_.Name -match 'Signed') { 0 } elseif ($_.Name -eq 'FlyScreen.apk') { 1 } else { 2 } } }, LastWriteTime -Descending |
    Select-Object -First 1
if ($ready) {
    Publish-SignedCopies -SignedPath $ready.FullName
    Complete-Ensure -Code 0 -Message "Ensure-MauiSignedApk: 已采用可安装 APK → $($ready.FullName)"
}

# 没有可安装包：用未签名/无效包重签。优先根目录 plain，否则取最大的 apk。
$source = $null
if (Test-Path -LiteralPath $plain) { $source = $plain }
elseif (Test-Path -LiteralPath $signed) { $source = $signed }
elseif ($apks.Count -gt 0) {
    $source = ($apks | Sort-Object Length -Descending | Select-Object -First 1).FullName
}

if (-not $source) {
    Complete-Ensure -Code 1 -Message "Ensure-MauiSignedApk: 尚未找到 APK（$OutDir）"
}

Copy-Item -LiteralPath $source -Destination $signed -Force
if (Test-Path -LiteralPath $idsig) { Remove-Item -LiteralPath $idsig -Force }
if (-not (Invoke-SignApk -ApkPath $signed -Store $KeyStore -StorePass $KeyStorePass -Alias $KeyAlias -Pass $KeyPass)) {
    if (Test-Path -LiteralPath $signed) { Remove-Item -LiteralPath $signed -Force -ErrorAction SilentlyContinue }
    Complete-Ensure -Code 1 -Message 'Ensure-MauiSignedApk: 重新签名失败；未签名 APK 安装会报 packageInfo is null'
}

if (-not (Test-ApkInstallable $signed)) {
    Complete-Ensure -Code 1 -Message 'Ensure-MauiSignedApk: 签名后仍无法通过安装校验'
}

Publish-SignedCopies -SignedPath $signed
Complete-Ensure -Code 0 -Message "Ensure-MauiSignedApk: 可安装 APK → $signed"
