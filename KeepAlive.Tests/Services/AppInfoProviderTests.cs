using System.Globalization;
using System.Xml.Linq;
using TetherKeeper.Services;

namespace KeepAlive.Tests.Services;

/// <summary>
/// <see cref="AppInfoProvider"/> のテスト。
/// 「アプリの情報」のボタンが開くページの URL が、このアプリのものになっていることを検証します。
/// アプリのプロジェクトは参照できないため、AppInfoProvider.cs だけをテストのプロジェクトに取り込んでいます。
/// </summary>
public class AppInfoProviderTests
{
    /// <summary>
    /// 使い方ガイドの URL が、このアプリのリポジトリの docs フォルダーにあるファイルを指すことを検証します。
    /// </summary>
    /// <param name="cultureName">表示言語。</param>
    /// <param name="fileName">期待するファイル名。</param>
    [Theory]
    [InlineData("ja-JP", "UserGuide_ja.md")]
    [InlineData("en-US", "UserGuide.md")]
    public void UserGuideUrl_表示言語_リポジトリのdocsフォルダーのガイドを指す(string cultureName, string fileName)
    {
        // Act
        var url = GetInCulture(cultureName, () => AppInfoProvider.UserGuideUrl);

        // Assert
        AssertIsDocument(fileName, url);
    }

    /// <summary>
    /// リリースノートの URL が、このアプリのリポジトリの docs フォルダーにあるファイルを指すことを検証します。
    /// </summary>
    /// <param name="cultureName">表示言語。</param>
    /// <param name="fileName">期待するファイル名。</param>
    [Theory]
    [InlineData("ja-JP", "ReleaseNotes_ja.md")]
    [InlineData("en-US", "ReleaseNotes.md")]
    public void ReleaseNotesUrl_表示言語_リポジトリのdocsフォルダーのリリースノートを指す(string cultureName, string fileName)
    {
        // Act
        var url = GetInCulture(cultureName, () => AppInfoProvider.ReleaseNotesUrl);

        // Assert
        AssertIsDocument(fileName, url);
    }

    /// <summary>
    /// ほかのアプリの URL が、日本語なら開発者のサイト、それ以外ならストアの発行元の一覧になることを検証します。
    /// </summary>
    /// <param name="cultureName">表示言語。</param>
    /// <param name="expected">期待する URL。</param>
    [Theory]
    [InlineData("ja-JP", "https://systemazmax.com/apps/")]
    [InlineData("en-US", "https://apps.microsoft.com/search/publisher?name=%E3%81%82%E3%81%9A%E3%81%BE%E5%B1%8B")]
    public void MoreAppsUrl_表示言語_日本語なら開発者のサイトでそれ以外はストアの一覧を指す(string cultureName, string expected)
    {
        // Act
        var url = GetInCulture(cultureName, () => AppInfoProvider.MoreAppsUrl);

        // Assert
        Assert.Equal(expected, url);
    }

    /// <summary>
    /// ストアの一覧の URL に入る発行元の名前が、マニフェストの発行元の表示名と同じことを検証します。
    /// </summary>
    [Fact]
    public void MoreAppsUrl_日本語以外_マニフェストの発行元の表示名を使う()
    {
        // Arrange
        var manifest = XDocument.Load(TestRepository.GetPath("TetherKeeper/Platforms/Windows/Package.appxmanifest"));
        var publisherName = manifest.Descendants().Single(e => e.Name.LocalName == "PublisherDisplayName").Value;

        // Act
        var url = GetInCulture("en-US", () => AppInfoProvider.MoreAppsUrl);

        // Assert
        Assert.EndsWith($"?name={Uri.EscapeDataString(publisherName)}", url);
    }

    /// <summary>
    /// 評価の画面の URL が、このアプリのストア ID を指すことを検証します。
    /// </summary>
    [Fact]
    public void StoreReviewUrl_ストアID_このアプリの評価の画面を指す()
    {
        Assert.Equal("ms-windows-store://review/?ProductId=9N5C7NTTG20G", AppInfoProvider.StoreReviewUrl);
    }

    private static void AssertIsDocument(string fileName, string url)
    {
        Assert.Equal($"https://github.com/SystemAzmax/TetherKeeper/blob/master/docs/{fileName}", url);
        // 配布済みのアプリも開くため、ファイルの名前や場所を変えたときに気付けるようにする
        Assert.True(File.Exists(TestRepository.GetPath($"docs/{fileName}")), $"docs/{fileName} がありません。");
    }

    private static string GetInCulture(string cultureName, Func<string> getUrl)
    {
        var originalCulture = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(cultureName);
        try
        {
            return getUrl();
        }
        finally
        {
            CultureInfo.CurrentUICulture = originalCulture;
        }
    }
}
