using KeepAlive.Core.Interfaces;
using KeepAlive.Core.Models;

namespace KeepAlive.Core.Services;

/// <summary>
/// 設定の画面の「外観」と「言語」の状態と保存。画面 (ViewModel) から分けて、テストできるようにしている。
/// <list type="bullet">
/// <item>テーマと表示の言語は、選んだらすぐに保存する (「保存」ボタンの対象外)。保存は選んだ順に 1 つずつ行う</item>
/// <item>保存できなかったら、その項目の選択を保存されている値に戻し、理由を <see cref="ErrorText"/> に出す。
/// ただし、そのあとに同じ項目を選び直していたら、新しいほうの保存を正として戻さない</item>
/// <item>失敗の理由はテーマと言語で別々に持ち、同じ項目の保存が成功したときに消す</item>
/// </list>
/// 状態の変更と <see cref="Changed"/> は、UI スレッド (<c>postToUi</c> で送った先) で行う。
/// </summary>
public sealed class AppearanceSettingsModel
{
    private readonly ISettingsService _settings;
    private readonly ILogService _log;
    private readonly Action<Action> _postToUi;
    private readonly Func<string, string> _formatSaveError;
    private readonly Func<string?, bool> _isRestartRequired;

    /// <summary>最後の保存。例外で終わらない (終わると、あとの保存がすべて止まるため)。</summary>
    private Task _lastSave = Task.CompletedTask;

    private int _themeRequest;
    private int _languageRequest;
    private string _themeError = string.Empty;
    private string _languageError = string.Empty;

    /// <param name="settings">設定。初めの値は <see cref="ISettingsService.Current"/> から読む (保存はしない)。</param>
    /// <param name="log">保存できなかったときに残すログ。</param>
    /// <param name="postToUi">処理を UI スレッドで動かす (テストではその場で動かす)。</param>
    /// <param name="formatSaveError">保存できなかった理由から、画面に出す文を作る。</param>
    /// <param name="isRestartRequired">
    /// 言語のコードを渡すと、起動し直すと表示の言語が変わるかを返す (既定は <see cref="AppLanguageStartup.IsRestartRequired(string?)"/>)。
    /// </param>
    public AppearanceSettingsModel(
        ISettingsService settings,
        ILogService log,
        Action<Action> postToUi,
        Func<string, string> formatSaveError,
        Func<string?, bool>? isRestartRequired = null)
    {
        _settings = settings;
        _log = log;
        _postToUi = postToUi;
        _formatSaveError = formatSaveError;
        _isRestartRequired = isRestartRequired ?? AppLanguageStartup.IsRestartRequired;

        Theme = settings.Current.Theme;
        // 用意していない言語 (設定ファイルを手で書き換えたときなど) は、画面の選択肢と同じく「Windows の設定に合わせる」として扱う
        Language = NormalizeLanguage(settings.Current.Language);
        IsLanguageRestartRequired = _isRestartRequired(Language);
    }

    /// <summary>選んでいるテーマ。</summary>
    public AppThemeMode Theme { get; private set; }

    /// <summary>選んでいる表示の言語のコード (空は Windows の設定に合わせる)。</summary>
    public string Language { get; private set; }

    /// <summary>選んだ言語が、今の表示と違う (起動し直すと切り替わる) か。知らせと「今すぐ再起動」を出す。</summary>
    public bool IsLanguageRestartRequired { get; private set; }

    /// <summary>保存できなかったときの理由 (テーマと言語の分を改行でつなぐ)。無ければ空。</summary>
    public string ErrorText =>
        string.Join(Environment.NewLine, new[] { _themeError, _languageError }.Where(e => e.Length > 0));

    /// <summary>状態 (選択、知らせ、失敗の理由) が変わった。</summary>
    public event EventHandler? Changed;

    /// <summary>テーマを画面に反映する (選んだとき、保存できずに戻したとき)。</summary>
    public event EventHandler<AppThemeMode>? ThemeApplied;

    /// <summary>テーマを選ぶ。すぐに画面に反映して保存する。</summary>
    public void SelectTheme(AppThemeMode theme)
    {
        if (theme == Theme)
            return;

        Theme = theme;
        ThemeApplied?.Invoke(this, theme);
        Changed?.Invoke(this, EventArgs.Empty);

        var request = ++_themeRequest;
        Enqueue(
            current => current with { Theme = theme },
            onSucceeded: () => SetThemeError(string.Empty),
            onFailed: message =>
            {
                SetThemeError(message);
                if (request == _themeRequest)
                    RevertTheme();
            });
    }

    /// <summary>表示の言語を選ぶ。すぐに保存する。画面の文言は、起動し直すと切り替わる。</summary>
    public void SelectLanguage(string code)
    {
        code = NormalizeLanguage(code);
        if (string.Equals(code, Language, StringComparison.OrdinalIgnoreCase))
            return;

        SetLanguage(code);

        var request = ++_languageRequest;
        Enqueue(
            current => current with { Language = code },
            onSucceeded: () => SetLanguageError(string.Empty),
            onFailed: message =>
            {
                SetLanguageError(message);
                if (request == _languageRequest)
                    SetLanguage(_settings.Current.Language);
            });
    }

    /// <summary>
    /// 「今すぐ再起動」の前に、保存が終わるのを待ち、起動し直してよいかを返す。
    /// 選んでいる言語が保存されていて、起動し直すと表示の言語が変わるときだけ true。
    /// 保存の失敗を画面に出す処理 (UI スレッドへ送ったもの) より後に判定するので、false のときは、理由がもう画面に出ている。
    /// </summary>
    public async Task<bool> WaitBeforeRestartAsync()
    {
        await _lastSave;

        var result = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _postToUi(() =>
        {
            var saved = _settings.Current.Language;
            result.TrySetResult(
                string.Equals(saved, Language, StringComparison.OrdinalIgnoreCase) && _isRestartRequired(saved));
        });
        return await result.Task;
    }

    private void Enqueue(Func<AppSettings, AppSettings> update, Action onSucceeded, Action<string> onFailed)
    {
        var previous = _lastSave;
        _lastSave = SaveAfterAsync(previous, update, onSucceeded, onFailed);
    }

    private async Task SaveAfterAsync(
        Task previous, Func<AppSettings, AppSettings> update, Action onSucceeded, Action<string> onFailed)
    {
        try
        {
            await previous;
        }
        catch (Exception)
        {
            // 前の保存は例外で終わらないが、念のため、ここで止めない
        }

        string reason;
        try
        {
            var errors = await _settings.UpdateAsync(update);
            if (errors.Count == 0)
            {
                _postToUi(onSucceeded);
                return;
            }
            reason = string.Join(" ", errors);
        }
        catch (Exception ex)
        {
            reason = ex.Message;
        }

        // 知らせる処理の失敗で、この処理を例外で終わらせない
        var message = reason;
        try
        {
            message = _formatSaveError(reason);
            _log.Error(message);
        }
        catch (Exception)
        {
        }

        _postToUi(() => onFailed(message));
    }

    /// <summary>テーマの選択と画面を、保存されているテーマに戻す。</summary>
    private void RevertTheme()
    {
        var saved = _settings.Current.Theme;
        if (saved == Theme)
            return;
        Theme = saved;
        ThemeApplied?.Invoke(this, saved);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>用意している言語のコードは小文字に、それ以外 (空を含む) は空 (Windows の設定に合わせる) にする。</summary>
    private static string NormalizeLanguage(string? code) =>
        AppLanguages.IsSupported(code?.Trim()) ? code!.Trim().ToLowerInvariant() : string.Empty;

    private void SetLanguage(string code)
    {
        Language = NormalizeLanguage(code);
        IsLanguageRestartRequired = _isRestartRequired(code);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void SetThemeError(string message)
    {
        if (_themeError == message)
            return;
        _themeError = message;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void SetLanguageError(string message)
    {
        if (_languageError == message)
            return;
        _languageError = message;
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
