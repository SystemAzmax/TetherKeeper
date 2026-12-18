using KeepAlive.Core.Models;

namespace TetherKeeper.Services;

/// <summary>
/// 設定のテーマ (<see cref="AppSettings.Theme"/>) を画面に反映する。
/// MAUI の <see cref="Application.UserAppTheme"/> を変えると、開いているウィンドウの中身と
/// <c>AppThemeBinding</c> の色が、すぐに切り替わる。
/// </summary>
public static class AppThemeApplier
{
    public static void Apply(AppThemeMode theme)
    {
        if (Application.Current is not { } app)
            return;

        app.UserAppTheme = theme switch
        {
            AppThemeMode.Light => AppTheme.Light,
            AppThemeMode.Dark => AppTheme.Dark,
            _ => AppTheme.Unspecified, // Windows の設定に合わせる
        };
    }
}
