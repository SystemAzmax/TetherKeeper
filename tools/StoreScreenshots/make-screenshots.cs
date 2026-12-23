#:property TargetFramework=net10.0-windows
#:property UseWPF=true
#:property PublishAot=false
#:property Nullable=enable

// Microsoft Store の登録情報に載せるスクリーンショット（1920 × 1080 の PNG）を作るスクリプト。
//
// ビルドしたアプリ（パッケージなしの exe）を、サンプルの設定・履歴・通信量で起動し、
// このスクリプトが描いた背景（図形と説明文）の上に本物のウィンドウとトレイのメニューを重ねて、画面ごと撮る。
// 写真・外部の素材・個人のパスは使わない。Ping は実際に送信先（1.1.1.1）へ送る。
// モニター画面には PC が今つないでいる接続の名前が写るので、Windows サンドボックスで接続の名前を「iPhone」にして撮る
// （手順は docs/BuildGuide.md の「ストア登録情報のスクリーンショット」）。
//
// 使い方（.NET 10 SDK のファイルベース実行。リポジトリのルートで実行する）:
//   dotnet build TetherKeeper/TetherKeeper.csproj -f net10.0-windows10.0.19041.0
//   dotnet run tools/StoreScreenshots/make-screenshots.cs -- [出力フォルダ]
//
// 出力: <出力フォルダ>（既定は artifacts/store-screenshots）の ja-JP と en-US に、01～05 の PNG を作る。
//
// 注意:
// - 撮っている間（1 言語あたり 40 秒ほど）、メインのモニターの右下の 1920 × 1080 に背景のウィンドウを最前面で出し、
//   マウスのカーソルを動かす。撮り終わるまで、マウスとキーボードに触らない。
//   右下にするのは、トレイのメニューを（本物の通知領域と同じく）上に開かせるため。
// - メインのモニターは 1920 × 1080 以上で、拡大率が 100% であることを想定している
//   （拡大率が大きいと、ウィンドウの中身が収まらなくなる）。
// - アプリのデータのフォルダ（%LOCALAPPDATA%\TetherKeeper）は、撮る前に退避し、撮り終わったら元に戻す。
//   途中で止まって戻らなかった場合は、TetherKeeper.store-screenshots-backup を TetherKeeper に名前を変えて戻す。
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Path = System.IO.Path;

// 画面の座標を物理ピクセルで扱うため、WPF の初期化より前に DPI 対応 (Per Monitor v2) にする
Native.SetProcessDpiAwarenessContext(new IntPtr(-4));

string outDir = Path.GetFullPath(args.FirstOrDefault() ?? Path.Combine("artifacts", "store-screenshots"));
string exePath = Path.GetFullPath(Path.Combine("TetherKeeper", "bin", "Debug", "net10.0-windows10.0.19041.0", "win-x64", "TetherKeeper.exe"));
if (!File.Exists(exePath))
{
    Console.Error.WriteLine($"アプリが見つかりません。リポジトリのルートで、先にビルドしてください: {exePath}");
    return 1;
}

if (Process.GetProcessesByName("TetherKeeper").Length > 0)
{
    Console.Error.WriteLine("TetherKeeper が動いています。終了してから実行してください。");
    return 1;
}

string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
string dataDir = Path.Combine(localAppData, "TetherKeeper");
string backupDir = Path.Combine(localAppData, "TetherKeeper.store-screenshots-backup");
if (Directory.Exists(backupDir))
{
    Console.Error.WriteLine($"前回の退避が残っています。中身を確かめて、元に戻すか消してから実行してください: {backupDir}");
    return 1;
}

int exitCode = 0;
bool movedData = false;
Native.GetCursorPos(out var originalCursor);
try
{
    if (Directory.Exists(dataDir))
    {
        Directory.Move(dataDir, backupDir);
        movedData = true;
    }

    var thread = new Thread(() =>
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Dispatcher.InvokeAsync(async () =>
        {
            try
            {
                foreach (var language in new[] { ShotLanguage.Japanese, ShotLanguage.English })
                {
                    SampleData.Write(dataDir, language);
                    string dir = Path.Combine(outDir, language.Folder);
                    Directory.CreateDirectory(dir);
                    await new ScreenshotSession(exePath, dir, language).RunAsync();
                }
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex);
                exitCode = 1;
            }
            finally
            {
                app.Shutdown();
            }
        });
        app.Run();
    });
    thread.SetApartmentState(ApartmentState.STA);
    thread.Start();
    thread.Join();
}
finally
{
    foreach (var process in Process.GetProcessesByName("TetherKeeper"))
    {
        process.Kill();
        process.WaitForExit(5000);
    }

    if (Directory.Exists(dataDir))
        Directory.Delete(dataDir, recursive: true);
    if (movedData)
        Directory.Move(backupDir, dataDir);
    Native.SetCursorPos(originalCursor.X, originalCursor.Y);
}

if (exitCode == 0)
    Console.WriteLine($"作りました: {outDir}");
return exitCode;

/// <summary>撮る言語と、その言語の文言。</summary>
sealed record ShotLanguage(
    string Code,
    string Folder,
    string FontFamily,
    string AppName,
    string Start,
    string RunNow,
    string InOneHour,
    string TabMonitor,
    string TabHistory,
    string TabSettings,
    string CsvHeader,
    string CsvSuccess,
    string CsvFailure,
    string TimeoutMessage,
    string DataLimitAnchor,
    string AutoControlAnchor,
    Caption[] Captions)
{
    public static ShotLanguage Japanese { get; } = new(
        "ja", "ja-JP", "Yu Gothic UI", "テザリングキーパー",
        "開始", "今すぐ実行", "1 時間後", "モニター", "履歴", "設定",
        "日時,結果,通信方式,送信先,応答時間(ms),予備,内容", "成功", "失敗", "タイムアウトしました。",
        "Windows がデータの上限を超えたと判断したら停止する",
        "指定したネットワークのどれかに接続したら開始し、どれにもつながっていなくなったら停止する",
        [
            new("通信が無いと切れる回線を、\nつないだままに",
                "一定の間隔で小さな通信を送り、テザリングや\nWi-Fi ルーター、モバイル回線のアイドル切断を\n起きにくくします。"),
            new("切れやすい時間帯が\nひと目でわかる",
                "通信の失敗を時間帯ごとに集計します。\n結果は CSV に書き出せます。"),
            new("間隔と通信量を\n自由に設定",
                "実行間隔に合わせて、通信量の目安を表示します。\n通信量の上限で止めるほか、Windows が判断した\nデータの上限やローミングも知らせます。"),
            new("タスクトレイから\nすぐに操作",
                "常駐したまま、トレイのメニューから\n開始・停止や自動停止の予約が\nできます。"),
            new("テザリングにつないだら\n自動で開始",
                "指定したネットワークに接続したら開始し、\nどれにもつながっていなくなったら停止します。\nWi-Fi と USB のテザリングなど、複数指定できます。"),
        ]);

    public static ShotLanguage English { get; } = new(
        "en", "en-US", "Segoe UI", "TetherKeeper",
        "Start", "Run now", "In 1 hour", "Monitor", "History", "Settings",
        "Time,Result,Method,Destination,Response time (ms),Fallback,Details", "Succeeded", "Failed", "Request timed out.",
        "Stop when Windows reports that the data limit is exceeded",
        "Start when connected to any of the specified networks and stop when connected to none of them",
        [
            new("Keep idle connections\nfrom dropping",
                "Sends a small amount of traffic at regular intervals to help prevent idle disconnections on tethering, Wi-Fi routers, and mobile connections."),
            new("See when failures\nhappen",
                "Failures are counted by time of day, and the results can be exported to CSV."),
            new("Set the interval and\nwatch data usage",
                "The estimated data usage is shown for the interval you choose. Stop at a data limit, and get notified when Windows reports that you're near or over your data limit, or roaming."),
            new("Control it from the\nnotification area",
                "Start, stop, and schedule an automatic stop from the tray menu while the app runs in the background."),
            new("Start automatically\non your hotspot",
                "Starts when you connect to a specified network and stops when you're connected to none of them. Add more than one, such as Wi-Fi and USB tethering."),
        ]);
}

sealed record Caption(string Title, string Body);

/// <summary>アプリに読ませるサンプルのデータ（設定、通信量、7 日分の履歴）。</summary>
static class SampleData
{
    public static void Write(string dataDir, ShotLanguage language)
    {
        if (Directory.Exists(dataDir))
            Directory.Delete(dataDir, recursive: true);
        Directory.CreateDirectory(dataDir);

        var settings = new Dictionary<string, object?>
        {
            ["Language"] = language.Code,
            ["Method"] = "Ping",
            ["FallbackMethod"] = "HttpHead",
            ["IntervalSeconds"] = 30,
            ["TimeoutMilliseconds"] = 3000,
            ["PingHost"] = "1.1.1.1",
            ["HttpUrl"] = "http://www.msftconnecttest.com/connecttest.txt",
            ["TcpHost"] = "1.1.1.1",
            ["TcpPort"] = 443,
            ["StartOnLaunch"] = false,
            ["LaunchAtLogin"] = false,
            ["DataLimitMegabytes"] = 100,
            ["NotifyOnFailure"] = true,
            ["FailureThreshold"] = 3,
            ["PreventSleepWhileRunning"] = true,
            ["StopOnWindowsDataLimit"] = true,
            ["NotifyOnConnectionCost"] = true,
            // 撮る PC の接続の名前を「iPhone」にしておくと、起動したときに自動で開始する
            ["AutoControlByNetwork"] = true,
            ["AutoControlNetworkNames"] = new[] { "iPhone", "iPhone USB" },
        };
        var json = new JsonSerializerOptions { WriteIndented = true };
        File.WriteAllText(Path.Combine(dataDir, "settings.json"), JsonSerializer.Serialize(settings, json));

        var now = DateTimeOffset.Now;
        File.WriteAllText(
            Path.Combine(dataDir, "data-usage.json"),
            JsonSerializer.Serialize(new { TotalBytes = 2_154_880L, Since = now.AddDays(-6).Date }, json));

        WriteHistory(Path.Combine(dataDir, "history"), language, now.DateTime);
    }

    /// <summary>
    /// 毎日 8 時～21 時に 30 秒ごとに Ping を送った履歴。昼休み（12 時台）と夕方に失敗が多めになるようにする。
    /// 同じ画像になるよう、乱数の種は固定する。
    /// </summary>
    private static void WriteHistory(string directory, ShotLanguage language, DateTime now)
    {
        Directory.CreateDirectory(directory);
        var random = new Random(20261202);
        double[] failureRate = new double[24];
        Array.Fill(failureRate, 0.002);
        failureRate[8] = 0.006;
        failureRate[12] = 0.045;
        failureRate[13] = 0.018;
        failureRate[17] = 0.012;
        failureRate[18] = 0.022;
        failureRate[19] = 0.009;

        for (int daysAgo = 6; daysAgo >= 0; daysAgo--)
        {
            var day = now.Date.AddDays(-daysAgo);
            var lines = new List<string> { language.CsvHeader };
            for (var time = day.AddHours(8); time < day.AddHours(21) && time < now.AddMinutes(-2); time = time.AddSeconds(30))
            {
                bool failed = random.NextDouble() < failureRate[time.Hour];
                int elapsed = failed ? 3000 : 18 + random.Next(0, 40) + (random.NextDouble() < 0.05 ? random.Next(40, 160) : 0);
                lines.Add(string.Join(',',
                    time.ToString("yyyy/MM/dd HH:mm:ss", CultureInfo.InvariantCulture),
                    failed ? language.CsvFailure : language.CsvSuccess,
                    "Ping",
                    "1.1.1.1",
                    elapsed.ToString(CultureInfo.InvariantCulture),
                    string.Empty,
                    failed ? language.TimeoutMessage : string.Empty));
            }

            if (lines.Count > 1)
                File.WriteAllLines(Path.Combine(directory, $"TetherKeeper_{day:yyyyMMdd}.csv"), lines, new UTF8Encoding(true));
        }
    }
}

/// <summary>1 つの言語で、アプリを起動して 5 枚を撮る。</summary>
sealed class ScreenshotSession(string exePath, string outDir, ShotLanguage language)
{
    // 撮る範囲の大きさ (物理ピクセル)。場所はメインのモニターの右下 (Stage.OriginX, Stage.OriginY)
    private const int Width = Stage.CanvasWidth;
    private const int Height = Stage.CanvasHeight;

    // アプリのウィンドウの大きさ (論理ピクセル)
    private const int WindowWidth = 500;
    private const int WindowHeight = 940;

    public async Task RunAsync()
    {
        var stage = new Stage(language);
        stage.Show();
        try
        {
            using var process = Process.Start(new ProcessStartInfo(exePath) { UseShellExecute = false })!;
            IntPtr window = await WaitForMainWindowAsync(process);
            // カーソルは、撮る範囲の外 (メインのモニターの左上) に置く
            Native.SetCursorPos(100, 100);

            // 位置を決めてから、拡大率に合わせて大きさを決め直す (別のモニターから移ると拡大率が変わるため)
            int left = Width - 180 - WindowWidth;
            int top = (Height - WindowHeight) / 2;
            PlaceWindow(window, left, top, 1);
            await Task.Delay(800);
            double scale = Native.GetDpiForWindow(window) / 96.0;
            if (scale != 1)
                Console.Error.WriteLine($"メインのモニターの拡大率が {scale:P0} です。100% でないと、ウィンドウが撮る範囲からはみ出すことがあります。");
            PlaceWindow(window, left, top, scale);
            await Task.Delay(800);

            var root = AutomationElement.FromHandle(window);
            // UI オートメーションで押すとキーボードで操作したときのフォーカスの枠が出るため、マウスで押す。
            // 指定したネットワークにつながっていて自動で開始したときは、「開始」が無いので押さない
            if (await TryFindAsync(root, language.Start, attempts: 10) is { } start)
                await ClickAsync(start);
            await Task.Delay(1500);
            await ClickAsync(await FindAsync(root, language.InOneHour));
            for (int i = 0; i < 4; i++)
            {
                await Task.Delay(1500);
                await ClickAsync(await FindAsync(root, language.RunNow));
            }

            await Task.Delay(2000);
            await stage.ShowSceneAsync(0, left - 120, trayIconX: null);
            Capture(Path.Combine(outDir, "01-monitor.png"));

            await ClickAsync(await FindAsync(root, language.TabHistory));
            await Task.Delay(2500);
            await stage.ShowSceneAsync(1, left - 120, trayIconX: null);
            Capture(Path.Combine(outDir, "02-history.png"));

            await ClickAsync(await FindAsync(root, language.TabSettings));
            await Task.Delay(2000);
            // データの上限のスイッチと説明が見えるところまで下げる
            await ScrollUntilAsync(window, root, language.DataLimitAnchor, maxTopFraction: 0.75);
            await stage.ShowSceneAsync(2, left - 120, trayIconX: null);
            Capture(Path.Combine(outDir, "03-settings.png"));

            // 対象のネットワークの一覧が見えるところまで下げる
            await ScrollUntilAsync(window, root, language.AutoControlAnchor, maxTopFraction: 0.27);
            await stage.ShowSceneAsync(4, left - 120, trayIconX: null);
            Capture(Path.Combine(outDir, "05-networks.png"));

            // トレイのメニュー: ウィンドウを左に寄せ、右に描いたトレイのアイコンの位置でメニューを開く
            await ClickAsync(await FindAsync(root, language.TabMonitor));
            int trayLeft = left - 330;
            PlaceWindow(window, trayLeft, top - 30, scale);
            // 右端に近い位置にして、メニューを (本物の通知領域と同じく) 左上に開かせる
            int trayIconX = Width - 240;
            await stage.ShowSceneAsync(3, trayLeft - 120, trayIconX);
            await Task.Delay(1000);
            // メニューはカーソルの位置から上に開くため、タスクバーのすぐ上で開いてアイコンを隠さないようにする
            await OpenTrayMenuAsync(window, trayIconX, Height - Stage.TaskbarHeight - 4);
            Capture(Path.Combine(outDir, "04-tray-menu.png"));
            Native.SendEscape();
            await Task.Delay(500);

            process.Kill();
            await process.WaitForExitAsync();
        }
        finally
        {
            stage.Close();
        }
    }

    private static async Task<IntPtr> WaitForMainWindowAsync(Process process)
    {
        for (int i = 0; i < 300; i++)
        {
            process.Refresh();
            if (process.MainWindowHandle != IntPtr.Zero && Native.IsWindowVisible(process.MainWindowHandle))
            {
                await Task.Delay(1500);
                return process.MainWindowHandle;
            }

            await Task.Delay(100);
        }

        throw new TimeoutException("アプリのウィンドウが出ませんでした。");
    }

    private static void PlaceWindow(IntPtr window, int left, int top, double scale)
    {
        Native.ShowWindow(window, Native.SW_RESTORE);
        Native.SetWindowPos(window, Native.HWND_TOPMOST, Stage.OriginX + left, Stage.OriginY + top,
            (int)Math.Round(WindowWidth * scale), (int)Math.Round(WindowHeight * scale), Native.SWP_SHOWWINDOW);
    }

    private static async Task<AutomationElement> FindAsync(AutomationElement root, string name) =>
        await TryFindAsync(root, name, attempts: 50)
        ?? throw new InvalidOperationException($"画面に「{name}」が見つかりませんでした。");

    private static async Task<AutomationElement?> TryFindAsync(AutomationElement root, string name, int attempts)
    {
        var condition = new PropertyCondition(AutomationElement.NameProperty, name);
        for (int i = 0; i < attempts; i++)
        {
            if (root.FindFirst(TreeScope.Descendants, condition) is { } element)
                return element;
            await Task.Delay(200);
        }

        return null;
    }

    /// <summary>
    /// <paramref name="name"/> の文字の上端が、ウィンドウの上から高さの <paramref name="maxTopFraction"/> 以内に来るまで、
    /// ホイールを 1 段ずつ回す。ページの終わりまで来て、それ以上動かなくなったときも止める。
    /// </summary>
    private static async Task ScrollUntilAsync(IntPtr window, AutomationElement root, string name, double maxTopFraction)
    {
        double? previousTop = null;
        for (int i = 0; i < 40; i++)
        {
            var bounds = AutomationElement.FromHandle(window).Current.BoundingRectangle;
            var target = await FindAsync(root, name);
            // 画面の外やタブの下に隠れている間は位置が空で返るので、位置が分かるときだけ比べる
            var rect = target.Current.BoundingRectangle;
            double? top = rect.IsEmpty || double.IsInfinity(rect.Top) ? null : rect.Top;
            if (top is { } t && (t <= bounds.Top + bounds.Height * maxTopFraction || t == previousTop))
                return;
            previousTop = top;
            await ScrollAsync(window, notches: 1);
        }

        throw new InvalidOperationException($"「{name}」が見えるところまで下げられませんでした。");
    }

    /// <summary>要素の真ん中をマウスで左クリックし、カーソルを撮る範囲の外に戻す。</summary>
    private static async Task ClickAsync(AutomationElement element)
    {
        var bounds = element.Current.BoundingRectangle;
        Native.SetCursorPos((int)(bounds.Left + bounds.Width / 2), (int)(bounds.Top + bounds.Height / 2));
        await Task.Delay(150);
        Native.MouseEvent(Native.MOUSEEVENTF_LEFTDOWN, 0);
        Native.MouseEvent(Native.MOUSEEVENTF_LEFTUP, 0);
        await Task.Delay(150);
        Native.SetCursorPos(100, 100);
    }

    /// <summary>ウィンドウの真ん中で、マウスのホイールを手前に回す。</summary>
    private static async Task ScrollAsync(IntPtr window, int notches)
    {
        var bounds = AutomationElement.FromHandle(window).Current.BoundingRectangle;
        Native.SetCursorPos((int)(bounds.Left + bounds.Width / 2), (int)(bounds.Top + bounds.Height * 0.6));
        for (int i = 0; i < notches; i++)
        {
            await Task.Delay(150);
            Native.MouseEvent(Native.MOUSEEVENTF_WHEEL, -120);
        }

        await Task.Delay(800);
        Native.SetCursorPos(100, 100);
    }

    /// <summary>トレイのアイコンを右クリックしたときと同じメッセージを、通知領域のアイコンのウィンドウに送る。</summary>
    private static async Task OpenTrayMenuAsync(IntPtr appWindow, int x, int y)
    {
        IntPtr trayWindow = Native.FindWindow("TetherKeeper.NotifyIconWindow", null);
        if (trayWindow == IntPtr.Zero)
            throw new InvalidOperationException("通知領域のアイコンのウィンドウが見つかりませんでした。");

        Native.SetCursorPos(Stage.OriginX + x, Stage.OriginY + y);
        Native.SetForegroundWindow(appWindow);
        await Task.Delay(300);
        Native.PostMessage(trayWindow, 0x8000 + 1, new IntPtr(1), new IntPtr(0x0205)); // WM_APP + 1, WM_RBUTTONUP
        for (int i = 0; i < 30; i++)
        {
            await Task.Delay(100);
            if (Native.FindWindow("#32768", null) is var menu && menu != IntPtr.Zero && Native.IsWindowVisible(menu))
            {
                // メニューのフェードインが終わるのを待つ
                await Task.Delay(800);
                return;
            }
        }

        throw new TimeoutException("トレイのメニューが開きませんでした。");
    }

    private static void Capture(string path)
    {
        IntPtr screen = Native.GetDC(IntPtr.Zero);
        IntPtr memory = Native.CreateCompatibleDC(screen);
        IntPtr bitmap = Native.CreateCompatibleBitmap(screen, Width, Height);
        try
        {
            IntPtr old = Native.SelectObject(memory, bitmap);
            Native.BitBlt(memory, 0, 0, Width, Height, screen, Stage.OriginX, Stage.OriginY, Native.SRCCOPY | Native.CAPTUREBLT);
            Native.SelectObject(memory, old);
            var source = Imaging.CreateBitmapSourceFromHBitmap(bitmap, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(new FormatConvertedBitmap(source, PixelFormats.Bgr24, null, 0)));
            using var stream = File.Create(path);
            encoder.Save(stream);
            Console.WriteLine(path);
        }
        finally
        {
            Native.DeleteObject(bitmap);
            Native.DeleteDC(memory);
            Native.ReleaseDC(IntPtr.Zero, screen);
        }
    }
}

/// <summary>撮る範囲に最前面で出す、背景と説明文のウィンドウ。座標は撮る範囲の左上からの物理ピクセル (1920 × 1080) で描く。</summary>
sealed class Stage : Window
{
    public const int TaskbarHeight = 48;
    public const int CanvasWidth = 1920;
    public const int CanvasHeight = 1080;

    /// <summary>撮る範囲の左上 (メインのモニターの右下の角に合わせる)。</summary>
    public static int OriginX { get; } = Native.GetSystemMetrics(0) - CanvasWidth;

    public static int OriginY { get; } = Native.GetSystemMetrics(1) - CanvasHeight;

    private static readonly string AssetDirectory = Path.GetFullPath(Path.Combine("TetherKeeper", "bin", "Debug", "net10.0-windows10.0.19041.0", "win-x64"));

    private readonly ShotLanguage _language;
    private readonly Canvas _canvas = new() { Width = CanvasWidth, Height = CanvasHeight, ClipToBounds = true };

    public Stage(ShotLanguage language)
    {
        _language = language;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        Background = Brushes.Black;
        Content = new Viewbox { Stretch = Stretch.Fill, Child = _canvas };
        SourceInitialized += (_, _) =>
        {
            var handle = new WindowInteropHelper(this).Handle;
            Native.SetWindowPos(handle, Native.HWND_TOPMOST, OriginX, OriginY, CanvasWidth, CanvasHeight, Native.SWP_SHOWWINDOW);
        };
    }

    /// <summary>場面を描き直し、画面に出るまで待つ。</summary>
    public async Task ShowSceneAsync(int index, double captionRight, int? trayIconX)
    {
        _canvas.Children.Clear();
        DrawBackground();
        DrawCaption(_language.Captions[index], captionRight);
        if (trayIconX is { } x)
            DrawTaskbar(x);

        UpdateLayout();
        await Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        await Task.Delay(500);
    }

    private void DrawBackground()
    {
        _canvas.Children.Add(Place(new Rectangle
        {
            Width = CanvasWidth,
            Height = CanvasHeight,
            Fill = new LinearGradientBrush(
                new GradientStopCollection
                {
                    new(Color.FromRgb(0x07, 0x1A, 0x33), 0),
                    new(Color.FromRgb(0x0C, 0x3B, 0x66), 0.55),
                    new(Color.FromRgb(0x13, 0x6C, 0xA8), 1),
                },
                new Point(0, 0), new Point(1, 1)),
        }, 0, 0));

        // 電波のような同心円 (左下から広がる)
        for (int i = 0; i < 12; i++)
        {
            double radius = 270 + i * 160;
            _canvas.Children.Add(Place(new Ellipse
            {
                Width = radius * 2,
                Height = radius * 2,
                Stroke = new SolidColorBrush(Color.FromArgb((byte)(34 - i * 2), 0x8F, 0xD3, 0xFF)),
                StrokeThickness = 2,
            }, -200 - radius, 1280 - radius));
        }

        // 右上の柔らかい光
        _canvas.Children.Add(Place(new Ellipse
        {
            Width = 1350,
            Height = 1350,
            Fill = new RadialGradientBrush(Color.FromArgb(0x55, 0x3F, 0xB8, 0xFF), Color.FromArgb(0, 0x3F, 0xB8, 0xFF)),
        }, 980, -520));

        // 点をつないだ線 (接続のイメージ)
        var random = new Random(7);
        var points = Enumerable.Range(0, 9)
            .Select(i => new Point(90 + i * 105 + random.Next(-22, 22), 110 + random.Next(0, 90) + Math.Sin(i * 0.9) * 38))
            .ToArray();
        var line = new Polyline { Stroke = new SolidColorBrush(Color.FromArgb(0x30, 0xBF, 0xE6, 0xFF)), StrokeThickness = 1.5 };
        foreach (var point in points)
        {
            line.Points.Add(point);
            _canvas.Children.Add(Place(new Ellipse { Width = 9, Height = 9, Fill = new SolidColorBrush(Color.FromArgb(0x60, 0xBF, 0xE6, 0xFF)) },
                point.X - 4.5, point.Y - 4.5));
        }

        _canvas.Children.Add(line);
    }

    private void DrawCaption(Caption caption, double right)
    {
        const double left = 128;
        double width = right - left;
        var font = new FontFamily(_language.FontFamily);
        var panel = new StackPanel { Width = width };

        var header = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 32) };
        header.Children.Add(new Image
        {
            Source = new BitmapImage(new Uri(Path.Combine(AssetDirectory, "appiconLogo.altform-lightunplated_targetsize-256.png"))),
            Width = 64,
            Height = 64,
            Margin = new Thickness(0, 0, 18, 0),
        });
        header.Children.Add(new TextBlock
        {
            Text = _language.AppName,
            FontFamily = font,
            FontSize = 34,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(Color.FromRgb(0x9F, 0xDB, 0xFF)),
            VerticalAlignment = VerticalAlignment.Center,
        });
        panel.Children.Add(header);

        panel.Children.Add(new TextBlock
        {
            Text = caption.Title,
            FontFamily = font,
            FontSize = 66,
            FontWeight = FontWeights.Bold,
            Foreground = Brushes.White,
            TextWrapping = TextWrapping.Wrap,
            LineHeight = 90,
            Margin = new Thickness(0, 0, 0, 36),
        });
        panel.Children.Add(new Rectangle
        {
            Width = 90,
            Height = 6,
            RadiusX = 3,
            RadiusY = 3,
            Fill = new SolidColorBrush(Color.FromRgb(0x4F, 0xC3, 0xF7)),
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 0, 0, 36),
        });
        panel.Children.Add(new TextBlock
        {
            Text = caption.Body,
            FontFamily = font,
            FontSize = 31,
            Foreground = new SolidColorBrush(Color.FromRgb(0xD6, 0xE8, 0xF5)),
            TextWrapping = TextWrapping.Wrap,
            LineHeight = 50,
        });

        panel.Measure(new Size(width, double.PositiveInfinity));
        _canvas.Children.Add(Place(panel, left, (CanvasHeight - panel.DesiredSize.Height) / 2 - 16));
    }

    /// <summary>画面の下のタスクバー (右端の通知領域だけ)。<paramref name="iconX"/> にアプリのアイコンを置く。</summary>
    private void DrawTaskbar(int iconX)
    {
        _canvas.Children.Add(Place(new Rectangle
        {
            Width = CanvasWidth,
            Height = TaskbarHeight,
            Fill = new SolidColorBrush(Color.FromArgb(0xF0, 0x1C, 0x1C, 0x1C)),
        }, 0, CanvasHeight - TaskbarHeight));
        _canvas.Children.Add(Place(new Rectangle { Width = CanvasWidth, Height = 1, Fill = new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF)) },
            0, CanvasHeight - TaskbarHeight));

        double centerY = CanvasHeight - TaskbarHeight / 2.0;
        var iconFont = new FontFamily("Segoe Fluent Icons");

        // アプリのアイコン (メニューを開いているので、押されたときの背景を付ける)
        _canvas.Children.Add(Place(new Rectangle
        {
            Width = 40,
            Height = 40,
            RadiusX = 4,
            RadiusY = 4,
            Fill = new SolidColorBrush(Color.FromArgb(0x26, 0xFF, 0xFF, 0xFF)),
        }, iconX - 20, centerY - 20));
        _canvas.Children.Add(Place(new Image
        {
            Source = new BitmapImage(new Uri(Path.Combine(AssetDirectory, "appiconLogo.altform-lightunplated_targetsize-24.png"))),
            Width = 24,
            Height = 24,
        }, iconX - 12, centerY - 12));

        AddGlyph("", iconX - 52); // 隠れているアイコンを表示 (^)
        AddGlyph("", iconX + 52); // Wi-Fi
        AddGlyph("", iconX + 94); // 音量
        AddGlyph("", iconX + 136); // バッテリー

        void AddGlyph(string glyph, double x)
        {
            var text = new TextBlock { Text = glyph, FontFamily = iconFont, FontSize = 18, Foreground = Brushes.White };
            text.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            _canvas.Children.Add(Place(text, x - text.DesiredSize.Width / 2, centerY - text.DesiredSize.Height / 2));
        }
    }

    private static UIElement Place(UIElement element, double left, double top)
    {
        Canvas.SetLeft(element, left);
        Canvas.SetTop(element, top);
        return element;
    }
}

static class Native
{
    public const int SW_RESTORE = 9;
    public const uint SWP_SHOWWINDOW = 0x0040;
    public const int SRCCOPY = 0x00CC0020;
    public const int CAPTUREBLT = 0x40000000;
    public static readonly IntPtr HWND_TOPMOST = new(-1);

    [StructLayout(LayoutKind.Sequential)]
    public struct POINT
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr value);
    [DllImport("user32.dll")] public static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr hwnd);
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr hwnd, IntPtr insertAfter, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr hwnd, int command);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindow(string? className, string? windowName);
    [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT point);
    [DllImport("user32.dll")] public static extern IntPtr GetDC(IntPtr hwnd);
    [DllImport("user32.dll")] public static extern int ReleaseDC(IntPtr hwnd, IntPtr dc);
    [DllImport("gdi32.dll")] public static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] public static extern IntPtr CreateCompatibleBitmap(IntPtr dc, int width, int height);
    [DllImport("gdi32.dll")] public static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
    [DllImport("gdi32.dll")] public static extern bool BitBlt(IntPtr dest, int x, int y, int width, int height, IntPtr source, int sx, int sy, int rop);
    [DllImport("gdi32.dll")] public static extern bool DeleteObject(IntPtr obj);
    [DllImport("gdi32.dll")] public static extern bool DeleteDC(IntPtr dc);
    [DllImport("user32.dll")] private static extern void keybd_event(byte key, byte scan, uint flags, UIntPtr extra);
    [DllImport("user32.dll")] private static extern void mouse_event(uint flags, int dx, int dy, int data, UIntPtr extra);

    public const uint MOUSEEVENTF_LEFTDOWN = 0x0002;
    public const uint MOUSEEVENTF_LEFTUP = 0x0004;
    public const uint MOUSEEVENTF_WHEEL = 0x0800;

    public static void MouseEvent(uint flags, int data) => mouse_event(flags, 0, 0, data, UIntPtr.Zero);

    public static void SendEscape()
    {
        keybd_event(0x1B, 0, 0, UIntPtr.Zero);
        keybd_event(0x1B, 0, 2, UIntPtr.Zero);
    }
}
