using System.Globalization;
using KeepAlive.Core.Models;
using KeepAlive.Core.Services;

namespace KeepAlive.Tests.Services;

/// <summary>
/// 起動のいちばん初めに設定ファイルから表示言語を読む処理 (Windows 版と macOS 版で共通)。
/// 表示言語を変える <see cref="AppLanguageStartup.Apply"/> は、ほかのテストの文言に影響するため、ここでは確かめない。
/// </summary>
public sealed class AppLanguageStartupTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "KeepAliveTests", Guid.NewGuid().ToString("N"));

    private string FilePath => Path.Combine(_directory, "settings.json");

    public AppLanguageStartupTests() => Directory.CreateDirectory(_directory);

    public void Dispose()
    {
        if (Directory.Exists(_directory))
            Directory.Delete(_directory, recursive: true);
    }

    [Fact]
    public void ReadSavedLanguage_ReturnsLanguage()
    {
        File.WriteAllText(FilePath, """{ "Language": "ja", "IntervalSeconds": 30 }""");

        Assert.Equal("ja", AppLanguageStartup.ReadSavedLanguage(FilePath));
    }

    [Fact]
    public void ReadSavedLanguage_ReturnsNull_WhenFileMissing()
    {
        Assert.Null(AppLanguageStartup.ReadSavedLanguage(FilePath));
    }

    [Theory]
    [InlineData("""{ "IntervalSeconds": 30 }""")]
    [InlineData("""{ "Language": 1 }""")]
    [InlineData("""[ "ja" ]""")]
    [InlineData("{ broken")]
    public void ReadSavedLanguage_ReturnsNull_WhenLanguageCannotBeRead(string json)
    {
        File.WriteAllText(FilePath, json);

        Assert.Null(AppLanguageStartup.ReadSavedLanguage(FilePath));
    }

    [Theory]
    [InlineData("""{ "Theme": "Dark" }""", AppThemeMode.Dark)]
    [InlineData("""{ "Theme": "light" }""", AppThemeMode.Light)]
    [InlineData("""{ "Theme": "Purple" }""", AppThemeMode.System)]
    [InlineData("""{ "Theme": "9" }""", AppThemeMode.System)]
    [InlineData("""{ "Language": "ja" }""", AppThemeMode.System)]
    [InlineData("broken", AppThemeMode.System)]
    public void ReadSavedTheme_ReturnsTheme_OrSystem(string json, AppThemeMode expected)
    {
        File.WriteAllText(FilePath, json);

        Assert.Equal(expected, AppLanguageStartup.ReadSavedTheme(FilePath));
    }

    [Fact]
    public void ReadSavedTheme_ReturnsSystem_WhenFileMissing()
    {
        Assert.Equal(AppThemeMode.System, AppLanguageStartup.ReadSavedTheme(FilePath));
    }

    [Theory]
    [InlineData("", "", "ja-JP", false)]
    [InlineData("ja", "", "ja-JP", false)]   // Windows が日本語なら、「日本語」は今の表示と同じ
    [InlineData("en", "", "ja-JP", true)]
    [InlineData("", "en", "ja-JP", true)]    // 起動時は English、Windows に合わせると日本語になる
    [InlineData("en", "en", "ja-JP", false)] // 選び直して元に戻した
    [InlineData("", "", "fr-FR", false)]
    [InlineData("en", "", "fr-FR", false)]   // 用意していない言語の Windows では、既定の English と同じ
    [InlineData("ja", "", "fr-FR", true)]
    [InlineData("", "", "en-US", false)]
    [InlineData("ja", "", "en-US", true)]    // Windows が英語なら、「日本語」で切り替わる
    [InlineData("", "ja", "en-US", true)]    // 起動時は日本語、Windows に合わせると英語になる
    [InlineData("JA", "ja", "en-US", false)] // 大文字でも同じ言語
    [InlineData("en", "EN", "ja-JP", false)]
    [InlineData("ja-JP", "", "en-US", false)] // 用意していないコード (地域付き) は、Windows に合わせるのと同じ
    public void IsRestartRequired_ComparesEffectiveLanguages(string selected, string startup, string system, bool expected)
    {
        Assert.Equal(expected, AppLanguageStartup.IsRestartRequired(selected, startup, CultureInfo.GetCultureInfo(system)));
    }
}
