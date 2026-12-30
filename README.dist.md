# iCasting for Windows（v0.1.0）

iPhone / iPad / Mac の画面ミラーリングおよび音声を Windows PC で受信できる、**非公式**の AirPlay レシーバーアプリです。

## 主な特徴

- **完全日本語・モダン Fluent UI**（Windows のライト / ダークモード連動・手動切替対応）
- **4 ステップ初回セットアップウィザード（Windows 11 OOBE 風）**
  - 初回起動時や `--setup` 引数・設定画面から起動可能
  - 環境チェック（Bonjour・ネットワーク・ファイアウォール・VPN）、かんたん初期設定、iOS 風 3 ステップ接続ガイドを案内
- **Windows セキュリティ風の統合ウィンドウ UI**
  - 左側の折りたたみ可能ナビゲーションバーから「ホーム」「環境チェック」「接続履歴」「ショートカット」「統計」「設定」を切り替え
  - ミラーリング中は左ナビを自動折りたたみし、別ページを確認しても通信・音声を維持したままワンクリックで映像に復帰
- **接続履歴・端末別設定**
  - ニックネーム・自動フルスクリーン・初期回転角・初期音量・画質プリセット・映像調整・接続ブロックを端末ごとに保存
- **ショートカットの自由カスタマイズ**
  - 全 13 操作を「ショートカット」ページでクリック変更（`Esc` で中止、重複警告、個別解除、初期値に戻す）
- **映像の一時停止（フリーズ）と映像調整**
  - 通信を切らずにフレーム固定（音声の自動ミュート切替対応）、左右・上下反転、明るさ / コントラスト / 彩度スライダー
- **診断レポート出力（個人情報マスク済み）**
  - Wi-Fi SSID・IP アドレス・ホスト名・ユーザー名・端末 ID・PIN を自動マスクして書き出し
- **GitHub Releases 更新通知（`v0.1.0`〜）**
  - 新バージョンの検知とリリースノート表示、ボタンで Releases ページを開く方式（自動置換なし）
- **Self-contained 配布（.NET 10 / VC++ / SDL2 / FFmpeg / libplist 同梱）**
  - 別途必要なコンポーネントは基本的に **Apple Bonjour** のみ

## 動作環境

- Windows 10（1809 以降）または Windows 11（64-bit / x64）
- **Apple Bonjour for Windows**（別途インストールが必要 — 下記参照）

## インストール方法

### 1. Apple Bonjour for Windows をインストール（必須・初回のみ）

Apple のライセンス上、Bonjour 本体は本アプリに同梱できません。未導入の場合は以下のいずれかでインストールしてください（iTunes を導入済みの場合はすでに含まれています）。

- **アプリ内から導入（推奨）**: 初回セットアップウィザードまたは「環境チェック」画面の **「Bonjour をダウンロードしてインストール」** ボタンを押すと、Apple 公式サーバーから直接ダウンロードし、**Apple Inc. のデジタル署名（Authenticode）を検証したうえで** 公式インストーラーを起動します。
- **手動で導入**: [Bonjour Print Services for Windows（Apple 公式）](https://support.apple.com/kb/DL999) からダウンロードしてインストールします。

> [!NOTE]
> - Apple 公式ページの対応 OS 表記は古いですが、通常 **Windows 10 / 11 でもそのまま動作します**。
> - 公式インストーラー（`BonjourPSSetup.exe`）には **Bonjour プリンタウィザード** も一緒に含まれます。
> - すでに Bonjour サービスが稼働中の場合は上書きを防ぐため、アプリ内にダウンロードボタンは表示されません。

### 2. アプリをダウンロードして起動

[Releases](https://github.com/xiaomi-ops710/iCasting/releases)（`v0.1.0`〜）からいずれかをダウンロードしてください。

- **`iCasting-Setup-x64.exe`（推奨・インストーラー）**
  - .NET 10・VC++ ランタイム・SDL2・FFmpeg・libplist をすべて同梱（Self-contained）。Windows ファイアウォールの許可ルールも自動登録します。
- **`iCasting-Portable-x64.zip`（ポータブル版）**
  - 同じく Self-contained。任意のフォルダに展開し、`iCasting.exe` を実行してください。

> [!TIP]
> 以前の `AirPlay Server` をお使いだった場合、初回起動時に `%APPDATA%\AirPlayServer\airplay_settings.ini` の設定を `%APPDATA%\iCasting\` へ自動コピーして引き継ぎます（旧ファイルは削除されません）。  
> 実行ファイル名が `iCasting.exe` に変わるため、環境チェック画面からファイアウォールの許可ルールを一度追加してください。

## 使い方

1. `iCasting.exe` を起動します（初回または `--setup` 起動時は 4 ステップのセットアップ画面が開きます）。
2. iPhone / iPad を待機画面に表示されている **同じ Wi-Fi**（有線 LAN の場合は同じルーターの Wi-Fi）に接続します。
3. iPhone / iPad のコントロールセンターを開き、**「画面ミラーリング」** からこの PC の名前を選択します。

### 主な初期ショートカットキー

| キー | 操作 |
|---|---|
| `H` | ミラーリング右サイドバーの表示 / 折りたたみ |
| `K` | 映像の一時停止（フリーズ）切替 |
| `R` | 映像を右に 90° 回転 |
| `P` | ピクチャー イン ピクチャー (PiP) 切替 |
| `F` / ダブルクリック | フルスクリーン切替（`Esc` で終了） |
| `Ctrl+Shift+H` | 画面録画・共有から隠す（プライバシーモード） |
| `Ctrl+S` | スクリーンショットを PNG 保存（ピクチャ\iCasting） |
| `F1` | 統計・パフォーマンスページ表示切替 |
| マウスホイール / ドラッグ | 拡大（最大 5 倍） / パン移動 |

※ すべてのキーボードショートカットは「ショートカット」ページで自由に変更できます。

## トラブルシューティング（PC が表示されない場合）

- **VPN を一時オフにする**: VPN が有効だと同一 LAN 上の機器検出（mDNS）が妨げられます。
- **ゲスト Wi-Fi を使わない**: ゲスト用 SSID は端末間通信が遮断されていることがあります。
- **ネットワーク・ファイアウォールを確認する**: `iCasting.exe` の受信許可ルールがあるか確認してください。接続できない場合は自宅・職場など信頼できるネットワークで「プライベート」へ変更してください。
- **ルーターの「端末間通信制限」を確認する**: プライバシーセパレーター / AP 分離機能が有効だと検出できません。
- **待ち受けを再起動する**: ホーム画面の「待ち受けを再起動」または「Bonjour サービスを再起動」をお試しください。

## ソースからのビルド

- Visual Studio 2022 / 2026（C++ デスクトップ開発・Windows 10/11 SDK）
- .NET 10 SDK

```powershell
# Self-contained ポータブル ZIP（および Inno Setup 導入時はインストーラー）を生成
.\scripts\Publish-Release.ps1 -Version 0.1.0
```

## リブランド・更新チェック設定

[AirPlayServer/AppBranding.cs](AirPlayServer/AppBranding.cs) の先頭にある定数で変更できます。

- `AppName` / `ExecutableName`: アプリ表示名・実行ファイル名（`iCasting` / `iCasting.exe`）
- `GitHubOwner` / `GitHubRepo`: 配布リポジトリ（`xiaomi-ops710/iCasting`）
- `EnableGitHubUpdateChecks`: `true`（GitHub Releases の新バージョン通知＋ページ誘導方式）

## クレジット・免責事項

- 本アプリは **非公式**の実装であり、Apple Inc. とは一切関係ありません。Apple、AirPlay および関連する商標は Apple Inc. の商標または登録商標です。
- 通信・デコード基盤は [xenos1337/AirPlayServer](https://github.com/xenos1337/AirPlayServer)（および元プロジェクト [fingergit/airplay2-win](https://github.com/fingergit/airplay2-win)）をベースにしています。開発者およびコミュニティの皆様に感謝いたします。

## ライセンス

本リポジトリの独自コードは **MIT License** で提供されます（[LICENSE](LICENSE)）。  
配布バイナリには以下のオープンソースコンポーネントが含まれます。詳細は [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md) を参照してください。

| コンポーネント | ライセンス | 備考 |
|---|---|---|
| 本体コード（UI・連携） | MIT | [LICENSE](LICENSE) |
| **PlayFair** | **GPL-3.0** | `AirPlayServerLib/lib/playfair`（公開配布時は本リポジトリのソース公開が必須） |
| **FFmpeg 8.1.2** | **LGPL-2.1-or-later** | 動的リンク（最小構成: H.264 / AAC のみ）。対応ソースリンクは `THIRD_PARTY_NOTICES.md` を参照 |
| **libplist** | **LGPL-2.1-or-later** | `AirPlayServerLib/lib/plist` / `external/plist` |
| **Apple ALAC Decoder** | Apache-2.0 | `AirPlayServerLib/lib/alac` |
| **SDL2 2.30** | zlib | `external/SDL2` |

> [!IMPORTANT]
> 本アプリは GPL-3.0 および LGPL-2.1 コンポーネントを含みます。バイナリを GitHub Releases 等で再配布する際は、必ず対応ソースコード（リポジトリ公開および FFmpeg 8.1.2 ソースアーカイブの案内）と `LICENSE` / `THIRD_PARTY_NOTICES.md` / `licenses/` フォルダを併せて提供してください。
