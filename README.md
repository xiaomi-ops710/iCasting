# iCasting

Windows 向けの非公式 AirPlay 受信アプリです。iPhone / iPad / Mac から画面ミラーリング、動画、音声を受信できます。

本プロジェクトは [xenos1337/AirPlayServer](https://github.com/xenos1337/AirPlayServer)（およびそのベースとなった [fingergit/airplay2-win](https://github.com/fingergit/airplay2-win)）をもとに、UI 刷新や機能追加・日本語対応を行ったフォークです。

## メイン画面

<div align="center">
    <img width="760" src="docs/images/home.png" alt="待機中のホーム画面" />
</div>

## 設定画面

<div align="center">
    <img width="420" src="docs/images/settings.png" alt="設定画面" />
</div>

## インストール

[最新リリース（v0.1.0）](https://github.com/xiaomi-ops710/iCasting/releases/latest)から、次のいずれかをダウンロードしてください。

- `iCasting-Setup-x64.exe`：インストーラー版（インストール時に Windows ファイアウォール許可も構成します）
- `iCasting-Portable-x64.zip`：ポータブル版（任意のフォルダに展開して `iCasting.exe` を実行）

各配布物には整合性確認用の `.sha256` チェックサムファイルも用意されています。

### Apple Bonjour の導入

iPhone / iPad / Mac からこの PC を自動で見つけてもらうため、**Apple Bonjour for Windows** が必要です（デスクトップ版 iTunes などに含まれている場合は別途導入不要です）。

- 未導入の場合、初回セットアップ画面（環境チェック）に **「Bonjour をダウンロードしてインストール」** ボタンが表示されます。ボタンを押すと Apple 公式サーバーから直接ダウンロードし、Authenticode デジタル署名（`Apple Inc.`）を検証したうえで公式インストーラーを通常表示で起動します（UAC 確認が表示されます）。
- すでに Bonjour サービスが稼働中の PC では、古い版で上書きされないようダウンロードボタンは表示されません。
- 自動ダウンロードが失敗した場合や手動で導入したい場合は、[Apple 公式ダウンロードページ](https://support.apple.com/kb/DL999)から入手してください。
  - ※ 公式ページの対応 OS 表記は古いままですが、通常は Windows 10 / 11 でも動作します。
  - ※ Bonjour Print Services インストーラーのため、プリンタ設定用ウィザードも一緒にインストールされます。
- アプリ本体への Bonjour の同梱・再配布は行っていません。

iCasting は多重起動しない仕組みになっており、すでに起動中に再度実行すると既存のウィンドウが前面に表示されます。

### 動作環境

- **OS**：Windows 10 以降（64bit / `x64`）
  - ※ `Segoe Fluent Icons` がない Windows 10 環境でも、`Segoe MDL2 Assets` フォールバックに対応しています。
- **別途必要なもの**：Apple Bonjour for Windows（mDNS による機器検出用）
- **同梱済み（別途インストール不要）**：.NET 10 Desktop Runtime（Self-contained ビルド）、Visual C++ 再頒布可能パッケージ、SDL2、FFmpeg、libplist
- **ネットワーク**：送信端末と同じ LAN / Wi-Fi（ゲスト Wi-Fi・AP 分離・一部 VPN 環境では検出できない場合があります）

## 初回セットアップ

初回起動時は、4 ステップのウィザード形式で初期設定を行えます。

1. **ようこそ**：iCasting の概要案内
2. **環境チェック**：Bonjour（導入補助付き）、ネットワーク種別、Windows ファイアウォール（`iCasting.exe` のワンクリック許可）、VPN の確認
3. **かんたん初期設定**：受信機名（漢字・制御文字不可）、外観テーマ（システム / ダーク / ライト）、オンデマンド PIN / 常時 PIN、サインイン時自動起動・トレイ格納、GitHub 更新確認の有効 / 無効
4. **準備完了**：接続中の Wi-Fi / 有線 LAN 表示と iOS デバイスからの接続手順ガイド

初回セットアップは、設定画面の **「初回セットアップをもう一度開く」** ボタン、または起動引数 `iCasting.exe --setup` からいつでも開き直せます。なお、`--tray` を付けて起動した場合はセットアップ画面を割り込ませず、通知領域（トレイ）で待機します。

## アップデート

GitHub Releases（`xiaomi-ops710/iCasting`）で新しいバージョンが公開されているかを確認できます。新しいリリースが見つかると、通知とリリースノートを表示し、ブラウザで Releases ページを開けます。

- 自動確認のオン / オフや手動での **「更新を確認」** は設定画面から操作できます。
- リリース未作成・オフライン・レート制限・通信エラーなどの場合、自動確認ではエラーダイアログを出さず静かにスキップします（手動確認時のみメッセージを表示します）。

## 主な機能

- iOS / iPadOS / macOS からの画面ミラーリングと音声受信
- 実験的機能（初期設定オフ）：アプリから URL 指定（HTTP / HLS）で送られた動画の直接再生
- 音声のみの AirPlay（Spotify・Apple Music など、ALAC 対応）：ホーム画面で曲名・アーティスト・カバーアートを表示し、再生 / 一時停止・前後の曲・送信側音量を操作可能
- 30 / 60 FPS 画質プリセット
- GPU テクスチャアップロード、YUV→RGB 色変換、フレームペーシングによる滑らかな再生
- 映像の一時停止、90° 回転、左右反転、色調調整
- ライブウィンドウリサイズと解像度設定（モニター一致 / カスタム）
- 接続端末履歴、ライブ統計、マスク対応の診断レポート出力
- 自由カスタマイズ可能なキーボードショートカット（13 アクション対応・重複確認あり）
- Bonjour サービスの自動広告とワンクリックのファイアウォール許可

## 使い方

1. `iCasting.exe` を起動します。
2. iPhone / iPad のコントロールセンター（または Mac の AirPlay メニュー）を開きます。
3. 一覧からこの Windows PC の受信機名を選択します。
4. 画面ミラーリングまたは再生を開始します。

### 受信解像度の設定

設定画面の解像度設定で、macOS などに通知するディスプレイサイズを変更できます。

- **モニターに合わせる（既定）**：待機中にウィンドウを配置しているモニターの現在解像度を使います。
- **カスタム**：`1920 x 1080` や `2560 x 1440` など任意の解像度を指定できます。変更は待機中に反映され、接続中のストリームを中断することはありません。反映するには Mac 側で画面ミラーリングを一度切断して再接続してください。

### 設定ファイル・ショートカット・デバッグログ

- **設定データ**：`%APPDATA%\iCasting` に保存されます（ショートカット設定は `%APPDATA%\iCasting\shortcuts.json`）。
- **ファイアウォール**：ブロックされている場合はホーム画面や環境チェックから許可できます（管理者権限が必要）。パブリックネットワークで受信許可済みの場合は情報案内を表示します。
- **デバッグログ**：再生や音声切り替えの調査が必要なときは `iCasting.exe --debug` で起動するとログを収集できます（通常起動ではログファイルを作成しません）。環境診断やマスク済みの診断レポート出力は、アプリ内の「診断」ページから利用できます。

### AirPlay PIN（任意）

設定画面や初回セットアップから、接続時に一時的な 4 桁の PIN を要求できます（オンデマンド PIN / 常時 PIN に対応）。PIN はメモリ上のみに保持され、ディスクには書き込まれません。

**画面キャプチャから PIN を隠す** 機能を有効にすると、対応する Windows 録画 API から PIN ウィンドウが除外されます。除外を有効化できない環境では安全のため PIN を表示しません。

### 操作方法・ショートカット

ミラーリング中は映像の横にセッション操作パネルが表示され、一時停止・90° 回転・左右反転・リセット・映像比率に合わせる・PiP・フルスクリーン・最前面固定・画面録画から隠す・スクリーンショット・切断などの操作が行えます。

主な既定操作（割り当てはアプリ内の **「ショートカット」** ページで確認・自由変更できます）：

| キー / 操作 | 動作 |
|-------------|------|
| `H` | セッション操作パネルの表示切り替え |
| `Ctrl+Shift+H` | キャプチャからの非表示切り替え |
| `P` | ピクチャー・イン・ピクチャー（PiP）切り替え |
| `F` またはダブルクリック | フルスクリーン切り替え |
| `F1` | 接続中のライブ診断表示切り替え |
| `R` | 映像を時計回りに 90° 回転 |
| マウスホイール | ズーム（フィット〜5 倍） |
| ズーム中の左ドラッグ | 映像のパン（移動） |
| マウス移動 | カーソル表示（5 秒後に自動非表示） |

**PiP（ピクチャー・イン・ピクチャー）** は他アプリの最前面に表示される枠なしウィンドウで、端末のアスペクト比を維持したままリサイズできます。上部をドラッグして移動でき、閉じるボタンまたは `P` キーで元のウィンドウ状態に戻ります。

### クリーンフィード（OBS / Discord 向け）

セッション操作パネルでクリーンフィード（スクリーンキャスト）モードを有効にすると、映像専用の別ウィンドウが作成されます。

- **OBS**：ソースに「ウィンドウキャプチャ」を追加し、キャプチャ方法を Windows 10/11 にしてクリーンフィード用ウィンドウを選択（カーソルキャプチャはオフ推奨）。
- **Discord**：画面共有 → アプリケーションからクリーンフィード用ウィンドウを選択。

回転・ズーム・パン・リサイズに追従し、黒帯をトリミングするオプションや、対応するキャプチャ API から操作パネル付きウィンドウを除外するプライバシー機能も備えています（DRM ではありません）。

**出力音量** は送信端末側とは独立した受信機側の音量です。接続開始時は突然の大音量を防ぐため 30% 以下から始まります。

### 画質プリセット

再生中にセッション操作パネルから切り替えできます。

| プリセット | FPS | スケーリング | 用途 |
|------------|-----|--------------|------|
| 最高画質（Best） | 30 | 利用可能な最高品質 | くっきりした画質重視 |
| バランス（Balanced） | 60 | 利用可能な最高品質 | 既定設定 |
| 低遅延（Low latency） | 60 | Linear | 応答速度重視 |

## 動画ストリーミング（実験的）

設定画面で有効にすると、アプリ内の AirPlay ボタンから動画 URL（HTTP / HLS）を受け取って PC 側で直接再生できます（既定はオフ、待機中に反映）。

- YouTube や Netflix など保護された動画は動作しません。
- PIN 要求がオンのときは利用できません。
- ミラーリング中にアプリがミラー画面ではなく動画 URL を直接送る場合があるため、望まない場合はオフにしてください。

## トラブルシューティング

### 端末の一覧に PC が表示されない

- Apple Bonjour が導入され、`services.msc` で `Bonjour Service` が実行中か確認してください。
- 両方の端末が同じ Wi-Fi ネットワーク・サブネットにあるか確認してください（ゲスト Wi-Fi や AP 分離はオフ）。
- Windows ファイアウォールで `iCasting.exe` が許可されているか確認してください。
- アプリ内の「環境チェック / 診断」ページもあわせて確認してください。

### 接続はできるが映像や音声が出ない

- 音声だけ出る場合はオーディオ出力先として選ばれているため、コントロールセンターの **画面ミラーリング** から選択し直してください。
- 仮想マシン上の Windows では、NAT ではなくブリッジ接続を使用してください。
- ローカル通信を遮断する VPN やプロキシを一時的に切断してください。

## ヘッドレスアダプター（MirrorSimAdapter）

`MirrorSimAdapter` サイドカーはプロトコル `0.8.0` を公開し、H.264 アクセスユニット・16bit PCM 音声イベント、送信側音量変化、ソース / 映像のジオメトリ情報、ミラー一時停止 / 再開イベントを JSONL 経由でやり取りします。

- `MIRRORSIM_EXTERNAL_DNSSD=1` を指定すると Bonjour クライアント登録をスキップし、ホスト側で `_airplay._tcp` / `_raop._tcp` を広告できます。
- `MIRRORSIM_HARDWARE_ADDRESS` で共有の 12 桁 16 進 ID を指定できます。
- ミラーリングおよび音声機能のみを広告し、URL / HLS 直接再生パスへ切り替わらない構成です。

## ソースからのビルド

- **ネイティブプロジェクト**：Visual Studio（Windows 10 SDK）
  - Visual Studio 2026（`v145` ツールセット）をターゲットにしています。
  - Visual Studio 2022 の場合は開発者コマンドプロンプトから次を実行できます：
    `msbuild AirPlay.sln /restore /p:Configuration=Release /p:Platform=x64 /p:PlatformToolset=v143 /m`
- **UI アプリ（WPF）**：`.NET 10 SDK`

1. リポジトリをクローン
   ```bash
   git clone [https://github.com/xiaomi-ops710/iCasting.git](https://github.com/xiaomi-ops710/iCasting.git)
   ```
2. `AirPlay.sln` を Visual Studio で開きます。
3. ソリューションエクスプローラーで `AirPlayServer` を右クリックし、スタートアッププロジェクトに設定します。
4. `Ctrl+B` でビルド、`F5` で実行します。

テストと配布パッケージ生成：

- ネイティブスモークテスト：`x64\Release\AirPlayLibSmokeTests.exe`
- 更新確認・Bonjour 署名判定等のユニットテスト：`dotnet run --project tests/UpdateTests/UpdateTests.csproj -c Release -- x64/Release`
- ポータブル配布 ZIP 生成：`scripts/Publish-Release.ps1`（インストーラー生成には Inno Setup が必要）

## プロジェクト構成

```text
iCasting/
|-- AirPlayServer/             # WPF アプリ (.NET 10): UI、設定、初回セットアップ、トレイ
|   |-- MainWindow.xaml        # メインウィンドウ・映像ホスト・セッション操作パネル
|   |-- SetupWindow.xaml       # 4 ステップ初回セットアップウィザード
|   |-- PinWindow.xaml         # PIN 確認ダイアログ
|   |-- UpdateWindow.xaml      # 更新通知・リリースノート表示ウィンドウ
|   |-- ConfirmDisconnectWindow.xaml
|   |-- Pages/                 # Home / Diagnostics / History / Settings / Shortcuts / Stats
|   |-- Theme/                 # ModernStyles.xaml（Fluent / ダーク・ライト対応）
|   |-- Assets/                # iCasting.png（アプリアイコン画像）
|   |-- iCasting.ico           # 複数サイズ入り ICO
|   |-- AppBranding.cs         # バージョン・リポジトリ・Bonjour URL 等
|   |-- BonjourInstaller.cs    # Bonjour 公式 DL・Authenticode 署名検証補助
|   |-- ShortcutManager.cs     # 13 アクションのショートカット一元管理
|   |-- DeviceHistoryStore.cs  # 接続履歴管理
|   |-- DiagnosticReportExporter.cs / DiagnosticTextMasker.cs
|   |-- EnvironmentDiagnostics.cs / NetworkDetector.cs
|   |-- ToggleSwitchBehavior.cs / UiAnimations.cs
|   `-- Native.cs              # AirPlayCore.dll との連携
|-- AirPlayCore/               # ネイティブ DLL: 受信処理、SDL2 映像・音声、YuvConvert.h
|-- AirPlayServerLib/          # AirPlay 2 プロトコルライブラリ（RAOP / ペアリング / 暗号化）
|-- airplay2dll/               # DLL ラッパー・FFmpeg H.264 デコーダー
|-- MirrorSimAdapter/          # ヘッドレス JSONL アダプター
|-- installer/                 # iCasting.iss（Inno Setup スクリプト）
|-- scripts/                   # Publish-Release.ps1（配布パッケージ生成）
|-- tests/                     # AirPlayLibSmokeTests / UpdateTests
|-- dnssd/                     # Bonjour 検出 DLL
|-- external/                  # SDL2・FFmpeg 等の外部依存
`-- AirPlay.sln
```

## コントリビューション

バグ報告、機能リクエスト、プルリクエストを歓迎します。既存の C++ / C# / Windows API のスタイルに合わせ、Windows 10 または 11 で動作確認のうえ、仕様変更時はドキュメントも更新してください。

## ライセンス

リポジトリ独自に作成されたコードは MIT ライセンスのもとで提供されています（[LICENSE](LICENSE)）。また、本アプリには以下のオープンソースサードパーティコンポーネントが含まれています。

- FFmpeg（動的リンク、LGPL-2.1-or-later）
- libplist（LGPL-2.1-or-later）
- PlayFair 互換コード（GPL-3.0）
- SDL2 ほか

各コンポーネントの範囲、ビルド元情報、ソース入手先、ライセンス全文の配置先は [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md) および `licenses/` を確認してください。

## クレジット

[xenos1337/AirPlayServer](https://github.com/xenos1337/AirPlayServer)、[fingergit/airplay2-win](https://github.com/fingergit/airplay2-win)、および AirPlay リバースエンジニアリングコミュニティに感謝します。

本アプリは非公式の実装です。Apple、AirPlay および関連する商標は Apple Inc. に帰属します。
