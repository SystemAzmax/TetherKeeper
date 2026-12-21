using KeepAlive.Core.Interfaces;
using KeepAlive.Core.Models;
using KeepAlive.Core.Services;

namespace KeepAlive.Tests.Services;

/// <summary>
/// 設定の画面の「外観」と「言語」の状態と保存 (<see cref="AppearanceSettingsModel"/>)。
/// UI スレッドへ送る処理は、その場で動かす。
/// </summary>
public sealed class AppearanceSettingsModelTests
{
    /// <summary>起動したときの言語は日本語とみなす (日本語以外を選ぶと、起動し直しが要る)。</summary>
    private static bool IsRestartRequired(string? code) => !string.Equals(code, "ja", StringComparison.OrdinalIgnoreCase);

    private static AppearanceSettingsModel Create(ControllableSettingsService settings) =>
        new(settings, TestHelpers.CreateLogService(), action => action(), reason => $"failed: {reason}", IsRestartRequired);

    [Fact]
    public void Constructor_ReadsSavedValues_WithoutSaving()
    {
        var settings = new ControllableSettingsService(new AppSettings { Theme = AppThemeMode.Dark, Language = "ja" });

        var model = Create(settings);

        Assert.Equal(AppThemeMode.Dark, model.Theme);
        Assert.Equal("ja", model.Language);
        Assert.False(model.IsLanguageRestartRequired);
        Assert.Equal(0, settings.UpdateCount);
    }

    [Fact]
    public async Task SelectTheme_AppliesAndSaves_AndIgnoresSameTheme()
    {
        var settings = new ControllableSettingsService(new AppSettings());
        var model = Create(settings);
        var applied = new List<AppThemeMode>();
        model.ThemeApplied += (_, theme) => applied.Add(theme);

        model.SelectTheme(AppThemeMode.Dark);
        model.SelectTheme(AppThemeMode.Dark);
        await model.WaitBeforeRestartAsync();

        Assert.Equal([AppThemeMode.Dark], applied);
        Assert.Equal(AppThemeMode.Dark, settings.Current.Theme);
        Assert.Equal(1, settings.UpdateCount);
    }

    [Fact]
    public async Task Saves_InSelectedOrder_EvenIfFirstSaveIsSlow()
    {
        var settings = new ControllableSettingsService(new AppSettings());
        var model = Create(settings);
        var firstSave = settings.HoldNextUpdate();

        model.SelectTheme(AppThemeMode.Light);
        model.SelectTheme(AppThemeMode.Dark);
        firstSave.SetResult();
        await model.WaitBeforeRestartAsync();

        Assert.Equal(AppThemeMode.Dark, settings.Current.Theme);
        Assert.Equal([AppThemeMode.Light, AppThemeMode.Dark], settings.SavedThemes);
    }

    [Fact]
    public async Task ThemeSaveFailure_RevertsThemeAndShowsError()
    {
        var settings = new ControllableSettingsService(new AppSettings { Theme = AppThemeMode.Light });
        var model = Create(settings);
        var applied = new List<AppThemeMode>();
        model.ThemeApplied += (_, theme) => applied.Add(theme);
        settings.FailNext("locked");

        model.SelectTheme(AppThemeMode.Dark);
        await model.WaitBeforeRestartAsync();

        Assert.Equal(AppThemeMode.Light, model.Theme);
        Assert.Equal([AppThemeMode.Dark, AppThemeMode.Light], applied);
        Assert.Equal("failed: locked", model.ErrorText);
    }

    [Fact]
    public async Task SaveFailure_DoesNotRevert_WhenSelectedAgainAfterwards()
    {
        var settings = new ControllableSettingsService(new AppSettings { Theme = AppThemeMode.System });
        var model = Create(settings);
        settings.FailNext("locked");
        var firstSave = settings.HoldNextUpdate();

        model.SelectTheme(AppThemeMode.Light); // 失敗する
        model.SelectTheme(AppThemeMode.Dark);  // 成功する
        firstSave.SetResult();
        await model.WaitBeforeRestartAsync();

        Assert.Equal(AppThemeMode.Dark, model.Theme);
        Assert.Equal(AppThemeMode.Dark, settings.Current.Theme);
        Assert.Equal(string.Empty, model.ErrorText); // テーマの保存が成功したので、テーマの失敗は消える
    }

    [Fact]
    public async Task LanguageSaveFailure_RevertsLanguageAndNotice()
    {
        var settings = new ControllableSettingsService(new AppSettings { Language = "ja" });
        var model = Create(settings);
        settings.FailNext("locked");
        var save = settings.HoldNextUpdate();

        model.SelectLanguage("en");
        Assert.True(model.IsLanguageRestartRequired); // 保存が終わるまでは、選んだ言語で知らせを出す
        save.SetResult();
        var restart = await model.WaitBeforeRestartAsync();

        Assert.False(restart);
        Assert.Equal("ja", model.Language);
        Assert.False(model.IsLanguageRestartRequired);
        Assert.Equal("failed: locked", model.ErrorText);
    }

    [Fact]
    public async Task WaitBeforeRestart_IsFalse_WhenLanguageFailedAndThemeSucceededAfterwards()
    {
        var settings = new ControllableSettingsService(new AppSettings { Language = "ja" });
        var model = Create(settings);
        settings.FailNext("locked");

        model.SelectLanguage("en");          // 失敗する
        model.SelectTheme(AppThemeMode.Dark); // 成功する

        Assert.False(await model.WaitBeforeRestartAsync());
        Assert.Equal("ja", settings.Current.Language);
    }

    [Fact]
    public async Task WaitBeforeRestart_IsTrue_OnlyWhenSavedLanguageChangesDisplay()
    {
        var settings = new ControllableSettingsService(new AppSettings { Language = "ja" });
        var model = Create(settings);

        model.SelectLanguage("en");
        Assert.True(await model.WaitBeforeRestartAsync());

        model.SelectLanguage("ja"); // 起動したときの言語に戻した
        Assert.False(model.IsLanguageRestartRequired);
        Assert.False(await model.WaitBeforeRestartAsync());
    }

    [Fact]
    public async Task Errors_AreKeptPerItem()
    {
        var settings = new ControllableSettingsService(new AppSettings { Language = "ja" });
        var model = Create(settings);
        settings.FailNext("theme locked");

        model.SelectTheme(AppThemeMode.Dark); // 失敗する
        model.SelectLanguage("en");          // 成功しても、テーマの失敗は消さない
        await model.WaitBeforeRestartAsync();
        Assert.Equal("failed: theme locked", model.ErrorText);

        model.SelectTheme(AppThemeMode.Light); // テーマの保存が成功したら消す
        await model.WaitBeforeRestartAsync();
        Assert.Equal(string.Empty, model.ErrorText);
    }

    [Fact]
    public async Task SaveException_IsTreatedAsFailure()
    {
        var settings = new ControllableSettingsService(new AppSettings());
        var model = Create(settings);
        settings.ThrowNext(new IOException("disk"));

        model.SelectTheme(AppThemeMode.Dark);
        await model.WaitBeforeRestartAsync();

        Assert.Equal(AppThemeMode.System, model.Theme);
        Assert.Equal("failed: disk", model.ErrorText);
    }

    [Fact]
    public async Task LaterSaves_Continue_WhenReportingFailureThrows()
    {
        var settings = new ControllableSettingsService(new AppSettings());
        var model = new AppearanceSettingsModel(
            settings, TestHelpers.CreateLogService(), action => action(),
            _ => throw new FormatException("format"), IsRestartRequired);
        settings.FailNext("locked");

        model.SelectTheme(AppThemeMode.Dark);  // 失敗し、知らせる文も作れない
        model.SelectTheme(AppThemeMode.Light); // それでも保存される
        await model.WaitBeforeRestartAsync();

        Assert.Equal(AppThemeMode.Light, settings.Current.Theme);
        Assert.Equal(AppThemeMode.Light, model.Theme);
    }

    [Theory]
    [InlineData("fr", "")]
    [InlineData("JA", "ja")]
    [InlineData(" en ", "en")]
    public void Constructor_TreatsUnsupportedLanguageAsWindowsSetting(string saved, string expected)
    {
        var settings = new ControllableSettingsService(new AppSettings { Language = saved });

        var model = Create(settings);

        Assert.Equal(expected, model.Language);
    }

    [Fact]
    public async Task SelectLanguage_SavesWindowsSetting_WhenUnsupportedLanguageWasSaved()
    {
        var settings = new ControllableSettingsService(new AppSettings { Language = "fr" });
        var model = Create(settings);

        model.SelectLanguage("ja");
        model.SelectLanguage(string.Empty);
        await model.WaitBeforeRestartAsync();

        Assert.Equal(string.Empty, model.Language);
        Assert.Equal(string.Empty, settings.Current.Language);
    }

    [Fact]
    public async Task LanguageSaveFailure_RevertsToWindowsSetting_WhenUnsupportedLanguageWasSaved()
    {
        var settings = new ControllableSettingsService(new AppSettings { Language = "fr" });
        var model = Create(settings);
        settings.FailNext("locked");

        model.SelectLanguage("en"); // 失敗し、保存されている fr に戻そうとする
        await model.WaitBeforeRestartAsync();

        Assert.Equal(string.Empty, model.Language);
        Assert.Equal("failed: locked", model.ErrorText);
    }

    [Fact]
    public async Task RestartDecision_UsesNormalizedLanguage()
    {
        var settings = new ControllableSettingsService(new AppSettings { Language = "FR" });
        var asked = new List<string?>();
        var model = new AppearanceSettingsModel(
            settings, TestHelpers.CreateLogService(), action => action(), reason => reason,
            code => { asked.Add(code); return IsRestartRequired(code); });
        settings.FailNext("locked");

        model.SelectLanguage(" EN ");
        await model.WaitBeforeRestartAsync();

        // 判定に渡すのは、いつも選択肢と同じ形 (小文字か空) にそろえた値
        Assert.All(asked, code => Assert.Equal(AppLanguages.Normalize(code), code));
        Assert.Contains("en", asked);
    }

    /// <summary>
    /// 本番と同じく、UI スレッドへ送った処理を、送った順にあとから動かす。
    /// 保存の失敗の表示と選択を戻す処理が、再起動してよいかの判定より先に動くことを確かめる (指摘 H)。
    /// </summary>
    [Fact]
    public async Task WaitBeforeRestart_DecidesAfterFailureIsShown_WhenUiWorkIsQueued()
    {
        var settings = new ControllableSettingsService(new AppSettings { Language = "ja" });
        var uiQueue = new System.Collections.Concurrent.ConcurrentQueue<Action>();
        var model = new AppearanceSettingsModel(
            settings, TestHelpers.CreateLogService(), uiQueue.Enqueue, reason => $"failed: {reason}", IsRestartRequired);
        settings.FailNext("locked");

        model.SelectLanguage("en");
        var wait = model.WaitBeforeRestartAsync();
        await TestHelpers.WaitUntilAsync(() => uiQueue.Count >= 2);

        // まだ UI スレッドの処理は動いていない
        Assert.Equal("en", model.Language);
        Assert.Equal(string.Empty, model.ErrorText);

        // 1 つ目: 失敗の表示と、選択を戻す処理
        Assert.True(uiQueue.TryDequeue(out var showFailure));
        showFailure();
        Assert.Equal("failed: locked", model.ErrorText);
        Assert.Equal("ja", model.Language);
        Assert.False(wait.IsCompleted);

        // 2 つ目: 再起動してよいかの判定
        Assert.True(uiQueue.TryDequeue(out var decide));
        decide();
        Assert.False(await wait);
        Assert.True(uiQueue.IsEmpty);
    }

    [Fact]
    public void Changed_IsRaised_WhenStateChanges()
    {
        var settings = new ControllableSettingsService(new AppSettings { Language = "ja" });
        var model = Create(settings);
        var count = 0;
        model.Changed += (_, _) => count++;

        model.SelectLanguage("en");

        Assert.True(count > 0);
        Assert.True(model.IsLanguageRestartRequired);
    }

    /// <summary>保存の成否と、保存が終わる時を、テストから決められる ISettingsService。</summary>
    private sealed class ControllableSettingsService(AppSettings settings) : ISettingsService
    {
        private readonly Queue<object> _nextResults = new();
        private TaskCompletionSource? _hold;

        public AppSettings Current { get; private set; } = settings;

        public int UpdateCount { get; private set; }

        public List<AppThemeMode> SavedThemes { get; } = [];

#pragma warning disable CS0067
        public event EventHandler<AppSettings>? SettingsChanged;
#pragma warning restore CS0067

        /// <summary>次の保存を、検証エラーで失敗させる。</summary>
        public void FailNext(string error) => _nextResults.Enqueue(error);

        /// <summary>次の保存で、例外を投げる。</summary>
        public void ThrowNext(Exception exception) => _nextResults.Enqueue(exception);

        /// <summary>次の保存を、返した TaskCompletionSource を完了させるまで止める。</summary>
        public TaskCompletionSource HoldNextUpdate()
        {
            _hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            return _hold;
        }

        public Task<AppSettings> LoadAsync(CancellationToken cancellationToken = default) => Task.FromResult(Current);

        public Task<IReadOnlyList<string>> SaveAsync(AppSettings s, CancellationToken cancellationToken = default) =>
            UpdateAsync(_ => s, cancellationToken);

        public async Task<IReadOnlyList<string>> UpdateAsync(
            Func<AppSettings, AppSettings> update, CancellationToken cancellationToken = default)
        {
            UpdateCount++;
            var result = _nextResults.Count > 0 ? _nextResults.Dequeue() : null;
            if (_hold is { } hold)
            {
                _hold = null;
                await hold.Task;
            }

            switch (result)
            {
                case Exception exception:
                    throw exception;
                case string error:
                    return [error];
            }

            Current = update(Current).Normalize();
            SavedThemes.Add(Current.Theme);
            return [];
        }
    }
}
