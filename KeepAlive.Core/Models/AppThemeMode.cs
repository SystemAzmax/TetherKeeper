namespace KeepAlive.Core.Models;

/// <summary>画面のテーマ (外観)。設定 (<see cref="AppSettings.Theme"/>) に名前で保存する。</summary>
public enum AppThemeMode
{
    /// <summary>Windows の設定に合わせる。</summary>
    System,

    /// <summary>ライト。</summary>
    Light,

    /// <summary>ダーク。</summary>
    Dark,
}
