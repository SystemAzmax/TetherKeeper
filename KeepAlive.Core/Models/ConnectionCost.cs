namespace KeepAlive.Core.Models;

/// <summary>接続の課金の状態のうち、利用者に知らせるもの。</summary>
[Flags]
public enum ConnectionCostWarnings
{
    None = 0,

    /// <summary>データの上限に近い。</summary>
    ApproachingDataLimit = 1,

    /// <summary>データの上限を超えている。</summary>
    OverDataLimit = 2,

    /// <summary>ローミング中。</summary>
    Roaming = 4,
}

/// <summary>
/// Windows がインターネットに使っている接続の、課金の状態 (Windows が接続について持っている情報)。
/// </summary>
/// <param name="NetworkName">接続のネットワークの名前。</param>
/// <param name="IsMetered">従量制課金の接続か (データの量に上限や料金がある接続)。Windows が課金の種類を知らなければ null。</param>
/// <param name="ApproachingDataLimit">Windows が、データの上限に近いと判断しているか。</param>
/// <param name="OverDataLimit">Windows が、データの上限を超えたと判断しているか。</param>
/// <param name="Roaming">ローミング中か。</param>
/// <param name="DataLimitMegabytes">Windows が知っているデータの上限 (MB)。分からなければ null。</param>
/// <param name="MegabytesUsed">上限に対して使った量 (MB)。分からなければ null。</param>
public sealed record ConnectionCost(
    string NetworkName,
    bool? IsMetered,
    bool ApproachingDataLimit,
    bool OverDataLimit,
    bool Roaming,
    long? DataLimitMegabytes = null,
    long? MegabytesUsed = null)
{
    /// <summary>
    /// データの上限を超えているか。Windows の判断のほか、使った量が上限に達している場合も超えているとみなす
    /// (使った量と上限だけが分かり、判断の印が付かない場合に備えるため)。
    /// </summary>
    public bool IsOverDataLimit =>
        OverDataLimit || (DataLimitMegabytes is > 0 and var limit && MegabytesUsed is { } used && used >= limit);

    /// <summary>利用者に知らせる状態。上限を超えているときは「上限に近い」を含めない。</summary>
    public ConnectionCostWarnings Warnings =>
        (IsOverDataLimit ? ConnectionCostWarnings.OverDataLimit
            : ApproachingDataLimit ? ConnectionCostWarnings.ApproachingDataLimit
            : ConnectionCostWarnings.None)
        | (Roaming ? ConnectionCostWarnings.Roaming : ConnectionCostWarnings.None);

    /// <summary>
    /// 画面に出す説明 (例: 接続「iPhone」: 従量制課金・データの上限に近い（Windows のデータ使用量: 900 / 1,000 MB）)。
    /// </summary>
    public string Describe()
    {
        var states = new List<string>
        {
            IsMetered switch
            {
                true => CoreStrings.Cost_Metered,
                false => CoreStrings.Cost_NotMetered,
                // 分からないのに「従量制課金ではない」と出すと、上限が無いと思い込むおそれがあるため、分けて出す
                null => CoreStrings.Cost_MeteredUnknown,
            },
        };
        if (Warnings.HasFlag(ConnectionCostWarnings.OverDataLimit))
            states.Add(CoreStrings.Cost_OverDataLimit);
        if (Warnings.HasFlag(ConnectionCostWarnings.ApproachingDataLimit))
            states.Add(CoreStrings.Cost_ApproachingDataLimit);
        if (Roaming)
            states.Add(CoreStrings.Cost_Roaming);

        var plan = (DataLimitMegabytes, MegabytesUsed) switch
        {
            ( > 0 and var limit, { } used) => Text.Format(CoreStrings.Cost_PlanUsage, used, limit),
            ( > 0 and var limit, null) => Text.Format(CoreStrings.Cost_PlanLimit, limit),
            _ => string.Empty,
        };

        return Text.Format(CoreStrings.Cost_Summary, NetworkName, string.Join(CoreStrings.Cost_Separator, states), plan);
    }
}

/// <summary>利用者に知らせる、接続の課金の状態の変化。</summary>
/// <param name="Kind">知らせる状態 (1 つだけ)。</param>
/// <param name="NetworkName">接続のネットワークの名前。</param>
/// <param name="Stopped">上限を超えたため、キープアライブを停止したか。</param>
public sealed record ConnectionCostAlert(ConnectionCostWarnings Kind, string NetworkName, bool Stopped)
{
    /// <summary>通知のタイトル。</summary>
    public string Title => Kind switch
    {
        ConnectionCostWarnings.OverDataLimit => CoreStrings.CostAlert_OverTitle,
        ConnectionCostWarnings.ApproachingDataLimit => CoreStrings.CostAlert_ApproachingTitle,
        _ => CoreStrings.CostAlert_RoamingTitle,
    };

    /// <summary>通知の本文。</summary>
    public string Message => Kind switch
    {
        ConnectionCostWarnings.OverDataLimit when Stopped => Text.Format(CoreStrings.CostAlert_OverStoppedMessage, NetworkName),
        ConnectionCostWarnings.OverDataLimit => Text.Format(CoreStrings.CostAlert_OverMessage, NetworkName),
        ConnectionCostWarnings.ApproachingDataLimit => Text.Format(CoreStrings.CostAlert_ApproachingMessage, NetworkName),
        _ => Text.Format(CoreStrings.CostAlert_RoamingMessage, NetworkName),
    };
}
