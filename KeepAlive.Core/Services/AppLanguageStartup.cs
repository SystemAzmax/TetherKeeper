using System.Globalization;
using System.Text.Json;
using KeepAlive.Core.Models;

namespace KeepAlive.Core.Services;

/// <summary>
/// 設定で選んだ表示言語 (<see cref="AppSettings.Language"/>) を、起動のいちばん初めに反映する。
/// 画面の文言は画面を作るときに読み込むため、設定の読み込み (非同期) を待たずに、設定ファイルから直接読む。
/// Windows 版と macOS 版の両方で使う。
/// </summary>
public static class AppLanguageStartup
{
    /// <summary>
    /// 保存されている言語を反映する。言語が空 (OS の表示言語に合わせる) や読めない場合は何もしない。
    /// </summary>
    /// <param name="settingsFile">設定ファイルのフルパス。</param>
    public static void ApplySavedLanguage(string settingsFile)
    {
        // Windows 版では 2 回呼ばれる (App と MauiProgram)。上書きする前の Windows の表示言語は、初めの 1 回で覚える
        SystemUICulture ??= CultureInfo.CurrentUICulture;
        try
        {
            StartupLanguage = ReadSavedLanguage(settingsFile) ?? string.Empty;
            Apply(StartupLanguage);
        }
        catch (Exception ex)
        {
            // 言語を反映できなくても、OS の表示言語で起動を続ける
            System.Diagnostics.Debug.WriteLine($"AppLanguageStartup: 表示言語を反映できませんでした: {ex}");
        }
    }

    /// <summary>起動したときに設定にあった言語のコード (空は Windows の表示言語に合わせる)。</summary>
    public static string StartupLanguage { get; private set; } = string.Empty;

    /// <summary>アプリの設定で上書きする前の、Windows の表示言語。</summary>
    public static CultureInfo? SystemUICulture { get; private set; }

    /// <summary>
    /// 設定で選んだ言語が、起動したときに表示している言語と違うか (起動し直すと表示の言語が変わるか)。
    /// </summary>
    public static bool IsRestartRequired(string? selectedLanguage) =>
        IsRestartRequired(selectedLanguage, StartupLanguage, SystemUICulture ?? CultureInfo.CurrentUICulture);

    /// <summary>
    /// 選んだ言語と起動したときの言語で、実際に表示される言語が違うか。
    /// 「Windows の設定に合わせる」と、Windows と同じ言語を選んだ場合は、同じとみなす。
    /// </summary>
    public static bool IsRestartRequired(string? selectedLanguage, string? startupLanguage, CultureInfo systemUICulture) =>
        AppLanguages.EffectiveCode(selectedLanguage, systemUICulture) != AppLanguages.EffectiveCode(startupLanguage, systemUICulture);

    /// <summary>
    /// 指定した言語を、このあと作るすべてのスレッドの表示言語にする。用意していない言語なら何もしない。
    /// 数値や日時の書式 (<see cref="CultureInfo.CurrentCulture"/>) は、OS の地域の設定のままにする。
    /// </summary>
    public static void Apply(string? code)
    {
        if (AppLanguages.Resolve(code) is not { } culture)
            return;

        CultureInfo.DefaultThreadCurrentUICulture = culture;
        CultureInfo.CurrentUICulture = culture;
    }

    /// <summary>設定ファイルの Language の値。ファイルが無い、壊れている場合は null。</summary>
    public static string? ReadSavedLanguage(string settingsFile) =>
        ReadSavedString(settingsFile, nameof(AppSettings.Language));

    /// <summary>設定ファイルの Theme の値。ファイルが無い、壊れている、知らない値の場合は <see cref="AppThemeMode.System"/>。</summary>
    public static AppThemeMode ReadSavedTheme(string settingsFile) =>
        Enum.TryParse<AppThemeMode>(ReadSavedString(settingsFile, nameof(AppSettings.Theme)), ignoreCase: true, out var theme)
        && Enum.IsDefined(theme)
            ? theme
            : AppThemeMode.System;

    /// <summary>設定ファイルの文字列の値。ファイルが無い、壊れている場合は null。</summary>
    private static string? ReadSavedString(string settingsFile, string propertyName)
    {
        if (!File.Exists(settingsFile))
            return null;

        try
        {
            using var stream = new FileStream(settingsFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var document = JsonDocument.Parse(stream);
            return document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty(propertyName, out var value)
                && value.ValueKind == JsonValueKind.String
                    ? value.GetString()
                    : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }
}
