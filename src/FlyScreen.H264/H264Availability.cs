namespace FlyScreen.H264;

/// <summary>各端 H.264 能力探测：OpenH264 软编解码，或 macOS VideoToolbox。</summary>
public static class H264Availability
{
    public static bool CanEncode
        => SoftH264Encoder.IsSupported || VtH264Encoder.IsSupported;

    public static bool CanDecode
        => SoftH264Decoder.IsSupported || VtH264Decoder.IsSupported;

    public static bool PreferVideoToolboxEncode
        => OperatingSystem.IsMacOS() && VtH264Encoder.IsSupported;

    public static bool PreferVideoToolboxDecode
        => OperatingSystem.IsMacOS() && VtH264Decoder.IsSupported;
}
