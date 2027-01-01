# ビルド方法

ビルドと実行、MSIX パッケージの作り方は、[README_ja.md](../README_ja.md) の「ビルドと実行」と「MSIX でのインストール」にあります。
ここでは、リリースのときに確かめる、アプリ名・画面の文言・バージョン・リリースノート・ライセンス表示・アイコンの扱いをまとめます。

## アプリ名（日本語名と英語名）

アプリ名は、表示言語が日本語の場合は **テザリングキーパー**、それ以外の言語では **TetherKeeper** です。
名前を変えるときは、次の 3 か所をそろえます。

| 表示される場所 | 名前を決めているところ | 言語の選び方 |
| --- | --- | --- |
| スタートメニュー、タスクバー、設定のアプリ一覧、タスク マネージャーの「スタートアップ アプリ」（MSIX 版） | `TetherKeeper\Platforms\Windows\Strings\<言語>\Resources.resw` の `AppDisplayName` | Windows の言語の設定。日本語が無い場合は、既定の言語（en-US）の名前 |
| ウィンドウのタイトル、タスクトレイのツールチップ、「このアプリについて」 | `KeepAlive.Core\Services\AppDisplayName.cs` | 表示言語（`CultureInfo.CurrentUICulture`）が日本語かどうか |
| メッセージやログの中の名前 | `AppDisplayName.GetCurrent()` を文言（「画面の文言」を参照）に埋め込む | 表示言語が日本語かどうか |
| ライセンス表示 | `tools\notices\build-notices.sh` | 常に日本語名 |

- `Package.appxmanifest` の `DisplayName`・`Description` と、自動起動（`StartupTask`）の `DisplayName` は、
  `ms-resource:AppDisplayName` のようにリソースを参照しています。マニフェストに名前を直接書かないでください。
- パッケージの既定の言語（`TetherKeeper.csproj` の `DefaultLanguage`）は `en-US` です。
  日本語と英語以外の言語では、既定の言語の名前（TetherKeeper）が使われます。
- データの保存先のフォルダー名、パッケージ名、exe の名前、ログのファイル名、多重起動の判定に使う名前などの識別子は、
  英語名のまま変えません。変えると、既存のデータを読めなくなります。
- csproj の `ApplicationTitle` は MAUI の既定の表示名ですが、MSIX 版ではマニフェストのリソースの名前が使われます。

### Partner Center での名前の予約

パッケージに入れた名前は、言語ごとに Partner Center で予約済みの名前である必要があります。
予約していない名前があると、パッケージのアップロードでエラーになります。

1. Partner Center のアプリの **製品管理** → **アプリ名の管理** で、
   `テザリングキーパー` と `TetherKeeper` の両方を予約します。
2. Partner Center の **製品管理** → **製品 ID** にある `Package/Identity/Name` と `Package/Identity/Publisher` の値を、
   `TetherKeeper\Platforms\Windows\Package.appxmanifest` の `Identity` の `Name` と `Publisher` に書き写します（設定済み）。
   - `Name` は `F0C48714.TetherKeeper` のように、Partner Center がアカウントごとに付ける接頭辞も含めて書きます。
     `Publisher` も `CN=` から 1 文字も変えずに書きます。
   - Visual Studio の **公開** → **アプリケーションをストアと関連付ける** でも書き換えられますが、
     このメニューは `WindowsPackageType` が `MSIX` のときだけ出ます。このプロジェクトは開発時に exe で動かすため
     `None` にしているので、メニューは出ません。手で書き写せば、`Package.StoreAssociation.xml` が無くても申請できます。
   - メニューで関連付けた場合に `Package.appxmanifest` の `DisplayName` が書き換わっていたら、
     `ms-resource:AppDisplayName` に戻します。
   - ストアに出すパッケージは、Partner Center にアップロードするとストアが署名します。
     手元で試す MSIX は、`build\Publish-Msix.ps1` が `Publisher` と同じサブジェクトの自己署名証明書を作って署名します。
     `Publisher` を変えると証明書も新しくなるため、インストール先の PC で新しい `TetherKeeper.cer` の信頼登録が要ります。
   - `Name` か `Publisher` を変えたパッケージは、前のパッケージとは別のアプリとして扱われ、上書きで更新されません。
     前のパッケージ（`Name` が `TetherKeeper` のもの）を入れた PC では、それをアンインストールしてから入れ直します（設定とログも削除されます）。
3. 申請の **ストア登録情報** で、言語ごとの **製品名** を選びます（日本語はテザリングキーパー、英語は TetherKeeper）。
   英語の登録情報を用意しない場合は、**言語の追加と削除** で英語を外せます。

## 画面の文言（日本語と英語）

画面・ログ・通知・入力エラーの文言は、リソースファイル（.resx）に置いています。
使う言語は、設定画面の「言語」にある「表示の言語」で選びます（設定の `Language`）。
既定の「Windows の設定に合わせる」では、Windows の表示言語（`CultureInfo.CurrentUICulture`）が日本語なら日本語、それ以外は英語になります。
選んだ言語は、起動のいちばん初めに設定ファイルから読んで反映します（`AppLanguageStartup`）。画面の文言はページを作るときに読み込むため、言語を変えたらアプリを再起動します（言語は選ぶとすぐに保存され、設定画面に出る「今すぐ再起動」で切り替わります）。

| ファイル | 内容 |
| --- | --- |
| `KeepAlive.Core\Resources\CoreStrings.resx` / `CoreStrings.ja.resx` | ログ、入力エラー、失敗・復旧の通知、曜日、履歴の CSV の見出しなど、Core が作る文言 |
| `TetherKeeper\Resources\Strings\AppStrings.resx` / `AppStrings.ja.resx` | 画面、トレイのメニューと通知、ダイアログなど、アプリが作る文言 |

- `.resx`（拡張子の前に言語が無いもの）が英語で、既定の言語です。日本語と英語以外の言語では英語になります。
- 文言を足すときは、英語と日本語の両方のファイルに同じ名前で足します。
  `KeepAlive.Tests` の `LocalizationTests` が、両方の名前と、`{0}` などの埋め込み先の番号がそろっているかを確かめます（`AppStrings` は、.resx のファイルを直接読んで確かめます）。
- `CoreStrings` と `AppStrings` のクラスは、ビルドのときに `.resx` から作ります（`.csproj` の `StronglyTyped*` の設定）。
  Visual Studio の「カスタム ツール」は使いません。
- 値を埋め込む文言は、`Text.Format(CoreStrings.名前, 値, …)` のように使います。
- 履歴の CSV の「成功」「失敗」などは表示言語で書き、読むときはどちらの言語でも受け付けます。表示言語を切り替えても、それまでの履歴を読めます。
- テストは、PC の表示言語に関係なく日本語の文言で確かめます（`KeepAlive.Tests\TestCulture.cs`）。

### 言語を足すとき

例としてフランス語（`fr`）を足す場合です。

1. `CoreStrings.resx` を複製して `CoreStrings.fr.resx` を作り、値を訳します（名前はそのまま）。
2. 同じように `AppStrings.fr.resx` を作ります。
3. `KeepAlive.Core\Models\AppLanguages.cs` の `Supported` に `new("fr", "Français")` を足します（言語名は、その言語自身で書きます）。
   設定画面の一覧に出るようになり、`LocalizationTests` がその言語のリソースも確かめるようになります。
4. スタート メニューなどに出るアプリ名も訳す場合は、`TetherKeeper\Platforms\Windows\Strings\fr-FR\Resources.resw` を足します。
   アプリの中の名前（`AppDisplayName`）は、日本語以外は英語名のままです。

## バージョンの上げ方

バージョンは、`TetherKeeper\TetherKeeper.csproj` の `ApplicationDisplayVersion` の 1 か所で決めます。
MAUI のビルドが、ここからアセンブリと MSIX の両方のバージョンを作るため、画面に出るバージョンと MSIX のバージョンはいつも同じになります。
Microsoft Store で最初に公開するバージョンは `1.0.0` です。

| | 作られるバージョン | `ApplicationDisplayVersion` が `1.0.0` のとき |
| --- | --- | --- |
| アセンブリ（画面とログに表示） | `ApplicationDisplayVersion` | `1.0.0.0` |
| MSIX | `Package.appxmanifest` の `Identity` の `Version`（`ApplicationDisplayVersion.ApplicationVersion`） | `1.0.0.0` |

- リリースのときは、`ApplicationDisplayVersion` を上げます（例: `1.0.0` → `1.1.0`）。
- `ApplicationVersion` は `0` のままにします。ストアに提出するパッケージは、4 つ目の数字（リビジョン）を 0 にする必要があるためです。
- `Package.appxmanifest` の `Version="0.0.0.0"` はビルドで置き換えられるので、書き換えません。
- MAUI は、csproj のバージョンを変えただけではマニフェストを作り直しません。
  そのため csproj の `RegenerateAppxManifestWhenVersionChanges` で、バージョンが前回と違うときに作り直させています。
- 画面では、4 つ目の数字が 0 のときは省いて `1.0.0` のように表示します。
- MSIX は、インストール済みのものより大きいバージョンでないと更新できません。
  以前の `Publish-Msix.ps1` で作ったパッケージは `1.0.0.1` のため、それを入れた PC には `1.0.0`（`1.0.0.0`）を上書きでインストールできません。
  いったんアンインストールしてから入れ直してください（設定とログも削除されます）。
  ストアと関連付けたあとのパッケージは名前と発行元が変わり、別のアプリとして扱われるため、この制限は受けません。

## リリースノート

バージョンごとの変更点は、[ReleaseNotes_ja.md](ReleaseNotes_ja.md)（日本語）と [ReleaseNotes.md](ReleaseNotes.md)（英語）に書きます。
設定画面の「リリースノート」で利用者が見るページと、Microsoft Store の「このバージョンの新機能」（listingData の `ReleaseNotes`）の文面を兼ねています。

- 新しいバージョンを上に足し、日本語と英語の両方を同じ内容にします。
- バージョンの見出しの下の本文は、GitHub のページでコピーボタンが出るように、バージョンごとに 1 つのコードブロック（` ```text `）に入れます。
- ストアには、コードブロックの中の本文を、そのまま貼り付けます。1,500 文字までです。
  ストアでは Markdown が効かないため、本文には箇条書き（`- `）のほかの記法（太字、リンク、見出しなど）を使いません。
- 配布済みのアプリも `master` のファイルを開きます。ファイルの名前と場所は変えません。
  プッシュするとすぐに利用者に見えるため、次のバージョンの節は、提出の準備のときに足します。

## ライセンス表示の更新

「ライセンス情報」ボタンで開く `TetherKeeper\ThirdPartyNotices.txt` は、
アプリと一緒に配布するソフトウェアのライセンスを、原文のまま並べたものです。
NuGet パッケージを追加・更新したときや、.NET MAUI・.NET のランタイム・Windows App SDK を更新したときは、このファイルも更新してください。

ファイルは `tools\notices\build-notices.sh` で作ります。

1. スクリプトに書いてあるパッケージのバージョン（フォルダー名と、冒頭の一覧・各節の見出し）を、
   使っているバージョンに書き換えます。パッケージを追加したときは、節も追加します。
   - 使っているバージョンは、`TetherKeeper\obj\project.assets.json` の
     `net10.0-windows10.0.19041.0/win-x64` で確かめます。
   - 配布物に入る DLL は、`Publish-Msix.ps1` で作った `.msix` の中身で確かめます
     （拡張子を `.zip` に変えると中を見られます）。直接参照していないパッケージ（依存先）も対象です。
2. 一度 `Publish-Msix.ps1` で MSIX を作り、NuGet のキャッシュにパッケージとランタイムを取得しておきます。
3. Git Bash で、リポジトリのフォルダーから次を実行します。
   `TetherKeeper\ThirdPartyNotices.txt` が上書きされます。

   ```bash
   bash tools/notices/build-notices.sh
   ```

各節の取り出し元は次のとおりです。

- 各節の内容は、`%USERPROFILE%\.nuget\packages\<パッケージ名>\<バージョン>\` にある
  `LICENSE.TXT`、`License.md`、`NOTICE.txt`、`THIRD-PARTY-NOTICES.TXT` などから取っています。
  .NET の節は `microsoft.netcore.app.runtime.win-x64` の `LICENSE.TXT` と `THIRD-PARTY-NOTICES.TXT` です。
- Microsoft.Extensions と Microsoft.Win32.SystemEvents のパッケージにはライセンスファイルが無いため、同じリポジトリ（dotnet/dotnet）から作られている
  .NET のランタイムの `LICENSE.TXT` を載せています。System.Numerics.Tensors の `LICENSE.TXT` も、ランタイムと同じ内容です。
  これらの `THIRD-PARTY-NOTICES.TXT` の内容は、ランタイムのものに含まれています。
- パッケージにライセンスファイルが無い Microsoft.IO.RecyclableMemoryStream は、
  パッケージを作ったコミットのリポジトリ（microsoft/Microsoft.IO.RecyclableMemoryStream）の LICENSE を
  `tools\notices\licenses` に置いて、そこから取っています。
- Win2D、Windows App SDK、Windows SDK の .NET 向けプロジェクションは、パッケージにライセンスの本文が無いため、
  ライセンス条項の名前と URL を載せています。

## アイコンとパッケージ画像の作り直し

exe とタスクトレイのアイコン（`appicon.ico`）と、ストア版のパッケージ画像（タイル、ストアのロゴ、起動画面）は、
ビルドのときに MAUI が次の SVG から作ります。作られた画像は、リポジトリには入れません。

| ファイル（`TetherKeeper\Resources`） | 内容 |
| --- | --- |
| `AppIcon\appicon.svg` | アイコンの背景 |
| `AppIcon\appiconfg.svg` | アイコンの絵。背景の上に重ねます |
| `Splash\splash.svg` | 起動画面の絵。アイコンの絵と同じものです |

1. SVG を直します。絵を変えるときは、`appiconfg.svg` と `splash.svg` の両方を直します。
   起動画面の背景の色は、`TetherKeeper.csproj` の `MauiSplashScreen` の `Color` で指定しています。
2. `TetherKeeper\bin` と `TetherKeeper\obj` を削除してから、ビルドします。
   MAUI は `appiconfg.svg` の変更に気付かないため、削除しないと前の画像のまま残ります。
3. `TetherKeeper\bin\Debug\net10.0-windows10.0.19041.0\win-x64` の `appicon.ico` と `appicon*.png` を開いて、変わったことを確かめます。
4. ストアのスクリーンショットにもアイコンが写るため、次の節の手順で撮り直します。

- `Package.appxmanifest` の画像の指定は、`$placeholder$.png` のままにします。ビルドのときに、MAUI が作った画像の名前に置き換わります。
- StoreReleaseKit の `tools\icon` のスクリプトは、このアプリでは使いません。

## ストア登録情報のスクリーンショット

Partner Center のストア登録情報に載せるスクリーンショット（1920 × 1080 の PNG、日本語と英語で 5 枚ずつ）は、
`tools\StoreScreenshots\make-screenshots.cs` で作ります。
ビルドしたアプリ（パッケージなしの exe）をサンプルの設定・7 日分の履歴・通信量で起動し、
このスクリプトが描いた背景と説明文の上に、本物のウィンドウとタスクトレイのメニューを重ねて画面ごと撮ります。
個人のパスと実際の履歴は写りません。
ただし、モニター画面の「通信量」の欄には、PC が今つないでいる接続の名前と課金の状態が写ります（下の注意を参照）。

リポジトリのフォルダーで、次を実行します。

```powershell
dotnet build TetherKeeper/TetherKeeper.csproj -f net10.0-windows10.0.19041.0
dotnet run tools/StoreScreenshots/make-screenshots.cs
```

`artifacts\store-screenshots\ja-JP` と `en-US` に、次の 5 枚が作られます。
日本語の登録情報には `ja-JP`、英語の登録情報には `en-US` の画像を、番号の順に上げます。

| ファイル | 写っているもの |
| --- | --- |
| `01-monitor.png` | モニター画面（動作中。自動停止を 1 時間後に予約し、「今すぐ実行」を何回か押したところ） |
| `02-history.png` | 履歴画面（直近 7 日の、時間帯ごとの失敗） |
| `03-settings.png` | 設定画面（実行間隔、通信量の目安、通信量の上限、Windows のデータの上限で止めるスイッチと通知のスイッチ） |
| `04-tray-menu.png` | モニター画面と、タスクトレイのメニュー |
| `05-networks.png` | 設定画面（ネットワークに応じた自動の開始と停止。対象のネットワークは「iPhone」と「iPhone USB」） |

- 撮っている間（1 言語あたり 40 秒ほど）は、メインのモニターの右下 1920 × 1080 に背景のウィンドウが最前面で出て、
  マウスのカーソルが動きます。撮り終わるまで、マウスとキーボードに触らないでください。
- メインのモニターは 1920 × 1080 以上で、拡大率が 100% であることを想定しています。
- 撮る前に TetherKeeper を終了しておきます。動いていると、スクリプトは何もせずに終わります。
- データのフォルダー（`%LOCALAPPDATA%\TetherKeeper`）は、撮る前に `TetherKeeper.store-screenshots-backup` に退避し、
  撮り終わったら元に戻します。途中で止まって戻らなかったときは、名前を `TetherKeeper` に戻します。
- 01 と 04 には、PC が今つないでいる接続の名前と、従量制課金かどうかが写ります。自宅のネットワーク名を写さないよう、
  Windows サンドボックスで撮ります。サンドボックスの中で、つながっているアダプターの名前を `iPhone` に変え（`Rename-NetAdapter`）、
  `HKLM:\SOFTWARE\Microsoft\DusmSvc\Profiles\<アダプターの InterfaceGuid>\*` の `UserCost` を 2 にして従量制課金にし、
  DusmSvc と、netprofm・NlaSvc の載っているプロセスを起動し直すと、「接続「iPhone」: 従量制課金」と写ります。
  接続の名前が `iPhone` だと、サンプルの設定でアプリが自動で開始します。
- Ping は実際に 1.1.1.1 へ送ります。画面の通信量は PC 全体の通信量を測るため、撮るたびに少し変わります。
- 画面の見た目や文言を変えたときは、作り直してストアの画像も差し替えます。
