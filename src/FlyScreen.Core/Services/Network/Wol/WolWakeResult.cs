namespace FlyScreen.Services.Network.Wol;

/// <summary>唤醒动作的统一结果：谁能发、发了几个包、为什么失败，都在这一个记录里。</summary>
public sealed record WolWakeResult(bool Ok, string Message, int Sent = 0)
{
    public static WolWakeResult Fail(string message) => new(false, message);

    public static WolWakeResult Success(string message, int sent) => new(true, message, sent);
}
