namespace FlyScreen.Relay.Models;

/// <summary>批量操作的 ID 列表请求体（rooms / devices / sessions / signals 共用）。</summary>
public sealed record BatchIdsBody(string[]? Ids);