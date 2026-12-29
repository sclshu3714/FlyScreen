using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using FlyScreen.Ui.Controls;
using FlyScreen.Uninstaller.Services;
using Microsoft.Win32;

using TextBlock = FlyScreen.Ui.Controls.TextBlock;

namespace FlyScreen.Uninstaller;

public partial class ModifyWindow : FlyWindow
{
    private readonly UninstallContext _ctx;
    private readonly ModifyUpdateService _updater = new();
    private bool _busy;
    private ModifyUpdateService.CheckResult? _pending;

    public ModifyWindow(UninstallContext ctx)
    {
        InitializeComponent();
        _ctx = ctx;
        var version = string.IsNullOrWhiteSpace(_ctx.Version) ? "" : $"  v{_ctx.Version}";
        Title = $"修改 {_ctx.ProductName}{version}";
        PathText.Text = string.IsNullOrWhiteSpace(_ctx.InstallDir) ? "—" : _ctx.InstallDir;
    }

    private void SetStatus(string text, string brushKey)
    {
        StatusText.Text = text;
        StatusText.SetResourceReference(TextBlock.ForegroundProperty, brushKey);
    }

    private void Close_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        Close();
    }

    private async void ChangePath_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        CardChangePath.IsChecked = true;

        var dlg = new OpenFolderDialog
        {
            Title = "选择新的安装目录",
            Multiselect = false
        };
        if (Directory.Exists(_ctx.InstallDir))
            dlg.InitialDirectory = _ctx.InstallDir;

        if (dlg.ShowDialog(this) != true)
            return;

        var dest = dlg.FolderName?.Trim();
        if (string.IsNullOrWhiteSpace(dest))
            return;

        try
        {
            dest = Path.GetFullPath(dest).TrimEnd('\\', '/');
        }
        catch (Exception ex)
        {
            SetStatus("无效目录：" + ex.Message, "DangerBrush");
            return;
        }

        if (string.Equals(
                dest,
                Path.GetFullPath(_ctx.InstallDir).TrimEnd('\\', '/'),
                StringComparison.OrdinalIgnoreCase))
        {
            SetStatus("所选目录与当前安装位置相同。", "TextSecondaryBrush");
            return;
        }

        if (Directory.Exists(dest)
            && Directory.EnumerateFileSystemEntries(dest).Any())
        {
            if (!UninstallPrompt.Confirm(this,
                    $"目标目录非空：\n{dest}\n\n将复制并覆盖同名文件，是否继续？",
                    "更改安装路径"))
                return;
        }
        else
        {
            if (!UninstallPrompt.Confirm(this,
                    $"将把 {_ctx.ProductName} 从：\n{_ctx.InstallDir}\n\n迁移到：\n{dest}\n\n" +
                    "会更新「应用和功能」卸载信息、桌面/开始菜单快捷方式及任务栏钉住项。\n" +
                    "个人配置（%AppData%）不会移动。是否继续？",
                    "更改安装路径"))
                return;
        }

        SetBusy(true);
        UpdateProgress.Visibility = Visibility.Visible;
        UpdateProgress.Value = 0;
        SetStatus("正在迁移…", "TextSecondaryBrush");

        try
        {
            var progress = new Progress<ProgressReport>(r =>
            {
                UpdateProgress.Value = r.Percent;
                StatusText.Text = string.IsNullOrWhiteSpace(r.Message)
                    ? $"{r.Percent:0}%"
                    : $"{r.Message}  {r.Percent:0}%";
            });

            await ModifyService.MigrateInstallAsync(_ctx, dest, progress).ConfigureAwait(true);

            PathText.Text = _ctx.InstallDir;
            SetStatus("已迁移到新目录，相关路径已更新。", "AccentBrush");
            UpdateProgress.Value = 100;
        }
        catch (Exception ex)
        {
            SetStatus("迁移失败：" + ex.Message, "DangerBrush");
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async void Update_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        CardUpdate.IsChecked = true;

        if (_pending is not { UpdateAvailable: true })
        {
            SetBusy(true);
            SetStatus("正在检查更新…", "TextSecondaryBrush");
            try
            {
                var result = await Task.Run(() => _updater.Check(_ctx)).ConfigureAwait(true);
                _pending = result.UpdateAvailable ? result : null;
                SetStatus(result.Message, result.Success ? "AccentBrush" : "DangerBrush");
                UpdateCardTitle.Text = result.UpdateAvailable
                    ? $"更新到 v{result.RemoteVersion}"
                    : "检查并更新";
            }
            finally
            {
                SetBusy(false);
            }

            return;
        }

        var check = _pending;
        if (!UninstallPrompt.Confirm(this,
                $"将下载并安装 {check.RemoteVersion}。\n\n{check.AssetName}\n\n安装程序启动后本窗口会关闭。是否继续？",
                "更新"))
            return;

        SetBusy(true);
        UpdateProgress.Visibility = Visibility.Visible;
        UpdateProgress.Value = 0;
        try
        {
            var progress = new Progress<double>(p =>
            {
                UpdateProgress.Value = p;
                StatusText.Text = $"正在下载更新… {p:0}%";
            });
            var path = await _updater.DownloadAsync(check.DownloadUrl!, check.AssetName!, progress, CancellationToken.None)
                .ConfigureAwait(true);
            StatusText.Text = "正在启动安装程序…";
            ModifyUpdateService.LaunchSetup(path);
            Close();
        }
        catch (Exception ex)
        {
            SetStatus("更新失败：" + ex.Message, "DangerBrush");
            SetBusy(false);
        }
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        CardChangePath.IsEnabled = !busy;
        CardRepairShortcut.IsEnabled = !busy;
        CardRepairRegistry.IsEnabled = !busy;
        CardUpdate.IsEnabled = !busy;
        OpenFolderButton.IsEnabled = !busy;
        UninstallButton.IsEnabled = !busy;
        CloseButton.IsEnabled = !busy;
    }

    private void RepairShortcuts_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        CardRepairShortcut.IsChecked = true;
        try
        {
            var exe = ResolveExe();
            if (exe == null)
            {
                SetStatus("未找到主程序，无法创建快捷方式。", "DangerBrush");
                return;
            }

            var workDir = Path.GetDirectoryName(exe) ?? _ctx.InstallDir;
            ModifyService.RepairShortcuts(_ctx.ProductName, exe, workDir);
            SetStatus("已修复桌面与开始菜单快捷方式。", "AccentBrush");
        }
        catch (Exception ex)
        {
            SetStatus("修复快捷方式失败：" + ex.Message, "DangerBrush");
        }
    }

    private void RepairRegistry_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        CardRepairRegistry.IsChecked = true;
        try
        {
            var exe = ResolveExe();
            ModifyService.RepairUninstallRegistry(_ctx, exe);
            SetStatus("已刷新「应用和功能」中的卸载/修改信息。", "AccentBrush");
        }
        catch (Exception ex)
        {
            SetStatus("修复卸载信息失败：" + ex.Message, "DangerBrush");
        }
    }

    private void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (!Directory.Exists(_ctx.InstallDir))
            {
                SetStatus("安装目录不存在。", "DangerBrush");
                return;
            }

            Process.Start(new ProcessStartInfo
            {
                FileName = _ctx.InstallDir,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            SetStatus("无法打开目录：" + ex.Message, "DangerBrush");
        }
    }

    private void Uninstall_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        var win = new MainWindow(_ctx, silent: false);
        win.Show();
        Close();
    }

    private string? ResolveExe()
    {
        if (string.IsNullOrWhiteSpace(_ctx.InstallDir) || !Directory.Exists(_ctx.InstallDir))
            return null;

        var preferred = Path.Combine(_ctx.InstallDir, _ctx.ExeName);
        if (File.Exists(preferred)) return preferred;

        try
        {
            return Directory.EnumerateFiles(_ctx.InstallDir, "*.exe", SearchOption.TopDirectoryOnly)
                .FirstOrDefault(f =>
                {
                    var n = Path.GetFileNameWithoutExtension(f);
                    return n.Equals("FlyScreen", StringComparison.OrdinalIgnoreCase)
                           || n.Contains("FlyScreen", StringComparison.OrdinalIgnoreCase);
                });
        }
        catch
        {
            return null;
        }
    }
}
