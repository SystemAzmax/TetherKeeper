using System.Collections.Concurrent;
using KeepAlive.Core.Configuration;
using KeepAlive.Core.Interfaces;
using KeepAlive.Core.Models;
using KeepAlive.Core.Services;
using Microsoft.Extensions.Logging.Abstractions;

namespace KeepAlive.Tests;

internal sealed class InMemorySettingsStore : ISettingsStore
{
    public AppSettings? Stored { get; set; }

    public Exception? LoadException { get; set; }

    public Exception? SaveException { get; set; }

    public int SaveCount { get; private set; }

    /// <summary>設定すると、保存の前にこのタスクの完了を待つ (保存が重なる状況の再現用)。</summary>
    public Task? SaveGate { get; set; }

    public Task<AppSettings?> LoadAsync(CancellationToken cancellationToken = default) =>
        LoadException is null ? Task.FromResult(Stored) : Task.FromException<AppSettings?>(LoadException);

    public async Task SaveAsync(AppSettings settings, CancellationToken cancellationToken = default)
    {
        if (SaveGate is { } gate)
            await gate;
        if (SaveException is not null)
            throw SaveException;

        SaveCount++;
        Stored = settings;
    }
}

internal sealed class InMemoryDataUsageStore : IDataUsageStore
{
    private DataUsage? _stored;

    public DataUsage? Stored
    {
        get => Volatile.Read(ref _stored);
        set => Volatile.Write(ref _stored, value);
    }

    public int SaveCount { get; private set; }

    public Task<DataUsage?> LoadAsync(CancellationToken cancellationToken = default) => Task.FromResult(Stored);

    public Task SaveAsync(DataUsage usage, CancellationToken cancellationToken = default)
    {
        SaveCount++;
        Stored = usage;
        return Task.CompletedTask;
    }
}

internal sealed class FakeDataUsageMeter : IDataUsageMeter
{
    private DataUsageReading? _reading = new("fake", "FakeNetwork", 0);

    /// <summary>次回以降の読み取りで返す値。null はネットワーク無し。</summary>
    public DataUsageReading? Reading
    {
        get => Volatile.Read(ref _reading);
        set => Volatile.Write(ref _reading, value);
    }

    /// <summary>設定すると読み取り時に送出する。</summary>
    public Exception? ThrowOnRead { get; set; }

    /// <summary>今のアダプターの送受信量を増やす (通信が発生した状況の再現用)。</summary>
    public void AddBytes(long bytes) => Reading = Reading! with { TotalBytes = Reading.TotalBytes + bytes };

    public DataUsageReading? Read() => ThrowOnRead is { } ex ? throw ex : Reading;
}

internal sealed class FakeStrategy : IKeepAliveStrategy
{
    private readonly TimeProvider _timeProvider;

    public FakeStrategy(KeepAliveMethod method, TimeProvider timeProvider)
    {
        Method = method;
        _timeProvider = timeProvider;
    }

    public string Name => $"Fake{Method}";

    public KeepAliveMethod Method { get; }

    /// <summary>次回以降の実行で返す成否。</summary>
    public bool NextSuccess { get; set; } = true;

    /// <summary>設定すると実行時に送出する。</summary>
    public Exception? ThrowOnExecute { get; set; }

    public ConcurrentQueue<DateTimeOffset> Executions { get; } = new();

    public int ExecutionCount => Executions.Count;

    public Task<KeepAliveResult> ExecuteAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var now = _timeProvider.GetUtcNow();
        Executions.Enqueue(now);

        if (ThrowOnExecute is not null)
            throw ThrowOnExecute;

        return Task.FromResult(NextSuccess
            ? KeepAliveResult.Succeeded(Name, "fake", now, TimeSpan.Zero)
            : KeepAliveResult.Failed(Name, "fake", now, TimeSpan.Zero, "fake failure"));
    }
}

internal sealed class FakePowerEventSource : IPowerEventSource
{
    public event EventHandler? Suspending;

    public event EventHandler? Resumed;

    public void RaiseSuspending() => Suspending?.Invoke(this, EventArgs.Empty);

    public void RaiseResumed() => Resumed?.Invoke(this, EventArgs.Empty);
}

internal sealed class FakeNetworkMonitor : INetworkMonitor
{
    private volatile IReadOnlyList<ConnectedNetwork> _networks = [];
    private volatile ConnectionCost? _cost;
    private volatile bool _throwOnCost;

    public bool IsSupported { get; init; } = true;

    public event EventHandler? NetworksChanged;

    public IReadOnlyList<ConnectedNetwork> GetConnectedNetworks() => _networks;

    /// <summary>設定すると、課金の状態の取得は、これが開くまで待つ (取得に時間がかかる場合を試すため)。</summary>
    public ManualResetEventSlim? CostGate { get; set; }

    private int _costReadCount;

    /// <summary>課金の状態を取得した回数。</summary>
    public int CostReadCount => Volatile.Read(ref _costReadCount);

    public ConnectionCost? GetInternetConnectionCost()
    {
        Interlocked.Increment(ref _costReadCount);
        CostGate?.Wait(TimeSpan.FromSeconds(10));
        return _throwOnCost ? throw new InvalidOperationException("cost boom") : _cost;
    }

    /// <summary>課金の状態を変える。<paramref name="notify"/> が true なら変化を通知する。</summary>
    public void SetCost(ConnectionCost? cost, bool notify = true)
    {
        _cost = cost;
        if (notify)
            NetworksChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>課金の状態の取得で例外を投げるようにする。</summary>
    public void ThrowOnCost(bool value) => _throwOnCost = value;

    /// <summary>接続中のネットワークを変え、変化を通知する。</summary>
    public void SetConnected(params string[] names)
    {
        _networks = names.Select(n => new ConnectedNetwork(n, NetworkKind.WiFi)).ToList();
        NetworksChanged?.Invoke(this, EventArgs.Empty);
    }
}

/// <summary>開始・停止の呼び出しだけを記録する IKeepAliveWorker。</summary>
internal sealed class FakeKeepAliveWorker : IKeepAliveWorker
{
    private int _startCount;
    private int _stopCount;
    private readonly object _gate = new();
    private long _runId;
    private long? _currentRunId;

    public bool IsRunning => CurrentRunId is not null;

    public long? CurrentRunId
    {
        get { lock (_gate) return _currentRunId; }
    }

    public int StartCount => Volatile.Read(ref _startCount);

    public int StopCount => Volatile.Read(ref _stopCount);

    public KeepAliveStatistics Statistics => KeepAliveStatistics.Empty;

    public DateTimeOffset? NextRunAt => null;

    public event EventHandler? StateChanged;

    public event EventHandler<KeepAliveResult>? ResultReceived;

#pragma warning disable CS0067 // 発火しないイベント
    public event EventHandler<AutoStopReason>? AutoStopped;
#pragma warning restore CS0067

    /// <summary>
    /// false にすると、<see cref="StopAsync"/> は呼ばれた回数を数えるだけで止めない (停止に時間がかかっている間を試すため)。
    /// </summary>
    public bool StopTakesEffect { get; set; } = true;

    /// <summary>通信が 1 回完了したことにする。</summary>
    public void RaiseResult(KeepAliveResult result) => ResultReceived?.Invoke(this, result);

    /// <summary>止めるが、停止の通知は出さない (あとで <see cref="RaiseStateChanged"/> で出す)。</summary>
    public void StopWithoutNotification()
    {
        lock (_gate) _currentRunId = null;
    }

    /// <summary>開始・停止の通知を出す (遅れて届いた通知を試すため)。</summary>
    public void RaiseStateChanged() => StateChanged?.Invoke(this, EventArgs.Empty);

    public void Start()
    {
        Interlocked.Increment(ref _startCount);
        lock (_gate) _currentRunId ??= ++_runId;
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public Task StopAsync()
    {
        Interlocked.Increment(ref _stopCount);
        if (!StopTakesEffect)
            return Task.CompletedTask;
        lock (_gate) _currentRunId = null;
        StateChanged?.Invoke(this, EventArgs.Empty);
        return Task.CompletedTask;
    }

    public void TriggerNow()
    {
    }

    public void ResetStatistics()
    {
    }
}

internal sealed class FakeSleepInhibitor : ISleepInhibitor
{
    private int _changeCount;

    public bool IsSupported { get; init; } = true;

    public bool IsEnabled { get; private set; }

    /// <summary>有効・無効を切り替えた回数。</summary>
    public int ChangeCount => Volatile.Read(ref _changeCount);

    /// <summary>true にすると、SetEnabled で例外を投げる。</summary>
    public bool Throw { get; set; }

    public void SetEnabled(bool enabled)
    {
        if (Throw)
            throw new InvalidOperationException("sleep boom");

        IsEnabled = enabled;
        Interlocked.Increment(ref _changeCount);
    }
}

/// <summary>固定の設定を返すだけの ISettingsService (Strategy テスト用)。</summary>
internal sealed class StaticSettingsService(AppSettings settings) : ISettingsService
{
    public AppSettings Current { get; set; } = settings;

#pragma warning disable CS0067
    public event EventHandler<AppSettings>? SettingsChanged;
#pragma warning restore CS0067

    public Task<AppSettings> LoadAsync(CancellationToken cancellationToken = default) => Task.FromResult(Current);

    public Task<IReadOnlyList<string>> SaveAsync(AppSettings s, CancellationToken cancellationToken = default)
    {
        Current = s;
        return Task.FromResult<IReadOnlyList<string>>([]);
    }

    public Task<IReadOnlyList<string>> UpdateAsync(
        Func<AppSettings, AppSettings> update, CancellationToken cancellationToken = default) =>
        SaveAsync(update(Current), cancellationToken);
}

/// <summary><see cref="Throw"/> を true にすると Current の取得で例外を投げる ISettingsService (異常系テスト用)。</summary>
internal sealed class FaultySettingsService(AppSettings settings) : ISettingsService
{
    public volatile bool Throw;

    public AppSettings Current => Throw ? throw new InvalidOperationException("settings boom") : settings;

#pragma warning disable CS0067
    public event EventHandler<AppSettings>? SettingsChanged;
#pragma warning restore CS0067

    public Task<AppSettings> LoadAsync(CancellationToken cancellationToken = default) => Task.FromResult(settings);

    public Task<IReadOnlyList<string>> SaveAsync(AppSettings s, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<string>>([]);

    public Task<IReadOnlyList<string>> UpdateAsync(
        Func<AppSettings, AppSettings> update, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<string>>([]);
}

internal static class TestHelpers
{
    public static LogService CreateLogService(TimeProvider? timeProvider = null) =>
        new(new KeepAliveOptions(), timeProvider ?? TimeProvider.System, NullLogger<LogService>.Instance, []);

    /// <summary>
    /// 条件が満たされるまで待つ。<paramref name="advance"/> を渡した場合は待機ごとに仮想時刻を進める。
    /// </summary>
    public static async Task WaitUntilAsync(Func<bool> condition, Action? advance = null, int timeoutMs = 5000)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
                throw new TimeoutException("条件が時間内に満たされませんでした。");

            advance?.Invoke();
            await Task.Delay(10);
        }
    }
}

/// <summary>
/// 時刻だけを飛ばせる TimeProvider。タイマーは元の時計のまま動くため、飛ばしても発火しない
/// (スリープから復帰した直後の、タイマーがまだ発火していない状況を試すため)。
/// </summary>
internal sealed class JumpingTimeProvider(TimeProvider inner) : TimeProvider
{
    private long _offsetTicks;

    public override TimeZoneInfo LocalTimeZone => inner.LocalTimeZone;

    public override DateTimeOffset GetUtcNow() => inner.GetUtcNow() + TimeSpan.FromTicks(Interlocked.Read(ref _offsetTicks));

    public override long GetTimestamp() => inner.GetTimestamp();

    public override long TimestampFrequency => inner.TimestampFrequency;

    private long _longestDueTicks;

    /// <summary>これまでに作ったタイマーのうち、最も長い待ち時間 (Worker が待ちに入ったかを見分けるため)。</summary>
    public TimeSpan LongestTimerDue => TimeSpan.FromTicks(Interlocked.Read(ref _longestDueTicks));

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        long current;
        while (dueTime.Ticks > (current = Interlocked.Read(ref _longestDueTicks))
            && Interlocked.CompareExchange(ref _longestDueTicks, dueTime.Ticks, current) != current)
        {
        }

        return inner.CreateTimer(callback, state, dueTime, period);
    }

    /// <summary>タイマーを発火させずに、時刻だけを進める。</summary>
    public void Jump(TimeSpan by) => Interlocked.Add(ref _offsetTicks, by.Ticks);
}
