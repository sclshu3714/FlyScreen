namespace FlyScreen.Linux.ScreenExtend;

/// <summary>Linux 采集区域（根窗口坐标，像素）。</summary>
public readonly record struct LinuxDisplayRect(
    int X, int Y, int Width, int Height, bool IsPrimary, string Name)
{
    public int Right => X + Width;
    public int Bottom => Y + Height;
}
