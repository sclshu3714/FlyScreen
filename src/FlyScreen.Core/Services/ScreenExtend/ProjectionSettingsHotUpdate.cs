using FlyScreen.Services.Messaging;
using FlyScreen.Services.Network;

namespace FlyScreen.Services.ScreenExtend;

/// <summary>把 SettingsUpdate 合并进本机 <see cref="ProjectionDisplayChoice"/>。</summary>
public static class ProjectionSettingsHotUpdate
{
    public static void ApplyToChoice(ProjectionDisplayChoice choice, ScreenExtendSettingsUpdatePayload update)
    {
        ArgumentNullException.ThrowIfNull(choice);
        ArgumentNullException.ThrowIfNull(update);
        var flags = (ScreenExtendSettingsFlags)update.Flags;

        if ((flags & ScreenExtendSettingsFlags.Size) != 0)
        {
            if (update.PreferredWidth > 0) choice.Width = update.PreferredWidth;
            if (update.PreferredHeight > 0) choice.Height = update.PreferredHeight;
            choice.Source = ProjectionDisplaySource.Custom;
        }

        if ((flags & ScreenExtendSettingsFlags.Fps) != 0 && update.Fps > 0)
            choice.Fps = ProjectionDisplayPresets.ClampFps(update.Fps);

        if ((flags & ScreenExtendSettingsFlags.JpegQuality) != 0)
            choice.JpegQuality = ProjectionDisplayPresets.ClampJpegQuality(update.JpegQuality);

        if ((flags & ScreenExtendSettingsFlags.CropBlackBars) != 0)
            choice.CropBlackBars = update.CropBlackBars;
    }

    public static AppMessageItem ToInboxItem(string peer, ScreenExtendFeatureRequestPayload req)
    {
        var featureName = req.Feature == ScreenExtendFeatureKind.AudioSync ? "同步声音" : "远程控制";
        var body = string.IsNullOrWhiteSpace(req.Message)
            ? $"{peer} 申请开启{featureName}"
            : req.Message;
        return new AppMessageItem
        {
            Kind = AppMessageKind.ProjectionFeatureRequest,
            Title = "投影申请",
            Body = body,
            Peer = peer,
            SessionId = req.SessionId,
            RequestId = req.RequestId,
            Feature = req.Feature
        };
    }
}
