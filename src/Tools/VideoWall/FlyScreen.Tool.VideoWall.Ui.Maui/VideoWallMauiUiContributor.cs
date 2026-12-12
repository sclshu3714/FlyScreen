using FlyScreen.Helpers.Localization;
using FlyScreen.Services.Tools;
using FlyScreen.ToolSdk;

namespace FlyScreen.Tool.VideoWall.Ui.Maui;

public sealed class VideoWallMauiUiContributor : IToolUiContributor
{
    public void Register(IToolUiHost ui, IToolUiContext context)
    {
        ui.RegisterWorkspaceFactory(ToolIds.VideoWall, () =>
        {
            var panel = new VideoWallPanel();
            if (context.ReportStatus != null)
                panel.StatusReporter = context.ReportStatus;
            if (context.ApplyWindowTheme != null)
                panel.WindowThemeApplier = p => context.ApplyWindowTheme?.Invoke(p);
            return panel;
        });
    }
}