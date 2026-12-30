using KeepAlive.Core.Interfaces;
using TetherKeeper.Services;
using TetherKeeper.ViewModels;

namespace TetherKeeper.Views;

public partial class SettingsPage : ContentPage
{
    private readonly SettingsViewModel _viewModel;
    private readonly ILogService _log;
    private readonly AppExitService _exitService;

    public SettingsPage(SettingsViewModel viewModel, ILogService log, AppExitService exitService)
    {
        InitializeComponent();
        BindingContext = _viewModel = viewModel;
        _log = log;
        _exitService = exitService;
        _viewModel.ThemeChanged += (_, theme) => AppThemeApplier.Apply(theme);
    }

    /// <summary>
    /// 「今すぐ再起動」ボタン。表示言語は、画面を作り直すと文言が混ざるため、アプリを起動し直して切り替える。
    /// 保存していない設定の変更が失われ、動作中のキープアライブも止まるため、確かめてから起動し直す。
    /// </summary>
    private async void OnRestartNowClick(object? sender, EventArgs e)
    {
        try
        {
            var restart = await DisplayAlertAsync(
                AppStrings.Language_RestartTitle,
                AppStrings.Language_RestartMessage,
                AppStrings.Language_RestartConfirm,
                AppStrings.Language_RestartCancel);
            // 選んだ言語の保存が終わってから起動し直す (保存できなかったら、理由は画面に出ている)
            if (restart && await _viewModel.WaitForAppearanceSaveAsync())
                await _exitService.RestartAsync();
        }
        catch (Exception ex)
        {
            // async void のため、例外を外に出すとアプリが落ちる
            _log.Error(Text.Format(AppStrings.Language_RestartFailed, ex.Message));
        }
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await _viewModel.ReloadAsync();
    }

    /// <summary>
    /// 「このアプリについて」ボタンのクリックイベントを処理します。
    /// アプリ名・バージョン・著作権表記をダイアログで表示します。
    /// </summary>
    /// <param name="sender">イベント発生元。</param>
    /// <param name="e">イベント引数。</param>
    private async void OnAboutButtonClick(object? sender, EventArgs e)
    {
        await ShowMessageAsync(
            Text.Format(AppStrings.About_Title, AppInfoProvider.GetProductName()),
            AppInfoProvider.CreateAboutMessage());
    }

    /// <summary>
    /// 「ライセンス情報」ボタンのクリックイベントを処理します。
    /// 使用しているソフトウェアのライセンス表示のファイルを、既定のアプリで開きます。
    /// </summary>
    /// <param name="sender">イベント発生元。</param>
    /// <param name="e">イベント引数。</param>
    private async void OnThirdPartyNoticesButtonClick(object? sender, EventArgs e)
    {
        var path = AppInfoProvider.ThirdPartyNoticesPath;
        try
        {
            System.Diagnostics.Process.Start(
                new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            _log.Error(Text.Format(AppStrings.Licenses_OpenFailedLog, ex.Message));
            await ShowMessageAsync(
                AppStrings.Settings_Licenses,
                Text.Format(AppStrings.Licenses_OpenFailed, path, ex.Message));
        }
    }

    /// <summary>
    /// 「使い方」ボタンのクリックイベントを処理します。
    /// 表示言語の使い方ガイドを、既定のブラウザーで開きます。
    /// </summary>
    /// <param name="sender">イベント発生元。</param>
    /// <param name="e">イベント引数。</param>
    private async void OnUserGuideButtonClick(object? sender, EventArgs e)
    {
        await OpenPageAsync(
            AppInfoProvider.UserGuideUrl,
            AppStrings.Settings_UserGuide,
            AppStrings.UserGuide_OpenFailed,
            AppStrings.UserGuide_OpenFailedLog);
    }

    /// <summary>
    /// 「リリースノート」ボタンのクリックイベントを処理します。
    /// 表示言語のリリースノートを、既定のブラウザーで開きます。
    /// </summary>
    /// <param name="sender">イベント発生元。</param>
    /// <param name="e">イベント引数。</param>
    private async void OnReleaseNotesButtonClick(object? sender, EventArgs e)
    {
        await OpenPageAsync(
            AppInfoProvider.ReleaseNotesUrl,
            AppStrings.Settings_ReleaseNotes,
            AppStrings.ReleaseNotes_OpenFailed,
            AppStrings.ReleaseNotes_OpenFailedLog);
    }

    /// <summary>
    /// 「ほかのアプリ」ボタンのクリックイベントを処理します。
    /// 開発者のほかのアプリを紹介するページを、既定のブラウザーで開きます。
    /// </summary>
    /// <param name="sender">イベント発生元。</param>
    /// <param name="e">イベント引数。</param>
    private async void OnMoreAppsButtonClick(object? sender, EventArgs e)
    {
        await OpenPageAsync(
            AppInfoProvider.MoreAppsUrl,
            AppStrings.Settings_MoreApps,
            AppStrings.MoreApps_OpenFailed,
            AppStrings.MoreApps_OpenFailedLog);
    }

    /// <summary>
    /// 「アプリを評価する」ボタンのクリックイベントを処理します。
    /// Microsoft Store の、このアプリの評価とレビューの画面を開きます。
    /// </summary>
    /// <param name="sender">イベント発生元。</param>
    /// <param name="e">イベント引数。</param>
    private async void OnRateAppButtonClick(object? sender, EventArgs e)
    {
        await OpenPageAsync(
            AppInfoProvider.StoreReviewUrl,
            AppStrings.Settings_RateApp,
            AppStrings.RateApp_OpenFailed,
            AppStrings.RateApp_OpenFailedLog);
    }

    /// <summary>
    /// ページを、既定のブラウザーか Microsoft Store アプリで開きます。
    /// 開けなかったときは、ログに書いて、メッセージを表示します。
    /// </summary>
    /// <param name="url">開くページの URL。AppInfoProvider が作ったものだけを渡します。</param>
    /// <param name="title">メッセージのタイトル（ボタンの名前）。</param>
    /// <param name="openFailedFormat">開けなかったときのメッセージの書式。{0} に URL、{1} に理由が入ります。</param>
    /// <param name="openFailedLogFormat">開けなかったときのログの書式。{0} に理由が入ります。</param>
    /// <returns>開き終えるか、メッセージのダイアログを閉じるまで待つタスク。</returns>
    private async Task OpenPageAsync(string url, string title, string openFailedFormat, string openFailedLogFormat)
    {
        try
        {
            System.Diagnostics.Process.Start(
                new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            _log.Error(Text.Format(openFailedLogFormat, ex.Message));
            await ShowMessageAsync(title, Text.Format(openFailedFormat, url, ex.Message));
        }
    }

    /// <summary>
    /// タイトルと本文を設定したダイアログを、OK ボタン付きで表示します。
    /// </summary>
    /// <param name="title">ダイアログのタイトル。</param>
    /// <param name="message">ダイアログの本文。</param>
    /// <returns>ダイアログを閉じるまで待つタスク。</returns>
    private async Task ShowMessageAsync(string title, string message)
    {
        try
        {
            await DisplayAlertAsync(title, message, AppStrings.Common_OK);
        }
        catch (Exception)
        {
            // ほかのダイアログを表示中などで表示できないときは、何もしない
            // (async void から呼ばれるため、例外を外に出すとアプリが落ちる)
        }
    }
}
