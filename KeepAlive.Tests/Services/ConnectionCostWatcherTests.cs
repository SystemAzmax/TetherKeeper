using KeepAlive.Core.Configuration;
using KeepAlive.Core.Models;
using KeepAlive.Core.Services;
using Microsoft.Extensions.Time.Testing;

namespace KeepAlive.Tests.Services;

public sealed class ConnectionCostWatcherTests : IDisposable
{
    private const string Tethering = "iPhone";
    private static readonly TimeSpan Delay = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan CheckInterval = TimeSpan.FromMinutes(1);

    private static readonly ConnectionCost Metered = new(Tethering, IsMetered: true, false, false, false);
    private static readonly ConnectionCost Roaming = Metered with { Roaming = true };
    private static readonly ConnectionCost Approaching = Metered with { ApproachingDataLimit = true };
    private static readonly ConnectionCost Over = Metered with { OverDataLimit = true };

    private readonly FakeTimeProvider _time = new();
    private readonly FakeNetworkMonitor _monitor = new();
    private readonly FakeKeepAliveWorker _worker = new();
    private readonly InMemorySettingsStore _store = new();
    private readonly LogService _log;
    private readonly SettingsService _settings;
    private readonly ConnectionCostWatcher _watcher;
    private readonly List<ConnectionCostAlert> _alerts = [];
    private int _changedCount;

    public ConnectionCostWatcherTests()
    {
        _log = TestHelpers.CreateLogService(_time);
        _store.Stored = new AppSettings();
        _settings = new SettingsService(_store, _log);
        _settings.LoadAsync().GetAwaiter().GetResult();
        _watcher = new ConnectionCostWatcher(
            _monitor, _worker, _settings, _log, _time,
            new KeepAliveOptions { NetworkChangeDelay = Delay, ConnectionCostCheckInterval = CheckInterval });
        _watcher.AlertRaised += (_, alert) => { lock (_alerts) _alerts.Add(alert); };
        _watcher.Changed += (_, _) => Interlocked.Increment(ref _changedCount);
    }

    public void Dispose() => _watcher.Dispose();

    private ConnectionCostAlert[] Alerts
    {
        get { lock (_alerts) return [.. _alerts]; }
    }

    /// <summary>課金の状態を変え、取り直すまでの待ち時間を進める。</summary>
    private void ChangeCost(ConnectionCost? cost)
    {
        _monitor.SetCost(cost);
        _time.Advance(Delay);
    }

    [Fact]
    public async Task Activate_GetsCurrentCost()
    {
        _monitor.SetCost(Metered, notify: false);

        await _watcher.ActivateAsync();

        Assert.Equal(Metered, _watcher.Current);
        Assert.Equal(1, Volatile.Read(ref _changedCount));
    }

    [Fact]
    public async Task BeforeActivate_IgnoresChanges()
    {
        ChangeCost(Roaming);
        _worker.Start();
        await Task.Delay(50);

        Assert.Null(_watcher.Current);
        Assert.Empty(Alerts);
    }

    [Fact]
    public async Task NetworkChange_UpdatesCurrentAfterDelay()
    {
        await _watcher.ActivateAsync();

        _monitor.SetCost(Metered);
        Assert.Null(_watcher.Current);

        _time.Advance(Delay);
        await TestHelpers.WaitUntilAsync(() => _watcher.Current == Metered);
    }

    [Fact]
    public async Task PeriodicCheck_UpdatesCurrent_WithoutNotification()
    {
        await _watcher.ActivateAsync();
        _monitor.SetCost(Metered, notify: false);

        _time.Advance(CheckInterval);

        await TestHelpers.WaitUntilAsync(() => _watcher.Current == Metered);
    }

    [Fact]
    public async Task WhileStopped_DoesNotAlert()
    {
        await _watcher.ActivateAsync();

        ChangeCost(Roaming);

        await TestHelpers.WaitUntilAsync(() => _watcher.Current == Roaming);
        Assert.Empty(Alerts);
    }

    [Fact]
    public async Task Start_AlertsExistingRoaming_Once()
    {
        _monitor.SetCost(Roaming, notify: false);
        await _watcher.ActivateAsync();

        _worker.Start();
        await TestHelpers.WaitUntilAsync(() => Alerts.Length == 1);

        // 同じ状態のままでは、取り直しても知らせない
        ChangeCost(Roaming);
        _time.Advance(CheckInterval);
        await Task.Delay(50);

        var alert = Assert.Single(Alerts);
        Assert.Equal(ConnectionCostWarnings.Roaming, alert.Kind);
        Assert.Equal(Tethering, alert.NetworkName);
        Assert.False(alert.Stopped);
        Assert.Contains(_log.GetEntries(), e => e.Level == LogLevelKind.Warning && e.Message.Contains("ローミング中"));
    }

    [Fact]
    public async Task AlertsAgain_WhenStoppedAndStartedRightAway()
    {
        _monitor.SetCost(Roaming, notify: false);
        await _watcher.ActivateAsync();
        _worker.Start();
        await TestHelpers.WaitUntilAsync(() => Alerts.Length == 1);

        // 停止の分の取り直しが動く前に開始し直しても、新しい動作として知らせる
        await _worker.StopAsync();
        _worker.Start();

        await TestHelpers.WaitUntilAsync(() => Alerts.Length == 2);
        await Task.Delay(100);
        Assert.Equal(2, Alerts.Length);
    }

    [Fact]
    public async Task AlertsAgain_AfterRestart()
    {
        _monitor.SetCost(Roaming, notify: false);
        await _watcher.ActivateAsync();
        _worker.Start();
        await TestHelpers.WaitUntilAsync(() => Alerts.Length == 1);

        await _worker.StopAsync();
        _worker.Start();

        await TestHelpers.WaitUntilAsync(() => Alerts.Length == 2);
    }

    [Fact]
    public async Task AlertsAgain_WhenStateClearsAndReturns()
    {
        await _watcher.ActivateAsync();
        _worker.Start();

        ChangeCost(Approaching);
        await TestHelpers.WaitUntilAsync(() => Alerts.Length == 1);
        ChangeCost(Metered);
        await TestHelpers.WaitUntilAsync(() => _watcher.Current == Metered);
        ChangeCost(Approaching);

        await TestHelpers.WaitUntilAsync(() => Alerts.Length == 2);
        Assert.All(Alerts, a => Assert.Equal(ConnectionCostWarnings.ApproachingDataLimit, a.Kind));
    }

    [Fact]
    public async Task Disconnection_KeepsAlertedState()
    {
        await _watcher.ActivateAsync();
        _worker.Start();
        ChangeCost(Roaming);
        await TestHelpers.WaitUntilAsync(() => Alerts.Length == 1);

        // インターネットが一瞬切れて、つながり直しても、同じことは知らせない
        ChangeCost(null);
        await TestHelpers.WaitUntilAsync(() => _watcher.Current is null);
        ChangeCost(Roaming);
        await TestHelpers.WaitUntilAsync(() => _watcher.Current == Roaming);
        await Task.Delay(50);

        Assert.Single(Alerts);
    }

    [Fact]
    public async Task OtherNetwork_AlertsAgain()
    {
        await _watcher.ActivateAsync();
        _worker.Start();
        ChangeCost(Roaming);
        await TestHelpers.WaitUntilAsync(() => Alerts.Length == 1);

        ChangeCost(Roaming with { NetworkName = "モバイル回線" });

        await TestHelpers.WaitUntilAsync(() => Alerts.Length == 2);
        Assert.Equal("モバイル回線", Alerts[1].NetworkName);
    }

    [Fact]
    public async Task OverDataLimit_AlertsWithoutStopping_WhenStopIsOff()
    {
        await _watcher.ActivateAsync();
        _worker.Start();

        ChangeCost(Over);

        await TestHelpers.WaitUntilAsync(() => Alerts.Length == 1);
        Assert.Equal(ConnectionCostWarnings.OverDataLimit, Alerts[0].Kind);
        Assert.False(Alerts[0].Stopped);
        Assert.True(_worker.IsRunning);
        Assert.Equal(0, _worker.StopCount);
    }

    [Fact]
    public async Task OverDataLimit_StopsWorker_WhenStopIsOn()
    {
        await _settings.SaveAsync(_settings.Current with { StopOnWindowsDataLimit = true });
        await _watcher.ActivateAsync();
        _worker.Start();

        ChangeCost(Over);

        await TestHelpers.WaitUntilAsync(() => !_worker.IsRunning && Alerts.Length == 1);
        Assert.True(Alerts[0].Stopped);
        Assert.Equal(1, _worker.StopCount);
        Assert.Contains(_log.GetEntries(), e => e.Message.Contains("キープアライブを停止します"));
    }

    [Fact]
    public async Task OverDataLimit_StopsAgainOnEveryStart_WhenStopIsOn()
    {
        await _settings.SaveAsync(_settings.Current with { StopOnWindowsDataLimit = true });
        _monitor.SetCost(Over, notify: false);
        await _watcher.ActivateAsync();

        _worker.Start();
        await TestHelpers.WaitUntilAsync(() => _worker.StopCount == 1 && Alerts.Length == 1);
        _worker.Start();

        await TestHelpers.WaitUntilAsync(() => _worker.StopCount == 2 && Alerts.Length == 2);
        Assert.All(Alerts, a => Assert.True(a.Stopped));
    }

    [Fact]
    public async Task Start_WhenAlreadyKnownOver_StopsBeforeTrafficStarts()
    {
        await _settings.SaveAsync(_settings.Current with { StopOnWindowsDataLimit = true });
        _monitor.SetCost(Over, notify: false);
        await _watcher.ActivateAsync();

        // 最後に取得した状態で上限を超えていれば、開始の通知の中で (Worker が通信を始める前に) 止める
        _worker.Start();

        Assert.False(_worker.IsRunning);
        Assert.Equal(1, _worker.StopCount);
        var alert = Assert.Single(Alerts);
        Assert.True(alert.Stopped);
        Assert.Equal(ConnectionCostWarnings.OverDataLimit, alert.Kind);

        // 停止の分の取り直しで、同じことを重ねて知らせない
        await Task.Delay(100);
        Assert.Single(Alerts);
        Assert.Equal(1, _worker.StopCount);
    }

    [Fact]
    public async Task Start_RightAfterNetworkChange_DoesNotStopWithPreviousNetworkState()
    {
        await _settings.SaveAsync(_settings.Current with { StopOnWindowsDataLimit = true });
        _monitor.SetCost(Over, notify: false);
        await _watcher.ActivateAsync();

        // 上限を超えた接続から、上限の無い接続に切り替えた直後 (取り直す前) に開始する
        _monitor.SetCost(Metered);
        _worker.Start();

        // 前の接続の「上限超え」では止めず、取り直した新しい接続の状態で決める
        Assert.True(_worker.IsRunning);
        await TestHelpers.WaitUntilAsync(() => _watcher.Current == Metered);
        await Task.Delay(100);
        Assert.True(_worker.IsRunning);
        Assert.Equal(0, _worker.StopCount);
        Assert.Empty(Alerts);
    }

    [Fact]
    public async Task Start_RightAfterNetworkChange_StopsAfterRefresh_WhenNewNetworkIsOver()
    {
        await _settings.SaveAsync(_settings.Current with { StopOnWindowsDataLimit = true });
        _monitor.SetCost(Metered, notify: false);
        await _watcher.ActivateAsync();

        _monitor.SetCost(Over);
        _worker.Start();

        await TestHelpers.WaitUntilAsync(() => !_worker.IsRunning && Alerts.Length == 1);
        Assert.True(Alerts[0].Stopped);
    }

    [Fact]
    public async Task StopNotificationArrivingAfterNextStart_DoesNotSuppressAlerts()
    {
        _monitor.SetCost(Roaming, notify: false);
        await _watcher.ActivateAsync();
        _worker.Start();
        await TestHelpers.WaitUntilAsync(() => Alerts.Length == 1);

        // 停止の通知が出る前に、次の動作が始まる
        _worker.StopWithoutNotification();
        _worker.Start();
        await TestHelpers.WaitUntilAsync(() => Alerts.Length == 2);

        // 遅れて届いた前の動作の停止の通知では、何もしない
        _worker.RaiseStateChanged();
        await Task.Delay(100);
        Assert.Equal(2, Alerts.Length);
        Assert.True(_worker.IsRunning);
    }

    [Fact]
    public async Task OverDataLimit_StopsAndAlertsOnlyOncePerRun()
    {
        await _settings.SaveAsync(_settings.Current with { StopOnWindowsDataLimit = true });
        _monitor.SetCost(Over, notify: false);
        await _watcher.ActivateAsync();

        // 停止に時間がかかっている間に、1 分ごとの取り直しも上限超えを見つける
        _worker.StopTakesEffect = false;
        _worker.Start();
        Assert.Equal(1, _worker.StopCount);
        _time.Advance(CheckInterval);
        await Task.Delay(100);

        Assert.Equal(1, _worker.StopCount);
        var alert = Assert.Single(Alerts);
        Assert.True(alert.Stopped);
    }

    [Fact]
    public async Task Dispose_DuringRefresh_DoesNotNotify()
    {
        using var gate = new ManualResetEventSlim(false);
        _monitor.SetCost(Roaming, notify: false);
        _monitor.CostGate = gate;

        var activating = _watcher.ActivateAsync();
        _watcher.Dispose();
        gate.Set();
        await activating;

        Assert.Null(_watcher.Current);
        Assert.Equal(0, Volatile.Read(ref _changedCount));
    }

    [Fact]
    public async Task OverDataLimitByPlanUsage_StopsWorker()
    {
        await _settings.SaveAsync(_settings.Current with { StopOnWindowsDataLimit = true });
        await _watcher.ActivateAsync();
        _worker.Start();

        ChangeCost(Metered with { DataLimitMegabytes = 1000, MegabytesUsed = 1000 });

        await TestHelpers.WaitUntilAsync(() => !_worker.IsRunning);
    }

    [Fact]
    public async Task TurningStopOn_StopsImmediately_WhenAlreadyOver()
    {
        _monitor.SetCost(Over, notify: false);
        await _watcher.ActivateAsync();
        _worker.Start();
        await TestHelpers.WaitUntilAsync(() => Alerts.Length == 1);

        await _settings.SaveAsync(_settings.Current with { StopOnWindowsDataLimit = true });

        await TestHelpers.WaitUntilAsync(() => !_worker.IsRunning && Alerts.Length == 2);
        Assert.False(Alerts[0].Stopped);
        Assert.True(Alerts[1].Stopped);
    }

    [Fact]
    public async Task ApproachingAndRoaming_AreAlertedSeparately()
    {
        await _watcher.ActivateAsync();
        _worker.Start();

        ChangeCost(Metered with { ApproachingDataLimit = true, Roaming = true });

        await TestHelpers.WaitUntilAsync(() => Alerts.Length == 2);
        Assert.Equal(
            [ConnectionCostWarnings.ApproachingDataLimit, ConnectionCostWarnings.Roaming],
            Alerts.Select(a => a.Kind));
    }

    [Fact]
    public async Task CostError_IsLogged_AndDoesNotThrow()
    {
        _monitor.ThrowOnCost(true);

        await _watcher.ActivateAsync();

        Assert.Null(_watcher.Current);
        Assert.Contains(_log.GetEntries(), e => e.Level == LogLevelKind.Warning && e.Message.Contains("cost boom"));
    }

    [Fact]
    public async Task Unsupported_DoesNothing()
    {
        var monitor = new FakeNetworkMonitor { IsSupported = false };
        monitor.SetCost(Roaming, notify: false);
        using var watcher = new ConnectionCostWatcher(monitor, _worker, _settings, _log, _time, new KeepAliveOptions());

        await watcher.ActivateAsync();

        Assert.False(watcher.IsSupported);
        Assert.Null(watcher.Current);
    }
}
