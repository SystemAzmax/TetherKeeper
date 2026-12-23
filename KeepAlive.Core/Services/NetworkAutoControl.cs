using KeepAlive.Core.Configuration;
using KeepAlive.Core.Interfaces;
using KeepAlive.Core.Models;

namespace KeepAlive.Core.Services;

/// <summary>
/// 指定したネットワーク (<see cref="AppSettings.AutoControlNetworkNames"/> のどれか) に接続したらキープアライブを開始し、
/// どれにもつながっていなくなったら停止する (<see cref="AppSettings.AutoControlByNetwork"/> がオンのとき)。
/// </summary>
/// <remarks>
/// 指定したネットワークの間で切り替わった場合 (Wi-Fi のテザリングから USB のテザリングへ、など) は、続けて動かす。
/// 接続の「変化」で動く。そのため、接続中に利用者が自分で停止した場合は、つなぎ直すまで自動では開始しない。
/// また、指定したネットワーク以外で利用者が自分で開始した場合も、止めない。
/// 接続の変化の通知は 1 回で何度も来るうえ、Wi-Fi は一瞬切れてすぐつながり直すことがあるため、
/// <see cref="KeepAliveOptions.NetworkChangeDelay"/> だけ落ち着くのを待ってから判定する。
/// </remarks>
public sealed class NetworkAutoControl : IDisposable
{
    private readonly INetworkMonitor _monitor;
    private readonly IKeepAliveWorker _worker;
    private readonly ISettingsService _settings;
    private readonly ILogService _log;
    private readonly TimeProvider _timeProvider;
    private readonly KeepAliveOptions _options;

    private readonly object _gate = new();
    private readonly SemaphoreSlim _evaluating = new(1, 1);
    private ITimer? _delayTimer;
    private bool _activated;
    private bool _disposed;

    /// <summary>前回の判定で、指定したネットワークにつながっていたか。null はまだ判定していない (または設定が変わった)。</summary>
    private bool? _wasConnected;

    /// <summary>前回の判定でつながっていた、指定したネットワークの名前 (停止したときのログと通知に使う)。</summary>
    private string? _connectedName;

    private AppSettings _lastSettings;

    public NetworkAutoControl(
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
        _lastSettings = settings.Current;

        _monitor.NetworksChanged += OnNetworksChanged;
        _settings.SettingsChanged += OnSettingsChanged;
    }

    /// <summary>この OS で使えるか。</summary>
    public bool IsSupported => _monitor.IsSupported;

    /// <summary>
    /// 指定したネットワークのどれにもつながっていなくなったため、キープアライブを停止した。
    /// 引数は、最後につながっていたネットワークの名前。
    /// どのスレッドから発火するかは決まっていない。
    /// </summary>
    public event EventHandler<string>? StoppedByDisconnection;

    /// <summary>
    /// 設定を読み込んだあとに 1 回だけ呼ぶ。今つながっていれば開始し、以降は接続の変化を見る。
    /// 呼ぶまでは、接続が変わっても何もしない (読み込み前の既定の設定で動かないようにするため)。
    /// </summary>
    /// <param name="startIfConnected">
    /// false なら、最初の判定ではつながっているかを覚えるだけで、開始しない。
    /// 起動時の自動開始をすでに試した場合に使う (自動開始が止められたとき、すぐに開始し直して、また止められるのを防ぐため)。
    /// </param>
    public Task ActivateAsync(bool startIfConnected = true)
    {
        lock (_gate)
        {
            if (_activated || _disposed)
                return Task.CompletedTask;
            _activated = true;
            _lastSettings = _settings.Current;
        }

        return EvaluateAsync(startIfConnected);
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
        }

        _monitor.NetworksChanged -= OnNetworksChanged;
        _settings.SettingsChanged -= OnSettingsChanged;
    }

    private void OnNetworksChanged(object? sender, EventArgs e)
    {
        lock (_gate)
        {
            if (!_activated || _disposed || !_settings.Current.AutoControlByNetwork)
                return;

            // 通知が続く間は待ち直し、最後の通知から一定時間たってから 1 回だけ判定する
            _delayTimer?.Dispose();
            _delayTimer = _timeProvider.CreateTimer(
                _ => _ = EvaluateAsync(), null, _options.NetworkChangeDelay, Timeout.InfiniteTimeSpan);
        }
    }

    private void OnSettingsChanged(object? sender, AppSettings settings)
    {
        lock (_gate)
        {
            var previous = _lastSettings;
            _lastSettings = settings;
            if (!_activated || _disposed)
                return;
            if (previous.AutoControlByNetwork == settings.AutoControlByNetwork
                && previous.AutoControlNetworkNames == settings.AutoControlNetworkNames)
                return;

            // オンにしたときは、前回の判定を忘れ、接続中ならすぐに開始する。
            // 一覧だけが変わったときは、今つながっている対象が一覧に残っていれば、前回の判定を保つ
            // (接続中に自分で止めたあと、関係のないネットワークを足しただけで開始し直さないため)。
            // 今つながっている対象を一覧から外したときは、前回の判定を忘れる
            // (前の対象からの「切断」とはみなさず止めない。新しい一覧の対象につながっていれば開始する)
            var enabledChanged = previous.AutoControlByNetwork != settings.AutoControlByNetwork;
            var connectedTargetRemoved = _wasConnected == true && !settings.AutoControlNetworkNames.Contains(_connectedName);
            if (enabledChanged || connectedTargetRemoved)
                _wasConnected = null;
        }

        _ = EvaluateAsync();
    }

    /// <summary>指定したネットワークにつながっているかを調べ、前回から変わっていれば開始・停止する。</summary>
    /// <param name="allowStart">false なら、つながったと判定しても開始しない (判定は覚える)。</param>
    private async Task EvaluateAsync(bool allowStart = true)
    {
        await _evaluating.WaitAsync().ConfigureAwait(false);
        try
        {
            var settings = _settings.Current;
            if (!settings.AutoControlByNetwork || !_monitor.IsSupported)
            {
                lock (_gate) _wasConnected = null;
                return;
            }

            // 複数につながっているときは、設定の一覧で先にあるほうの名前を使う
            var targets = settings.AutoControlNetworkNames;
            var connectedNames = _monitor.GetConnectedNetworks().Select(n => n.Name).ToHashSet(StringComparer.Ordinal);
            var name = targets.FirstOrDefault(connectedNames.Contains);
            var isConnected = name is not null;

            bool? wasConnected;
            string? previousName;
            lock (_gate)
            {
                if (_disposed)
                    return;
                wasConnected = _wasConnected;
                previousName = _connectedName;
                _wasConnected = isConnected;
                _connectedName = name;
            }

            if (isConnected && wasConnected != true)
            {
                if (!allowStart || _worker.IsRunning)
                    return;

                _log.Info(Text.Format(CoreStrings.NetworkControl_Starting, name));
                _worker.Start();
            }
            else if (!isConnected && wasConnected == true && _worker.IsRunning)
            {
                var stoppedName = previousName ?? string.Empty;
                _log.Info(Text.Format(CoreStrings.NetworkControl_Stopping, stoppedName));
                await _worker.StopAsync().ConfigureAwait(false);
                StoppedByDisconnection?.Invoke(this, stoppedName);
            }
        }
        catch (Exception ex)
        {
            // 接続の取得や通知先の失敗で、アプリを落とさない
            _log.Warning(Text.Format(CoreStrings.NetworkControl_Failed, ex.GetType().Name, ex.Message));
        }
        finally
        {
            _evaluating.Release();
        }
    }
}
