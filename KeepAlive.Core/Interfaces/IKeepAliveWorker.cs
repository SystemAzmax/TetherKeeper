using KeepAlive.Core.Models;

namespace KeepAlive.Core.Interfaces;

/// <summary>
/// 設定間隔でキープアライブ通信を繰り返すバックグラウンド処理。
/// <see cref="AppSettings.AutoStopAt"/> が設定されていれば、その日時に自動で停止する。
/// <see cref="AppSettings.WeeklyStopEnabled"/> がオンなら、毎週決まった曜日・時刻に自動で停止する。
/// <see cref="AppSettings.DataLimitMegabytes"/> が設定されていれば、通信量の累計 (<see cref="IDataUsageTracker"/>) が
/// 上限に達したときに自動で停止し、達している間は <see cref="Start"/> しても開始しない。
/// </summary>
public interface IKeepAliveWorker
{
    bool IsRunning { get; }

    /// <summary>
    /// 動作中なら、今の動作 (開始から停止まで) の番号。開始するたびに新しい番号になる。停止中は null。
    /// 開始・停止の通知 (<see cref="StateChanged"/>) が、どの動作のものかを見分けるのに使う
    /// (停止の通知は停止の処理を終えてから出るため、次の開始より後に届くことがある)。
    /// </summary>
    long? CurrentRunId { get; }

    KeepAliveStatistics Statistics { get; }

    /// <summary>次回の実行予定時刻。停止中は null。</summary>
    DateTimeOffset? NextRunAt { get; }

    /// <summary>実行状態 (<see cref="IsRunning"/>) が変化した。</summary>
    event EventHandler? StateChanged;

    /// <summary>通信が 1 回完了した。バックグラウンドスレッドから発火する。</summary>
    event EventHandler<KeepAliveResult>? ResultReceived;

    /// <summary>
    /// 自動停止の条件 (日時の予約、毎週の自動停止、通信量の上限) で停止した。停止の処理を終えてから発火する。
    /// バックグラウンドスレッドから発火する。
    /// </summary>
    event EventHandler<AutoStopReason>? AutoStopped;

    void Start();

    Task StopAsync();

    /// <summary>待機中であれば次回実行を前倒しする。</summary>
    void TriggerNow();

    void ResetStatistics();
}
