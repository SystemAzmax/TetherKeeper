using KeepAlive.Core.Configuration;
using KeepAlive.Core.Interfaces;
using KeepAlive.Core.Models;

namespace KeepAlive.Core.Services;

/// <summary>
/// OS がインターネットに使っている接続の課金の状態 (<see cref="ConnectionCost"/>) を見て、
/// キープアライブの動作中にデータの上限に近づいたとき・超えたとき・ローミング中のときに知らせる。
/// <see cref="AppSettings.StopOnWindowsDataLimit"/> がオンなら、上限を超えたときにキープアライブを停止する。
/// </summary>
/// <remarks>
/// <para>
/// 状態は、接続の変化の通知 (落ち着くまで <see cref="KeepAliveOptions.NetworkChangeDelay"/> 待つ)、開始と停止、
/// 停止の設定の変更、<see cref="KeepAliveOptions.ConnectionCostCheckInterval"/> ごとの確認で取り直す。
/// </para>
/// <para>
/// 同じ状態は、1 回の動作 (開始から停止まで) の間に 1 回だけ知らせる。状態が消えてからまた付いたときと、次に開始したときは、また知らせる。
/// 動作は <see cref="IKeepAliveWorker.CurrentRunId"/> で見分ける (停止の通知が次の開始より後に届いても、取り違えないため)。
/// 上限を超えて停止したときは、停止したことを必ず知らせる (開始してもすぐに止まる理由が分かるように)。
/// 1 回の動作について止めるのは 1 回だけにし、停止の通知が重ならないようにする。
/// 通知を出すかどうか (<see cref="AppSettings.NotifyOnConnectionCost"/>) は、通知を出す側で決める
/// (停止したことの通知は、この設定にかかわらず出す)。
/// </para>
/// <para>
/// 開始したときは、最後に取得した状態 (<see cref="Current"/>) で上限を超えていれば、その場で止める。
/// Worker は開始の通知 (<see cref="IKeepAliveWorker.StateChanged"/>) を出し終えてから通信を始めるため、通信は 1 回も出ない。
/// ただし、接続が変わってから取り直すまでの間は、最後に取得した状態は前の接続のものなので使わず、取り直してから決める
/// (前の接続が上限を超えていたために、新しい接続で止めてしまわないため)。
/// 状態の取得 (OS の API) は、呼び出し元のスレッド (UI スレッドのことがある) を止めないよう、スレッドプールで行う。
/// </para>
/// </remarks>
public sealed class ConnectionCostWatcher : IDisposable
{
    private readonly INetworkMonitor _monitor;
    private readonly IKeepAliveWorker _worker;
    private readonly ISettingsService _settings;
    private readonly ILogService _log;
    private readonly TimeProvider _timeProvider;
    private readonly KeepAliveOptions _options;

    private readonly object _gate = new();
    private readonly SemaphoreSlim _refreshing = new(1, 1);
    private ITimer? _delayTimer;
    private ITimer? _checkTimer;
    private bool _activated;
    private bool _disposed;
    private ConnectionCost? _current;

    /// <summary>接続の変化の通知を受けた回数。</summary>
    private long _networkChanges;

    /// <summary><see cref="_current"/> を取り始めた時点の <see cref="_networkChanges"/>。違っていれば、前の接続の状態かもしれない。</summary>
    private long _currentNetworkChanges;

    /// <summary>知らせた状態と、そのネットワークの名前、その動作の番号 (<see cref="IKeepAliveWorker.CurrentRunId"/>)。</summary>
    private ConnectionCostWarnings _alerted;
    private string? _alertedNetwork;
    private long? _alertedRun;

    /// <summary>開始の通知を受け付けた動作の番号 (同じ動作の通知を 2 回扱わないため)。</summary>
    private long? _startedRun;

    /// <summary>上限を超えたために止めた動作の番号 (同じ動作を 2 回止めて、2 回知らせないため)。</summary>
    private long? _stoppedRun;

    private bool _lastStopOnLimit;

    public ConnectionCostWatcher(
        INetworkMonitor monitor,
        IKeepAliveWorker worker,
        ISettingsService settings,
        ILogService log,
        TimeProvider timeProvider,
        KeepAliveOptions options)
    {
        _monitor = monitor;
        _worker = worker;
        _settings = settings;
        _log = log;
        _timeProvider = timeProvider;
        _options = options;
        _lastStopOnLimit = settings.Current.StopOnWindowsDataLimit;

        _monitor.NetworksChanged += OnNetworksChanged;
        _worker.StateChanged += OnWorkerStateChanged;
        _settings.SettingsChanged += OnSettingsChanged;
    }

    /// <summary>この OS で使えるか。</summary>
    public bool IsSupported => _monitor.IsSupported;

    /// <summary>最後に取得した課金の状態。インターネットにつながっていない場合や、まだ取得していない場合は null。</summary>
    public ConnectionCost? Current
    {
        get { lock (_gate) return _current; }
    }

    /// <summary><see cref="Current"/> が変わった。どのスレッドから発火するかは決まっていない。</summary>
    public event EventHandler? Changed;

    /// <summary>利用者に知らせることがある。どのスレッドから発火するかは決まっていない。</summary>
    public event EventHandler<ConnectionCostAlert>? AlertRaised;

    /// <summary>
    /// 設定を読み込んだあとに 1 回だけ呼ぶ。今の状態を取得し、以降は変化を見る。
    /// 呼ぶまでは、接続が変わっても何もしない (読み込み前の既定の設定で動かないようにするため)。
    /// </summary>
    public Task ActivateAsync()
    {
        lock (_gate)
        {
            if (_activated || _disposed || !_monitor.IsSupported)
                return Task.CompletedTask;
            _activated = true;
            _lastStopOnLimit = _settings.Current.StopOnWindowsDataLimit;
            _checkTimer = _timeProvider.CreateTimer(
                _ => _ = RefreshAsync(), null, _options.ConnectionCostCheckInterval, _options.ConnectionCostCheckInterval);
        }

        return RefreshAsync();
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
                return;
            _disposed = true;
            _delayTimer?.Dispose();
            _delayTimer = null;
            _checkTimer?.Dispose();
            _checkTimer = null;
        }

        _monitor.NetworksChanged -= OnNetworksChanged;
        _worker.StateChanged -= OnWorkerStateChanged;
        _settings.SettingsChanged -= OnSettingsChanged;
    }

    private void OnNetworksChanged(object? sender, EventArgs e)
    {
        lock (_gate)
        {
            if (!_activated || _disposed)
                return;

            // 取り直すまでは、最後に取得した状態を前の接続のものとみなす
            _networkChanges++;

            // 通知が続く間は待ち直し、最後の通知から一定時間たってから 1 回だけ取り直す
            _delayTimer?.Dispose();
            _delayTimer = _timeProvider.CreateTimer(
                _ => _ = RefreshAsync(), null, _options.NetworkChangeDelay, Timeout.InfiniteTimeSpan);
        }
    }

    private void OnWorkerStateChanged(object? sender, EventArgs e)
    {
        // 停止の通知では何もしない (知らせた状態は、次の動作の番号で見分けて忘れる)
        if (_worker.CurrentRunId is not { } run)
            return;

        ConnectionCost? current;
        lock (_gate)
        {
            if (!_activated || _disposed)
                return;

            // 同じ動作の通知を 2 回扱わない (前の動作の停止の通知が、次の開始より後に届いた場合など)
            if (_startedRun == run)
                return;
            _startedRun = run;

            // 接続が変わってから取り直していなければ、前の接続の状態かもしれないため使わない
            current = _currentNetworkChanges == _networkChanges ? _current : null;
        }

        // 上限を超えていると分かっていれば、通信を始める前に止める
        if (current is not null && ShouldStop(current))
        {
            _ = StopForDataLimitAsync(current, run);
            return;
        }

        // すでに付いている状態 (ローミング中など) を知らせ、上限を超えていれば止める
        _ = RefreshAsync();
    }

    private void OnSettingsChanged(object? sender, AppSettings settings)
    {
        lock (_gate)
        {
            var previous = _lastStopOnLimit;
            _lastStopOnLimit = settings.StopOnWindowsDataLimit;
            if (!_activated || _disposed || previous == settings.StopOnWindowsDataLimit)
                return;
        }

        // 停止をオンにしたときに上限を超えていれば、すぐに止める
        _ = RefreshAsync();
    }

    /// <summary>課金の状態を取り直し、知らせることがあれば知らせ、上限を超えていれば停止する。</summary>
    private async Task RefreshAsync()
    {
        await _refreshing.WaitAsync().ConfigureAwait(false);
        try
        {
            long networkChanges;
            lock (_gate)
            {
                if (_disposed)
                    return;
                networkChanges = _networkChanges;
            }

            ConnectionCost? cost;
            try
            {
                // 呼び出し元が UI スレッドでも止めないよう、OS の API はスレッドプールで呼ぶ
                cost = await Task.Run(_monitor.GetInternetConnectionCost).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _log.Warning(Text.Format(CoreStrings.CostWatch_Failed, ex.GetType().Name, ex.Message));
                return;
            }

            if (!UpdateCurrent(cost, networkChanges))
                return;

            var run = _worker.CurrentRunId;
            ConnectionCostWarnings newWarnings;
            lock (_gate)
            {
                // 停止中は知らせない。知らせた状態は、次に開始したときに (動作の番号が変わるため) 忘れる
                if (run is null)
                    return;

                // インターネットにつながっていない間は、知らせた状態を覚えたままにする
                // (一瞬切れてつながり直すたびに、同じことを知らせないため)
                if (cost is null)
                    return;

                if (run != _alertedRun || cost.NetworkName != _alertedNetwork)
                {
                    _alertedRun = run;
                    _alerted = ConnectionCostWarnings.None;
                    _alertedNetwork = cost.NetworkName;
                }

                newWarnings = cost.Warnings & ~_alerted;
                // 消えた状態は忘れ、また付いたときに知らせる
                _alerted = cost.Warnings;
            }

            var stop = ShouldStop(cost);
            if (stop)
            {
                if (TryClaimStop(run.Value))
                {
                    _log.Warning(Text.Format(CoreStrings.CostWatch_Stopping, cost.NetworkName));
                    await _worker.StopAsync().ConfigureAwait(false);
                    newWarnings |= ConnectionCostWarnings.OverDataLimit;
                }
                else
                {
                    // この動作は、ほかの所 (開始したときの判定など) ですでに止めて、知らせている
                    newWarnings &= ~ConnectionCostWarnings.OverDataLimit;
                }
            }

            foreach (var kind in new[] { ConnectionCostWarnings.OverDataLimit, ConnectionCostWarnings.ApproachingDataLimit, ConnectionCostWarnings.Roaming })
            {
                if (!newWarnings.HasFlag(kind))
                    continue;

                var alert = new ConnectionCostAlert(kind, cost.NetworkName, Stopped: stop && kind == ConnectionCostWarnings.OverDataLimit);
                if (!alert.Stopped)
                    _log.Warning(alert.Message);
                Raise(AlertRaised, alert);
            }
        }
        catch (Exception ex)
        {
            // 状態の取得や通知先の失敗で、アプリを落とさない
            _log.Warning(Text.Format(CoreStrings.CostWatch_Failed, ex.GetType().Name, ex.Message));
        }
        finally
        {
            _refreshing.Release();
        }
    }

    private bool ShouldStop(ConnectionCost cost) =>
        _settings.Current.StopOnWindowsDataLimit && cost.Warnings.HasFlag(ConnectionCostWarnings.OverDataLimit);

    /// <summary>その動作を、まだ止めていなければ止めることにする。止めるなら true。</summary>
    private bool TryClaimStop(long run)
    {
        lock (_gate)
        {
            if (_disposed || _stoppedRun == run)
                return false;
            _stoppedRun = run;
            return true;
        }
    }

    /// <summary>上限を超えているため停止し、停止したことを知らせる (開始した直後に、最後に取得した状態で止めるとき)。</summary>
    private async Task StopForDataLimitAsync(ConnectionCost cost, long run)
    {
        try
        {
            if (!TryClaimStop(run))
                return;

            _log.Warning(Text.Format(CoreStrings.CostWatch_Stopping, cost.NetworkName));
            // 取り消しまでは同期に行われるため、Worker が通信を始める前に止まる
            var stopping = _worker.StopAsync();
            Raise(AlertRaised, new ConnectionCostAlert(ConnectionCostWarnings.OverDataLimit, cost.NetworkName, Stopped: true));
            await stopping.ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _log.Warning(Text.Format(CoreStrings.CostWatch_Failed, ex.GetType().Name, ex.Message));
        }
    }

    /// <summary>
    /// 取得した状態を <see cref="Current"/> にする。<paramref name="networkChanges"/> は、取り始めた時点の接続の変化の回数。
    /// Dispose したあとなら何もせず false を返す。
    /// </summary>
    private bool UpdateCurrent(ConnectionCost? cost, long networkChanges)
    {
        lock (_gate)
        {
            if (_disposed)
                return false;

            _currentNetworkChanges = networkChanges;
            if (_current == cost)
                return true;
            _current = cost;
        }

        Raise(Changed, EventArgs.Empty);
        return true;
    }

    private void Raise<T>(EventHandler<T>? handler, T args)
    {
        try
        {
            handler?.Invoke(this, args);
        }
        catch (Exception ex)
        {
            // 通知先 (画面など) の不具合で、状態の確認を止めない
            _log.Error(Text.Format(CoreStrings.CostWatch_Failed, ex.GetType().Name, ex.Message));
        }
    }

    private void Raise(EventHandler? handler, EventArgs args)
    {
        try
        {
            handler?.Invoke(this, args);
        }
        catch (Exception ex)
        {
            _log.Error(Text.Format(CoreStrings.CostWatch_Failed, ex.GetType().Name, ex.Message));
        }
    }
}
