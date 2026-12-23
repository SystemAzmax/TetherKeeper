# リリースノート / Release notes

Microsoft Store の「このバージョンの新機能」（listingData の `ReleaseNotes`、1,500 文字まで）に入れる文面を、バージョンごとに残す。新しいバージョンを上に足す。各言語のコードブロックの中身を、そのまま貼り付ける。

## 1.2.0

### 日本語（ja-jp）

```text
【新機能】
・Windows がインターネットの接続について持っている情報（従量制課金か、データの上限と使用量、ローミング中か）を、モニター画面の「通信量」の欄に表示するようにしました。データの上限に近いとき・超えたとき・ローミング中は、トレイのメニューにも表示します。
・データの上限に近いとき・超えたとき・ローミング中に、通知で知らせるようにしました。「設定」画面で切り替えられます。
・「Windows がデータの上限を超えたと判断したら停止する」をオンにすると、上限を超えたときにキープアライブを停止します（既定はオフ）。

【改善】
・自動で開始・停止する対象のネットワークを、複数指定できるようにしました（Wi-Fi と USB のテザリングなど）。指定したネットワークの間で切り替わったときは、止めずに続けます。

【修正】
・停止した直後に、モニター画面に次回の実行までの秒数が出たままになることがある不具合を直しました。
```

### English (en-us)

```text
New features
- The Data usage area on the Monitor screen now shows what Windows knows about your internet connection: whether it's metered, its data limit and usage, and whether you're roaming. When you're near or over the data limit, or roaming, the tray menu shows it too.
- Get notified when you're near or over the data limit, or roaming. You can turn this on or off on the Settings screen.
- Turn on "Stop when Windows reports that the data limit is exceeded" to stop the keep-alive when the limit is exceeded (off by default).

Improvements
- You can now specify more than one network for starting and stopping automatically, such as Wi-Fi and USB tethering. If the connection switches between the specified networks, the keep-alive keeps running.

Fixes
- Fixed an issue where the Monitor screen could keep showing the seconds until the next run right after you stopped the keep-alive.
```

## 1.1.0

### 日本語（ja-jp）

```text
【新機能】
・外観（Windows の設定に合わせる・ライト・ダーク）を「設定」画面で選べるようになりました。選ぶと、すぐに切り替わります。

【改善】
・表示の言語（Windows の設定に合わせる・日本語・English）を、「設定」画面の「言語」で選ぶようにしました。選ぶとすぐに保存され、「今すぐ再起動」を押すと切り替わります。
```

### English (en-us)

```text
New features
- Choose the appearance (Use Windows setting, Light, or Dark) on the Settings screen. The change takes effect right away.

Improvements
- Choose the display language (Use Windows setting, 日本語, or English) under "Language" on the Settings screen. Your choice is saved right away, and the language changes when you select "Restart now".
```

## 1.0.0

最初の公開。/ Initial release.
