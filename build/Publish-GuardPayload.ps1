# 发布玄鸟·守护运行目录：同一套自包含文件，三个宿主分别带不同文件说明。
# 任务管理器名称取自 exe 的 FileDescription，不能在运行时改同一份文件。
param(
    [Parameter(Mandatory = $true)][string]$Project,
    [Parameter(Mandatory = $true)][string]$Configuration,
    [Parameter(Mandatory = $true)][string]$Tfm,
    [Parameter(Mandatory = $true)][string]$Rid,
    [Parameter(Mandatory = $true)][string]$OutDir,
    [string]$Icon = ""
)

$ErrorActionPreference = "Stop"
$OutDir = $OutDir.TrimEnd('\', '/')
if (-not [string]::IsNullOrWhiteSpace($Icon)) {
    $Icon = $Icon.TrimEnd('\', '/')
}

function Publish-GuardRole {
    param(
        [string]$AssemblyName,
        [string]$Title,
        [string]$Description,
        [switch]$NoRestore
    )

    $roleOut = Join-Path $OutDir ("_role-" + $AssemblyName)
    if (Test-Path $roleOut) { Remove-Item $roleOut -Recurse -Force }
    New-Item -ItemType Directory -Path $roleOut | Out-Null

    $publishArgs = @(
        "publish", $Project,
        "-c", $Configuration,
        "-f", $Tfm,
        "-r", $Rid,
        "--self-contained", "true",
        "-p:PublishSingleFile=false",
        "-p:FlyScreenSkipGuard=true",
        "-p:FlyScreenGuardAssemblyName=$AssemblyName",
        "-p:FlyScreenGuardTitle=$Title",
        "-p:FlyScreenGuardDescription=$Description",
        "-o", $roleOut
    )
    if ($NoRestore) { $publishArgs += "--no-restore" }
    if (-not [string]::IsNullOrWhiteSpace($Icon)) {
        $publishArgs += "-p:FlyScreenGuardBmpIcon=$Icon"
    }

    & dotnet @publishArgs
    if ($LASTEXITCODE -ne 0) {
        throw "发布 $AssemblyName 失败，exit=$LASTEXITCODE"
    }

    $roleFiles = @(
        ($AssemblyName + ".exe"),
        ($AssemblyName + ".dll"),
        ($AssemblyName + ".deps.json"),
        ($AssemblyName + ".runtimeconfig.json"),
        ($AssemblyName + ".pdb")
    )
    foreach ($name in $roleFiles) {
        $src = Join-Path $roleOut $name
        if (Test-Path $src) {
            Copy-Item $src (Join-Path $OutDir $name) -Force
        }
    }

    $exe = Join-Path $OutDir ($AssemblyName + ".exe")
    $dll = Join-Path $OutDir ($AssemblyName + ".dll")
    if (-not (Test-Path $exe) -or -not (Test-Path $dll)) {
        throw "发布 $AssemblyName 后缺少宿主文件"
    }
}

if (-not (Test-Path $OutDir)) {
    New-Item -ItemType Directory -Path $OutDir | Out-Null
}
Get-ChildItem $OutDir -Force | Where-Object { $_.Name -ne "guard.bmp.ico" } | Remove-Item -Recurse -Force

Publish-GuardRole -AssemblyName "FlyScreen.Guard" -Title "玄鸟·守护" -Description "玄鸟·守护：保活、登录前拉起、主程序异常退出拉起。"
# 首个角色目录带完整自包含运行时，合并进最终输出
$firstRole = Join-Path $OutDir "_role-FlyScreen.Guard"
Get-ChildItem $firstRole -File | ForEach-Object {
    Copy-Item $_.FullName (Join-Path $OutDir $_.Name) -Force
}
Publish-GuardRole -AssemblyName "FlyScreen.Guard.Agent" -Title "玄鸟·锁屏输入" -Description "玄鸟·锁屏输入：锁屏、登录界面与 UAC 下的抓屏和键鼠协助。" -NoRestore
Publish-GuardRole -AssemblyName "FlyScreen.Guard.Topology" -Title "玄鸟·拓扑收拢" -Description "玄鸟·拓扑收拢：主程序异常退出时收回扩展屏拓扑。" -NoRestore
Get-ChildItem $OutDir -Directory | Where-Object { $_.Name -like "_role-*" } | Remove-Item -Recurse -Force

$bin = Join-Path $OutDir "FlyScreen.Guard.bin"
if (Test-Path $bin) { Remove-Item $bin -Force }

Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip = [System.IO.Compression.ZipFile]::Open($bin, [System.IO.Compression.ZipArchiveMode]::Create)
try {
    Get-ChildItem $OutDir -File | Where-Object {
        $_.Extension -ne ".pdb" -and $_.Name -ne "FlyScreen.Guard.bin"
    } | ForEach-Object {
        [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile(
            $zip, $_.FullName, $_.Name,
            [System.IO.Compression.CompressionLevel]::Optimal) | Out-Null
    }
}
finally {
    $zip.Dispose()
}

if (-not (Test-Path $bin)) {
    throw "未生成 FlyScreen.Guard.bin"
}
