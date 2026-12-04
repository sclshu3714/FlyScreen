# 清除 FlyScreen.Ui 的 VS / EnC 缓存（须先完全退出 Visual Studio）
$ErrorActionPreference = "Stop"

$devenv = Get-Process devenv -ErrorAction SilentlyContinue
if ($devenv) {
    Write-Host "请先关闭 Visual Studio（检测到 devenv 仍在运行），然后重新执行本脚本。" -ForegroundColor Yellow
    exit 1
}

$targets = @(
    Join-Path $PSScriptRoot ".vs",
    Join-Path $PSScriptRoot "samples\FlyScreen.Ui.Gallery\bin",
    Join-Path $PSScriptRoot "samples\FlyScreen.Ui.Gallery\obj"
)

foreach ($t in $targets) {
    if (Test-Path $t) {
        Remove-Item $t -Recurse -Force
        Write-Host "已删除 $t"
    }
}

dotnet build (Join-Path $PSScriptRoot "samples\FlyScreen.Ui.Gallery\FlyScreen.Ui.Gallery.csproj") -c Debug --nologo
Write-Host "完成。请重新打开 FlyScreen.Ui.sln 再 F5。" -ForegroundColor Green
