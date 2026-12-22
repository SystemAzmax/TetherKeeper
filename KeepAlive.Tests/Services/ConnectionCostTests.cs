using System.Globalization;
using KeepAlive.Core.Models;

namespace KeepAlive.Tests.Services;

public sealed class ConnectionCostTests
{
    [Fact]
    public void Warnings_None_WhenNothingIsFlagged()
    {
        var cost = new ConnectionCost("iPhone", IsMetered: true, ApproachingDataLimit: false, OverDataLimit: false, Roaming: false);

        Assert.Equal(ConnectionCostWarnings.None, cost.Warnings);
        Assert.False(cost.IsOverDataLimit);
    }

    [Fact]
    public void Warnings_OverDataLimit_ExcludesApproaching()
    {
        var cost = new ConnectionCost("iPhone", true, ApproachingDataLimit: true, OverDataLimit: true, Roaming: true);

        Assert.Equal(ConnectionCostWarnings.OverDataLimit | ConnectionCostWarnings.Roaming, cost.Warnings);
    }

    [Fact]
    public void Warnings_Approaching_WhenOnlyApproachingIsFlagged()
    {
        var cost = new ConnectionCost("iPhone", true, ApproachingDataLimit: true, OverDataLimit: false, Roaming: false);

        Assert.Equal(ConnectionCostWarnings.ApproachingDataLimit, cost.Warnings);
    }

    [Theory]
    [InlineData(1000L, 1000L, true)]
    [InlineData(1000L, 1200L, true)]
    [InlineData(1000L, 999L, false)]
    [InlineData(0L, 10L, false)]
    [InlineData(null, 10L, false)]
    [InlineData(1000L, null, false)]
    public void IsOverDataLimit_UsesPlanUsage_WhenNotFlagged(long? limit, long? used, bool expected)
    {
        var cost = new ConnectionCost("iPhone", true, false, false, false, limit, used);

        Assert.Equal(expected, cost.IsOverDataLimit);
        Assert.Equal(expected, cost.Warnings.HasFlag(ConnectionCostWarnings.OverDataLimit));
    }

    [Fact]
    public void Describe_NotMetered()
    {
        var cost = new ConnectionCost("イーサネット", false, false, false, false);

        Assert.Equal("接続「イーサネット」: 従量制課金ではない", cost.Describe());
    }

    [Fact]
    public void Describe_UnknownCostType_IsNotShownAsNotMetered()
    {
        // Windows が課金の種類を知らないときは、「従量制課金ではない」と出さない
        var cost = new ConnectionCost("iPhone", IsMetered: null, false, false, Roaming: true);

        Assert.Equal("接続「iPhone」: 課金の種類は不明・ローミング中", DescribeInJapan(cost));
    }

    [Fact]
    public void Describe_ListsStatesAndPlanUsage()
    {
        var cost = new ConnectionCost("iPhone", true, ApproachingDataLimit: true, OverDataLimit: false, Roaming: true, 1000, 900);

        Assert.Equal("接続「iPhone」: 従量制課金・データの上限に近い・ローミング中（Windows のデータ使用量: 900 / 1,000 MB）", DescribeInJapan(cost));
    }

    [Fact]
    public void Describe_ShowsLimitOnly_WhenUsageIsUnknown()
    {
        var cost = new ConnectionCost("iPhone", true, false, OverDataLimit: true, false, 2000, null);

        Assert.Equal("接続「iPhone」: 従量制課金・データの上限を超えている（Windows のデータの上限: 2,000 MB）", DescribeInJapan(cost));
    }

    [Theory]
    [InlineData(ConnectionCostWarnings.ApproachingDataLimit, false, "データの上限に近づいています", "Windows によると、「iPhone」の通信量がデータの上限に近づいています。")]
    [InlineData(ConnectionCostWarnings.OverDataLimit, false, "データの上限を超えました", "Windows によると、「iPhone」の通信量がデータの上限を超えました。")]
    [InlineData(ConnectionCostWarnings.OverDataLimit, true, "データの上限を超えました", "Windows によると、「iPhone」の通信量がデータの上限を超えたため、キープアライブを停止しました。")]
    [InlineData(ConnectionCostWarnings.Roaming, false, "ローミング中です", "「iPhone」はローミング中です。通信に追加の料金がかかることがあります。")]
    public void Alert_TitleAndMessage(ConnectionCostWarnings kind, bool stopped, string title, string message)
    {
        var alert = new ConnectionCostAlert(kind, "iPhone", stopped);

        Assert.Equal(title, alert.Title);
        Assert.Equal(message, alert.Message);
    }

    /// <summary>数値の書式 (桁区切り) が PC の地域の設定に左右されないよう、日本の書式で説明を作る。</summary>
    private static string DescribeInJapan(ConnectionCost cost)
    {
        var previous = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("ja-JP");
        try
        {
            return cost.Describe();
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }
}
