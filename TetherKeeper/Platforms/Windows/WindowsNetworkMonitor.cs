using KeepAlive.Core.Interfaces;
using KeepAlive.Core.Models;
using Windows.Networking.Connectivity;
using ConnectionCost = KeepAlive.Core.Models.ConnectionCost;

namespace TetherKeeper.WinUI;

/// <summary>
/// WinRT の <see cref="NetworkInformation"/> で、接続中のネットワークを取得する。
/// </summary>
/// <remarks>
/// <para>
/// 名前には接続プロファイルの名前 (<see cref="ConnectionProfile.ProfileName"/>) を使う。
/// Wi-Fi ではネットワーク名 (SSID)、それ以外 (有線 LAN、USB や Bluetooth のテザリング) では、
/// Windows の「ネットワークとインターネット」に表示される名前になる。
/// </para>
/// <para>
/// Windows 11 24H2 から、Wi-Fi の SSID を返す WLAN API (WlanQueryInterface など) や Windows.Devices.WiFi は、
/// 位置情報の許可が無いと使えなくなった。接続プロファイルの名前は、その制限の対象外のため、許可を求めずに使える。
/// </para>
/// </remarks>
internal sealed class WindowsNetworkMonitor : INetworkMonitor, IDisposable
{
    public WindowsNetworkMonitor()
    {
        // NetworkStatusChanged だけでは取りこぼすことがあるため、IP アドレスの変化も見る
        NetworkInformation.NetworkStatusChanged += OnNetworkStatusChanged;
        System.Net.NetworkInformation.NetworkChange.NetworkAddressChanged += OnNetworkAddressChanged;
    }

    public bool IsSupported => true;

    public event EventHandler? NetworksChanged;

    public IReadOnlyList<ConnectedNetwork> GetConnectedNetworks()
    {
        var networks = new List<ConnectedNetwork>();
        foreach (var profile in NetworkInformation.GetConnectionProfiles())
        {
            // 一覧には過去に接続したネットワークも含まれるため、今つながっているものだけにする
            if (string.IsNullOrEmpty(profile.ProfileName)
                || profile.GetNetworkConnectivityLevel() == NetworkConnectivityLevel.None
                || networks.Exists(n => n.Name == profile.ProfileName))
                continue;

            var kind = profile.IsWlanConnectionProfile ? NetworkKind.WiFi
                : profile.IsWwanConnectionProfile ? NetworkKind.Mobile
                : NetworkKind.Other;
            networks.Add(new ConnectedNetwork(profile.ProfileName, kind));
        }

        return networks;
    }

    /// <summary>
    /// Windows がインターネットに使っている接続の課金の状態。
    /// データの上限と使った量 (<see cref="ConnectionProfile.GetDataPlanStatus"/>) は、Windows が知らない接続では返らない。
    /// </summary>
    public ConnectionCost? GetInternetConnectionCost()
    {
        var profile = NetworkInformation.GetInternetConnectionProfile();
        if (profile is null)
            return null;

        var cost = profile.GetConnectionCost();
        DataPlanStatus? plan = null;
        try
        {
            plan = profile.GetDataPlanStatus();
        }
        catch (Exception ex)
        {
            // 上限と使った量は補足の情報のため、取れなくても課金の状態は返す
            System.Diagnostics.Debug.WriteLine($"WindowsNetworkMonitor: データプランの状態を取得できませんでした: {ex}");
        }

        return new ConnectionCost(
            string.IsNullOrEmpty(profile.ProfileName) ? "-" : profile.ProfileName,
            IsMetered: cost.NetworkCostType switch
            {
                NetworkCostType.Fixed or NetworkCostType.Variable => true,
                NetworkCostType.Unrestricted => false,
                _ => null,   // Unknown: Windows が課金の種類を知らない
            },
            cost.ApproachingDataLimit,
            cost.OverDataLimit,
            cost.Roaming,
            plan?.DataLimitInMegabytes,
            plan?.DataPlanUsage is { } usage ? (long)Math.Min(usage.MegabytesUsed, long.MaxValue) : null);
    }

    public void Dispose()
    {
        NetworkInformation.NetworkStatusChanged -= OnNetworkStatusChanged;
        System.Net.NetworkInformation.NetworkChange.NetworkAddressChanged -= OnNetworkAddressChanged;
    }

    private void OnNetworkStatusChanged(object sender) => RaiseNetworksChanged();

    private void OnNetworkAddressChanged(object? sender, EventArgs e) => RaiseNetworksChanged();

    private void RaiseNetworksChanged()
    {
        try
        {
            NetworksChanged?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex)
        {
            // OS からのコールバックで例外を外に出すと、アプリが落ちることがある
            System.Diagnostics.Debug.WriteLine($"WindowsNetworkMonitor: {ex}");
        }
    }
}
