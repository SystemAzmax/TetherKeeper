using KeepAlive.Core.Configuration;
using KeepAlive.Core.Models;
using KeepAlive.Core.Services;
using Microsoft.Extensions.Time.Testing;

namespace KeepAlive.Tests.Services;

public sealed class KeepAliveWorkerTests : IAsyncDisposable
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(10);

    private readonly FakeTimeProvider _time = new();
    private readonly FakePowerEventSource _power = new();
    private readonly FakeSleepInhibitor _sleep = new();
    private readonly InMemorySettingsStore _store = new();
    private readonly FakeDataUsageMeter _meter = new();
    private readonly InMemoryDataUsageStore _usageStore = new();
    private readonly LogService _log;
    private readonly SettingsService _settings;
    private readonly DataUsageTracker _dataUsage;
    private readonly FakeStrategy _ping;
    private readonly FakeStrategy _tcp;
    private readonly KeepAliveWorker _worker;

    public KeepAliveWorkerTests()
    {
        _log = TestHelpers.CreateLogService(_time);
        _store.Stored = new AppSettings { Method = KeepAliveMethod.Ping, IntervalSeconds = (int)Interval.TotalSeconds };
        _settings = new SettingsService(_store, _log);
        _settings.LoadAsync().GetAwaiter().GetResult();

        var options = new KeepAliveOptions { ResumeDelay = TimeSpan.FromSeconds(5) };
        _dataUsage = new DataUsageTracker(_meter, _usageStore, _log, _time, options);
        _dataUsage.LoadAsync().GetAwaiter().GetResult();

        _ping = new FakeStrategy(KeepAliveMethod.Ping, _time);
        _tcp = new FakeStrategy(KeepAliveMethod.TcpConnect, _time);
        _worker = new KeepAliveWorker(
            new KeepAliveStrategyResolver([_ping, _tcp]),
            _settings,
            _dataUsage,
            _log,
            _power,
            _sleep,
            _time,
            options);
    }

    public async ValueTask DisposeAsync()
    {
        await _worker.StopAsync();
        _worker.Dispose();
    }

    private void AdvanceOneSecond() => _time.Advance(TimeSpan.FromSeconds(1));

    [Fact]
    public async Task Start_ExecutesImmediately()
    {
        _worker.Start();

        await TestHelpers.WaitUntilAsync(() => _ping.ExecutionCount == 1);
        Assert.True(_worker.IsRunning);
    }

    [Fact]
    public async Task CurrentRunId_ChangesOnEveryStart_AndIsNullWhileStopped()
    {
        Assert.Null(_worker.CurrentRunId);

        _worker.Start();
        var first = _worker.CurrentRunId;
        await _worker.StopAsync();
        Assert.Null(_worker.CurrentRunId);
        _worker.Start();

        Assert.NotNull(first);
        Assert.NotNull(_worker.CurrentRunId);
        Assert.NotEqual(first, _worker.CurrentRunId);
    }

    [Fact]
    public async Task Start_WhenConnectionCostIsKnownOver_StopsBeforeAnyTraffic()
    {
        // 実物の Worker で、開始の通知の中で止めれば通信が 1 回も出ないことを確かめる
        await _settings.SaveAsync(_settings.Current with { StopOnWindowsDataLimit = true });

        // watcher が止める前に間を空ける (購読した順に呼ばれる)。止める処理はすぐ終わるため、
        // 間が無いと、Worker が開始の通知を待たずに通信を始めるように変わっても、このテストでは気づけない
        _worker.StateChanged += (_, _) =>
        {
            if (_worker.IsRunning)
                Thread.Sleep(200);
        };

        var monitor = new FakeNetworkMonitor();
        monitor.SetCost(new ConnectionCost("iPhone", IsMetered: true, false, false, false) with { OverDataLimit = true }, notify: false);
        using var watcher = new ConnectionCostWatcher(monitor, _worker, _settings, _log, _time, new KeepAliveOptions());
        await watcher.ActivateAsync();

        _worker.Start();

        Assert.False(_worker.IsRunning);
        await TestHelpers.WaitUntilAsync(() => _log.GetEntries().Any(e => e.Message == "キープアライブを停止しました。"));
        await Task.Delay(100);
        Assert.Equal(0, _ping.ExecutionCount);
    }

    [Fact]
    public async Task Start_RepeatsAfterInterval()
    {
        _worker.Start();
        await TestHelpers.WaitUntilAsync(() => _ping.ExecutionCount == 1);

        await TestHelpers.WaitUntilAsync(() => _ping.ExecutionCount == 2, AdvanceOneSecond);

        var times = _ping.Executions.ToArray();
        Assert.True(times[1] - times[0] >= Interval, $"間隔が短すぎます: {times[1] - times[0]}");
    }

    [Fact]
    public async Task Start_IsIdempotent()
    {
        _worker.Start();
        _worker.Start();
        await TestHelpers.WaitUntilAsync(() => _ping.ExecutionCount >= 1);
        await Task.Delay(100);

        Assert.Equal(1, _ping.ExecutionCount);
    }

    [Fact]
    public async Task StopAsync_PreventsFurtherExecutions()
    {
        var stateChanges = 0;
        _worker.StateChanged += (_, _) => stateChanges++;
        _worker.Start();
        await TestHelpers.WaitUntilAsync(() => _ping.ExecutionCount == 1);

        await _worker.StopAsync();
        _time.Advance(Interval * 5);
        await Task.Delay(100);

        Assert.False(_worker.IsRunning);
        Assert.Null(_worker.NextRunAt);
        Assert.Equal(1, _ping.ExecutionCount);
        Assert.Equal(2, stateChanges);
    }

    [Fact]
    public async Task Worker_CanBeRestartedAfterStop()
    {
        _worker.Start();
        await TestHelpers.WaitUntilAsync(() => _ping.ExecutionCount == 1);
        await _worker.StopAsync();

        _worker.Start();

        await TestHelpers.WaitUntilAsync(() => _ping.ExecutionCount == 2);
    }

    [Fact]
    public async Task StrategyException_IsRecordedAsFailure_AndLoopContinues()
    {
        _ping.ThrowOnExecute = new InvalidOperationException("boom");
        _worker.Start();
        await TestHelpers.WaitUntilAsync(() => _worker.Statistics.FailureCount == 1);

        Assert.Contains("boom", _worker.Statistics.LastResult?.Message);

        _ping.ThrowOnExecute = null;
        await TestHelpers.WaitUntilAsync(() => _worker.Statistics.SuccessCount == 1, AdvanceOneSecond);
        Assert.True(_worker.IsRunning);
    }

    [Fact]
    public async Task Statistics_TrackConsecutiveFailures()
    {
        _ping.NextSuccess = false;
        _worker.Start();
        await TestHelpers.WaitUntilAsync(() => _worker.Statistics.ConsecutiveFailures == 2, AdvanceOneSecond);

        _ping.NextSuccess = true;
        await TestHelpers.WaitUntilAsync(() => _worker.Statistics.SuccessCount == 1, AdvanceOneSecond);

        var stats = _worker.Statistics;
        Assert.Equal(0, stats.ConsecutiveFailures);
        Assert.Equal(2, stats.FailureCount);
        Assert.Equal(3, stats.TotalCount);
    }

    [Fact]
    public async Task ResultReceived_IsRaisedForEachExecution()
    {
        var results = new List<KeepAliveResult>();
        _worker.ResultReceived += (_, r) => { lock (results) results.Add(r); };

        _worker.Start();
        await TestHelpers.WaitUntilAsync(() => { lock (results) return results.Count == 1; });

        Assert.Equal("FakePing", results[0].StrategyName);
    }

    [Fact]
    public async Task TriggerNow_ExecutesWithoutWaitingForInterval()
    {
        _worker.Start();
        await TestHelpers.WaitUntilAsync(() => _ping.ExecutionCount == 1);

        _worker.TriggerNow();

        await TestHelpers.WaitUntilAsync(() => _ping.ExecutionCount == 2);
        var times = _ping.Executions.ToArray();
        Assert.Equal(times[0], times[1]);
    }

    [Fact]
    public async Task SettingsChange_SwitchesStrategyImmediately()
    {
        _worker.Start();
        await TestHelpers.WaitUntilAsync(() => _ping.ExecutionCount == 1);

        var errors = await _settings.SaveAsync(_settings.Current with { Method = KeepAliveMethod.TcpConnect });
        Assert.Empty(errors);

        await TestHelpers.WaitUntilAsync(() => _tcp.ExecutionCount == 1);
        Assert.Equal(1, _ping.ExecutionCount);
    }

    [Fact]
    public async Task Fallback_SucceedsAfterPrimaryFailure_CountsAsSuccess()
    {
        await _settings.SaveAsync(_settings.Current with { FallbackMethod = KeepAliveMethod.TcpConnect });
        _ping.NextSuccess = false;
        KeepAliveResult? received = null;
        _worker.ResultReceived += (_, r) => received = r;

        _worker.Start();
        await TestHelpers.WaitUntilAsync(() => _worker.Statistics.TotalCount == 1);

        var stats = _worker.Statistics;
        Assert.Equal(1, _tcp.ExecutionCount);
        Assert.Equal(1, stats.SuccessCount);
        Assert.Equal(1, stats.FallbackSuccessCount);
        Assert.Equal(0, stats.ConsecutiveFailures);
        Assert.True(stats.LastResult?.UsedFallback);
        Assert.Equal("FakeTcpConnect", stats.LastResult?.StrategyName);
        await TestHelpers.WaitUntilAsync(() => received is not null);
        Assert.True(received!.Success);
        Assert.Contains(_log.GetEntries(), e => e.Message.Contains("予備の通信方式でやり直します"));
        Assert.Contains(_log.GetEntries(), e => e.Message.StartsWith("予備で成功: FakeTcpConnect"));
    }

    [Fact]
    public async Task Fallback_BothFail_CountsAsOneFailure()
    {
        await _settings.SaveAsync(_settings.Current with { FallbackMethod = KeepAliveMethod.TcpConnect });
        _ping.NextSuccess = false;
        _tcp.NextSuccess = false;

        _worker.Start();
        await TestHelpers.WaitUntilAsync(() => _worker.Statistics.TotalCount == 1);

        var stats = _worker.Statistics;
        Assert.Equal(1, stats.FailureCount);
        Assert.Equal(1, stats.ConsecutiveFailures);
        Assert.Equal(0, stats.FallbackSuccessCount);
        Assert.Equal("FakePing", stats.LastResult?.StrategyName);
        Assert.Contains("予備の FakeTcpConnect も失敗", stats.LastResult?.Message);
        Assert.Contains(_log.GetEntries(), e => e.Level == LogLevelKind.Warning && e.Message.StartsWith("予備も失敗"));
    }

    [Fact]
    public async Task Fallback_IsNotUsed_WhenPrimarySucceeds_OrNotConfigured()
    {
        await _settings.SaveAsync(_settings.Current with { FallbackMethod = KeepAliveMethod.TcpConnect });
        _worker.Start();
        await TestHelpers.WaitUntilAsync(() => _worker.Statistics.TotalCount == 1);
        Assert.Equal(0, _tcp.ExecutionCount);
        await _worker.StopAsync();

        await _settings.SaveAsync(_settings.Current with { FallbackMethod = null });
        _ping.NextSuccess = false;
        _worker.Start();
        await TestHelpers.WaitUntilAsync(() => _worker.Statistics.TotalCount == 2);

        Assert.Equal(0, _tcp.ExecutionCount);
        Assert.Equal(1, _worker.Statistics.ConsecutiveFailures);
    }

    [Fact]
    public async Task FallbackSettingChange_DoesNotExecute()
    {
        _worker.Start();
        await TestHelpers.WaitUntilAsync(() => _ping.ExecutionCount == 1);

        await _settings.SaveAsync(_settings.Current with { FallbackMethod = KeepAliveMethod.TcpConnect });
        await Task.Delay(100);

        Assert.Equal(1, _ping.ExecutionCount);
        Assert.Equal(0, _tcp.ExecutionCount);
    }

    [Fact]
    public async Task FailureNotificationSettingsChange_DoesNotExecute()
    {
        _worker.Start();
        await TestHelpers.WaitUntilAsync(() => _ping.ExecutionCount == 1);

        // 通知の設定は通信に関わらないため、変えても通信し直さない
        await _settings.SaveAsync(_settings.Current with { NotifyOnFailure = false, FailureThreshold = 5 });
        await Task.Delay(100);

        Assert.Equal(1, _ping.ExecutionCount);
        Assert.DoesNotContain(_log.GetEntries(), e => e.Message.Contains("設定変更を反映します"));
    }

    [Fact]
    public async Task ConnectionCostAndNetworkSettingsChange_DoesNotExecute()
    {
        _worker.Start();
        await TestHelpers.WaitUntilAsync(() => _ping.ExecutionCount == 1);

        // 接続の課金の状態と、自動で開始・停止するネットワークの設定は通信に関わらないため、変えても通信し直さない
        await _settings.SaveAsync(_settings.Current with
        {
            StopOnWindowsDataLimit = true,
            NotifyOnConnectionCost = false,
            AutoControlByNetwork = true,
            AutoControlNetworkNames = NetworkNameList.Of("iPhone", "iPhone USB"),
        });
        await _settings.SaveAsync(_settings.Current with { AutoControlNetworkNames = NetworkNameList.Of("Android") });
        await Task.Delay(100);

        Assert.Equal(1, _ping.ExecutionCount);
        Assert.DoesNotContain(_log.GetEntries(), e => e.Message.Contains("設定変更を反映します"));
    }

    [Fact]
    public async Task PreventSleep_IsEnabledOnlyWhileRunning()
    {
        await _settings.SaveAsync(_settings.Current with { PreventSleepWhileRunning = true });
        Assert.False(_sleep.IsEnabled);

        _worker.Start();
        Assert.True(_sleep.IsEnabled);
        Assert.Contains(_log.GetEntries(), e => e.Message.Contains("自動スリープをしないようにしました"));

        await _worker.StopAsync();
        Assert.False(_sleep.IsEnabled);
        Assert.Contains(_log.GetEntries(), e => e.Message.Contains("自動スリープの抑止を解除しました"));
    }

    [Fact]
    public async Task PreventSleep_IsNotUsed_WhenSettingIsOff()
    {
        _worker.Start();
        await TestHelpers.WaitUntilAsync(() => _ping.ExecutionCount == 1);
        await _worker.StopAsync();

        Assert.Equal(0, _sleep.ChangeCount);
    }

    [Fact]
    public async Task PreventSleep_FollowsSettingChangeWhileRunning_WithoutExecuting()
    {
        _worker.Start();
        await TestHelpers.WaitUntilAsync(() => _ping.ExecutionCount == 1);

        await _settings.SaveAsync(_settings.Current with { PreventSleepWhileRunning = true });
        Assert.True(_sleep.IsEnabled);

        await _settings.SaveAsync(_settings.Current with { PreventSleepWhileRunning = false });
        Assert.False(_sleep.IsEnabled);

        // スリープの抑止だけの変更では通信し直さない
        await Task.Delay(100);
        Assert.Equal(1, _ping.ExecutionCount);
    }

    [Fact]
    public async Task PreventSleep_IsReleasedByAutoStop()
    {
        await _settings.SaveAsync(_settings.Current with
        {
            IntervalSeconds = 600,
            PreventSleepWhileRunning = true,
            AutoStopAt = _time.GetUtcNow().AddSeconds(30),
        });
        _worker.Start();
        Assert.True(_sleep.IsEnabled);

        await TestHelpers.WaitUntilAsync(() => !_worker.IsRunning, AdvanceOneSecond);
        Assert.False(_sleep.IsEnabled);
    }

    [Fact]
    public async Task PreventSleep_Failure_IsLogged_AndKeepAliveContinues()
    {
        await _settings.SaveAsync(_settings.Current with { PreventSleepWhileRunning = true });
        _sleep.Throw = true;

        _worker.Start();
        await TestHelpers.WaitUntilAsync(() => _ping.ExecutionCount == 1);

        Assert.True(_worker.IsRunning);
        Assert.Contains(_log.GetEntries(), e => e.Level == LogLevelKind.Warning && e.Message.Contains("sleep boom"));
    }

    [Fact]
    public async Task Resume_TriggersExecutionAfterResumeDelay()
    {
        await _settings.SaveAsync(_settings.Current with { IntervalSeconds = 600 });
        _worker.Start();
        await TestHelpers.WaitUntilAsync(() => _ping.ExecutionCount == 1);

        _power.RaiseResumed();
        await TestHelpers.WaitUntilAsync(() => _ping.ExecutionCount == 2, AdvanceOneSecond);

        var times = _ping.Executions.ToArray();
        var gap = times[1] - times[0];
        Assert.InRange(gap, TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(60));
        Assert.Contains(_log.GetEntries(), e => e.Message.Contains("スリープから復帰"));
    }

    [Fact]
    public async Task LargeTimeGap_IsLoggedAsPossibleSleep()
    {
        _worker.Start();
        await TestHelpers.WaitUntilAsync(() => _ping.ExecutionCount == 1);
        // 通信の最中ではなく、次の実行を待っている間に時刻が飛んだ状況にするため、次の実行時刻が決まるまで待つ
        await TestHelpers.WaitUntilAsync(() => _worker.NextRunAt is not null);

        // タイマーが発火するより前に時計が大きく進んだ状況 (スリープ復帰) を模擬
        _time.Advance(TimeSpan.FromHours(1));

        // Worker が時刻を読んでから待ちのタイマーを作るまでの間に時計が進むと、タイマーの期限も 1 時間後になる。
        // その場合も 2 回目が出るよう、時計を進め続ける (1 秒ずつでは、時刻が飛んだという警告は出ない)
        await TestHelpers.WaitUntilAsync(() => _ping.ExecutionCount == 2, AdvanceOneSecond);
        Assert.Contains(_log.GetEntries(), e => e.Level == LogLevelKind.Warning && e.Message.Contains("前回実行から"));
    }
    [Fact]
    public async Task AutoStopAt_StopsWorkerAndClearsSetting()
    {
        await _settings.SaveAsync(_settings.Current with { IntervalSeconds = 600, AutoStopAt = _time.GetUtcNow().AddSeconds(30) });
        _worker.Start();
        await TestHelpers.WaitUntilAsync(() => _ping.ExecutionCount == 1);

        await TestHelpers.WaitUntilAsync(() => !_worker.IsRunning, AdvanceOneSecond);
        await TestHelpers.WaitUntilAsync(() => _settings.Current.AutoStopAt is null);

        Assert.Equal(1, _ping.ExecutionCount);
        Assert.Null(_store.Stored?.AutoStopAt);
        Assert.Contains(_log.GetEntries(), e => e.Message.Contains("自動停止日時"));
    }

    [Fact]
    public async Task AutoStopAt_RaisesAutoStoppedWithScheduledTime()
    {
        var reasons = new List<AutoStopReason>();
        _worker.AutoStopped += (_, reason) => { lock (reasons) reasons.Add(reason); };
        await _settings.SaveAsync(_settings.Current with { IntervalSeconds = 600, AutoStopAt = _time.GetUtcNow().AddSeconds(30) });
        _worker.Start();

        await TestHelpers.WaitUntilAsync(() => { lock (reasons) return reasons.Count == 1; }, AdvanceOneSecond);

        Assert.Equal(AutoStopReason.ScheduledTime, reasons[0]);
        Assert.False(_worker.IsRunning);
    }

    [Fact]
    public async Task WeeklyStop_StopsAtTime_AndKeepsSetting()
    {
        // FakeTimeProvider の現在は 00:00 (UTC)。00:01 に停止する
        var reasons = new List<AutoStopReason>();
        _worker.AutoStopped += (_, reason) => { lock (reasons) reasons.Add(reason); };
        await _settings.SaveAsync(_settings.Current with
        {
            IntervalSeconds = 600,
            WeeklyStopEnabled = true,
            WeeklyStopTime = TimeOnly.FromDateTime(_time.GetUtcNow().UtcDateTime).AddMinutes(1),
            WeeklyStopDays = WeeklyDays.Everyday,
        });
        _worker.Start();
        await TestHelpers.WaitUntilAsync(() => _ping.ExecutionCount == 1);
        Assert.Contains(_log.GetEntries(), e => e.Message.Contains("毎週の自動停止 (毎日"));

        await TestHelpers.WaitUntilAsync(() => !_worker.IsRunning, AdvanceOneSecond);
        await TestHelpers.WaitUntilAsync(() => { lock (reasons) return reasons.Count == 1; });

        Assert.Equal(AutoStopReason.WeeklySchedule, reasons[0]);
        Assert.Equal(1, _ping.ExecutionCount);
        Assert.True(_settings.Current.WeeklyStopEnabled);
        Assert.Contains(_log.GetEntries(), e => e.Message.Contains("毎週の自動停止の時刻"));
    }

    [Fact]
    public async Task WeeklyStop_SetToPassedTimeWhileRunning_DoesNotStopImmediately_OrExecute()
    {
        await _settings.SaveAsync(_settings.Current with { IntervalSeconds = 600 });
        _worker.Start();
        await TestHelpers.WaitUntilAsync(() => _ping.ExecutionCount == 1);
        // 次回の実行 (10 分後) より前まで進める
        _time.Advance(TimeSpan.FromMinutes(9));

        // 開始後に過ぎた時刻 (開始の 1 分後) を指定しても、すぐには止めない (次は翌日のその時刻)
        var passed = TimeOnly.FromDateTime(_time.GetUtcNow().UtcDateTime).AddMinutes(-8);
        await _settings.SaveAsync(_settings.Current with
        {
            WeeklyStopEnabled = true,
            WeeklyStopTime = passed,
            WeeklyStopDays = WeeklyDays.Everyday,
        });
        await Task.Delay(100);

        Assert.True(_worker.IsRunning);
        Assert.Equal(1, _ping.ExecutionCount);
    }

    [Fact]
    public async Task AutoStopAt_PassedDuringSleep_StopsWithoutExecuting()
    {
        await _settings.SaveAsync(_settings.Current with { IntervalSeconds = 600, AutoStopAt = _time.GetUtcNow().AddMinutes(30) });
        _worker.Start();
        await TestHelpers.WaitUntilAsync(() => _ping.ExecutionCount == 1);

        _time.Advance(TimeSpan.FromHours(2));
        _power.RaiseResumed();

        await TestHelpers.WaitUntilAsync(() => !_worker.IsRunning, AdvanceOneSecond);
        Assert.Equal(1, _ping.ExecutionCount);
    }

    [Fact]
    public async Task AutoStopAt_PassedDuringSleep_ResumeTrigger_StopsWithoutExecuting()
    {
        // 実機のスリープでは、待ちのタイマーより先に復帰の通知による実行の要求が来ることがある。
        // その場合に、通信の直前の判定で (通信せずに) 止まることを確かめる。
        // タイマーを発火させずに時刻だけを飛ばし、計測と次回の実行の待ちが先に終わらないよう、間隔を長くする
        var time = new JumpingTimeProvider(_time);
        var options = new KeepAliveOptions { ResumeDelay = TimeSpan.FromSeconds(5), DataUsageSampleInterval = TimeSpan.FromHours(1) };
        var worker = new KeepAliveWorker(
            new KeepAliveStrategyResolver([_ping, _tcp]), _settings, _dataUsage, _log, _power, _sleep, time, options);
        try
        {
            await _settings.SaveAsync(_settings.Current with { IntervalSeconds = 3600, AutoStopAt = time.GetUtcNow().AddMinutes(30) });
            worker.Start();
            await TestHelpers.WaitUntilAsync(() => _ping.ExecutionCount == 1);
            // Worker が待ちに入る (予約の日時までの約 30 分のタイマーを作る) まで待ってから、時刻を飛ばす。
            // 待ちに入る前に飛ばすと、待ちの中の判定で止まり、確かめたい通信の直前の判定を通らない
            await TestHelpers.WaitUntilAsync(() => time.LongestTimerDue >= TimeSpan.FromMinutes(10));

            time.Jump(TimeSpan.FromHours(2));
            _power.RaiseResumed();

            await TestHelpers.WaitUntilAsync(() => !worker.IsRunning, AdvanceOneSecond);
            Assert.Equal(1, _ping.ExecutionCount);
        }
        finally
        {
            await worker.StopAsync();
            worker.Dispose();
        }
    }

    [Fact]
    public async Task AutoStopAt_AlreadyPassedAtStart_IsIgnored()
    {
        await _settings.SaveAsync(_settings.Current with { AutoStopAt = _time.GetUtcNow().AddMinutes(-1) });
        _worker.Start();

        await TestHelpers.WaitUntilAsync(() => _ping.ExecutionCount == 2, AdvanceOneSecond);
        Assert.True(_worker.IsRunning);
    }

    [Fact]
    public async Task AutoStop_DoesNotStopRunRestartedByUser()
    {
        await _settings.SaveAsync(_settings.Current with { IntervalSeconds = 600, AutoStopAt = _time.GetUtcNow().AddSeconds(30) });
        _worker.Start();
        await TestHelpers.WaitUntilAsync(() => _ping.ExecutionCount == 1);
        await _worker.StopAsync();

        // 自動停止日時の後に再開した実行は、過ぎた日時では止まらない
        _time.Advance(TimeSpan.FromMinutes(1));
        _worker.Start();
        await TestHelpers.WaitUntilAsync(() => _ping.ExecutionCount == 2);
        _time.Advance(TimeSpan.FromSeconds(5));
        await Task.Delay(100);

        Assert.True(_worker.IsRunning);
    }
    [Fact]
    public async Task ScheduleAutoStopWhileRunning_DoesNotExecuteAndStopsAtTime()
    {
        await _settings.SaveAsync(_settings.Current with { IntervalSeconds = 600 });
        _worker.Start();
        await TestHelpers.WaitUntilAsync(() => _ping.ExecutionCount == 1);

        // 自動停止日時だけの変更では通信しない
        await _settings.SaveAsync(_settings.Current with { AutoStopAt = _time.GetUtcNow().AddSeconds(30) });
        await Task.Delay(100);
        Assert.Equal(1, _ping.ExecutionCount);

        await TestHelpers.WaitUntilAsync(() => !_worker.IsRunning, AdvanceOneSecond);
        Assert.Equal(1, _ping.ExecutionCount);
    }

    [Fact]
    public async Task DataLimit_StopsWithoutWaitingForNextRun_AndKeepsLimit()
    {
        await _settings.SaveAsync(_settings.Current with { IntervalSeconds = 600, DataLimitMegabytes = 1 });
        _worker.Start();
        await TestHelpers.WaitUntilAsync(() => _ping.ExecutionCount == 1);

        _meter.AddBytes(AppSettings.BytesPerMegabyte);

        await TestHelpers.WaitUntilAsync(() => !_worker.IsRunning, AdvanceOneSecond);
        Assert.Equal(1, _ping.ExecutionCount);
        Assert.Equal(1, _settings.Current.DataLimitMegabytes);
        Assert.Equal(AppSettings.BytesPerMegabyte, _usageStore.Stored?.TotalBytes);
        Assert.Contains(_log.GetEntries(), e => e.Message.Contains("上限 (1 MB) に達しました"));
    }

    [Fact]
    public async Task Start_IsRefusedWhileDataLimitReached_AndAllowedAfterReset()
    {
        await _settings.SaveAsync(_settings.Current with { IntervalSeconds = 600, DataLimitMegabytes = 1 });
        _worker.Start();
        await TestHelpers.WaitUntilAsync(() => _ping.ExecutionCount == 1);
        _meter.AddBytes(AppSettings.BytesPerMegabyte);
        await TestHelpers.WaitUntilAsync(() => !_worker.IsRunning, AdvanceOneSecond);

        _worker.Start();
        Assert.False(_worker.IsRunning);
        Assert.Contains(_log.GetEntries(), e => e.Level == LogLevelKind.Warning && e.Message.Contains("開始できません"));

        await _dataUsage.ResetAsync();
        _worker.Start();
        await TestHelpers.WaitUntilAsync(() => _ping.ExecutionCount == 2);
        Assert.True(_worker.IsRunning);
    }

    [Fact]
    public async Task LoweringDataLimitWhileRunning_StopsWithoutExecuting()
    {
        await _settings.SaveAsync(_settings.Current with { IntervalSeconds = 600 });
        _worker.Start();
        await TestHelpers.WaitUntilAsync(() => _ping.ExecutionCount == 1);
        _meter.AddBytes(2 * AppSettings.BytesPerMegabyte);
        await TestHelpers.WaitUntilAsync(() => _dataUsage.Current.TotalBytes > 0, AdvanceOneSecond);

        // 上限だけの変更では通信しない
        await _settings.SaveAsync(_settings.Current with { DataLimitMegabytes = 1 });

        await TestHelpers.WaitUntilAsync(() => !_worker.IsRunning);
        Assert.Equal(1, _ping.ExecutionCount);
    }

    [Fact]
    public async Task DataUsage_IsCountedOnlyWhileRunning()
    {
        _worker.Start();
        await TestHelpers.WaitUntilAsync(() => _ping.ExecutionCount == 1);
        _meter.AddBytes(1_000);
        await _worker.StopAsync();

        _meter.AddBytes(5_000);
        _worker.Start();
        await TestHelpers.WaitUntilAsync(() => _ping.ExecutionCount == 2);
        await _worker.StopAsync();

        Assert.Equal(1_000, _dataUsage.Current.TotalBytes);
    }

    [Fact]
    public async Task ResultReceivedHandlerException_DoesNotStopLoop()
    {
        _worker.ResultReceived += (_, _) => throw new InvalidOperationException("handler boom");
        _worker.Start();

        await TestHelpers.WaitUntilAsync(() => _ping.ExecutionCount == 2, AdvanceOneSecond);

        Assert.True(_worker.IsRunning);
        Assert.Contains(_log.GetEntries(), e => e.Level == LogLevelKind.Error && e.Message.Contains("handler boom"));
    }

    [Fact]
    public async Task UnexpectedLoopException_StopsWorkerInsteadOfHangingAsRunning()
    {
        var settings = new FaultySettingsService(new AppSettings { IntervalSeconds = 600 });
        using var worker = new KeepAliveWorker(
            new KeepAliveStrategyResolver([_ping, _tcp]), settings, _dataUsage, _log, _power, _sleep, _time, new KeepAliveOptions());
        var stateChanges = 0;
        worker.StateChanged += (_, _) => Interlocked.Increment(ref stateChanges);

        worker.Start();
        await TestHelpers.WaitUntilAsync(() => _ping.ExecutionCount == 1);
        settings.Throw = true;
        worker.TriggerNow();

        await TestHelpers.WaitUntilAsync(() => !worker.IsRunning);
        await TestHelpers.WaitUntilAsync(() => Volatile.Read(ref stateChanges) == 2);
        Assert.Contains(_log.GetEntries(), e => e.Level == LogLevelKind.Error && e.Message.Contains("settings boom"));

        // 停止済みのため StopAsync は何もせず、例外も投げない。再開もできる
        await worker.StopAsync();
        settings.Throw = false;
        worker.Start();
        await TestHelpers.WaitUntilAsync(() => _ping.ExecutionCount == 2);
        await worker.StopAsync();
    }
}
