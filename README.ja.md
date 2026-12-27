# FoundryLocalLiveCaption

[English](README.md) | 日本語

英語の講演を、端末の中だけで日本語字幕にするサンプルです（Windows / Android）。
文字起こしと翻訳は [Foundry Local](https://github.com/microsoft/Foundry-Local) で行い、音声もテキストも端末の外へ出しません。ネットワークを使うのは、モデルの初回ダウンロードだけです。

```mermaid
flowchart LR
    Cap["音声"] --> Asr["文字起こし"] --> Seg["文の区切り"] --> Tr["翻訳"] --> View["字幕"]
```

音声（PCM 16kHz・モノラル・16bit）を Nemotron でライブに文字起こしし、話の間・文末・語数で文に区切って、チャットモデルが用語集を見ながら訳します。字幕は画面に出し、Markdown にも保存します。

| | Windows | Android |
|---|---|---|
| 画面 | WinUI 3（`windows/src/LiveCaption.App`） | Jetpack Compose（`android/`） |
| 音声 | アプリの音 / PC の音 / マイク（WASAPI） | マイク |
| SDK | `Microsoft.AI.Foundry.Local` 2.5.0（NuGet） | Foundry Local for Android 0.1.6（Embedded） |
| 文字起こし | `nemotron-speech-streaming-en-0.6b` | 同じ |
| 翻訳（既定） | `phi-4-mini` | `qwen2.5-1.5b` |

翻訳の指示・訳の例・用語集（`shared/`）は 2 つのアプリで同じファイルを使います。

### Foundry Local の組み込み方

どちらのアプリも、Foundry Local を**アプリの中に埋め込んで**使います。Foundry Local のサービス（`foundry` コマンドやローカルの REST エンドポイント）は使わないので、別にインストールしたり起動したりする必要はありません。

- Windows: NuGet の SDK でアプリのプロセスの中に初期化し（`FoundryLocalManager.CreateAsync`）、モデルをダウンロード・読み込みして、`ChatSession`（翻訳）と `AudioSession`（文字起こし）を直接呼びます（[LocalAi.cs](windows/src/LiveCaption.Core/LocalAi.cs)、[CaptionEngine.cs](windows/src/LiveCaption.Core/CaptionEngine.cs)）。
- Android: Embedded 版の AAR を使い、アプリの中で `ChatClient` と `AudioClient` を呼びます（[CaptionEngine.kt](android/app/src/main/java/com/example/livecaption/core/CaptionEngine.kt)）。

推論はすべてアプリのプロセスの中で行われ、HTTP の通信も発生しません。

## 解説記事

このアプリの設計と実装は、Zenn の記事で紹介しています。

- [Foundry Localで英語の講演を端末の中だけで日本語字幕にする - Windows編](https://zenn.dev/miyaura/articles/foundrylocal-caption-part1-windows-d5820978daebf2)
- [Foundry Localで英語の講演を端末の中だけで日本語字幕にする - Android・XREAL AURA編](https://zenn.dev/miyaura/articles/foundrylocal-caption-part2-android-7ea2fc4220d2c6)

## Windows で動かす

必要なもの:

- Windows 11（x64）
- [.NET 10 SDK](https://dotnet.microsoft.com/download)
- [Windows App SDK 2.7 のランタイム](https://learn.microsoft.com/windows/apps/windows-app-sdk/downloads)

```powershell
cd windows
dotnet run --project src/LiveCaption.App
```

初回はモデル（合わせて数 GB）をダウンロードします。「準備ができました」と出たら、音の入力と対象を選んで「開始」を押します。配信や録画を見るときは「アプリの音」でブラウザなどを選ぶと、通知音などが入りません。記録は `ドキュメント\FoundryLocalLiveCaption\<日時>.md` に保存されます。

## Android で動かす

必要なもの:

- Android 13（API 33）以上、arm64 の端末
- JDK 17 以上
- Android SDK（[Android Studio](https://developer.android.com/studio) で入れたもの）。環境変数 `ANDROID_HOME` に SDK のフォルダを設定するか、`android/` を Android Studio で一度開いて `local.properties` を作る
- [GitHub CLI](https://cli.github.com/)（SDK の取得に使う）

Foundry Local for Android の AAR はリポジトリに含めていません。GitHub Releases から取得してからビルドします。

```powershell
cd android
./libs/fetch-sdk.ps1      # AAR を取得し、SHA-256 を確かめる
./gradlew installDebug
```

初回はモデル（合わせて約 2.5 GB）をダウンロードします。「開始」を押すとマイクの許可を求められます。「表示」で文字の大きさ、表示する行数、英語を出すか、用語集、翻訳のモデルを替えられます。記録はアプリのフォルダの `transcripts/` に保存されます。

## 用語集

講演ごとに、製品名などを `shared/glossary/*.json` に書いておくと、翻訳の指示に入ります。

```json
{
  "title": "AI の技術講演（例）",
  "terms": [
    { "term": "Foundry Local", "heard": ["foundry low cal"] },
    { "term": "GA", "ja": "一般提供（GA）", "heard": ["G eight"], "note": "generally available" }
  ]
}
```

`heard` は文字起こしが聞き間違えやすい形、`ja` は訳語、`note` はモデルへの補足です。

## Android で録画した講演を流す

マイクの代わりに音声ファイルを流せます。PCM（16kHz・モノラル・16bit）にしてアプリのフォルダに置き、起動時に渡します。モデルの準備ができると自動で始まります。

```powershell
ffmpeg -ss 600 -t 300 -i talk.mp4 -vn -ac 1 -ar 16000 -f s16le talk.pcm
adb push talk.pcm /sdcard/Android/data/com.example.livecaption/files/
adb shell am start -n com.example.livecaption/.MainActivity --es pcm talk.pcm
adb logcat -s LiveCaption     # 状態と、訳し終わった文の時間が出る
```

XREAL AURA のように adb から外部フォルダへ置けない端末では、内部フォルダに置きます。

```powershell
adb push talk.pcm /data/local/tmp/
adb shell run-as com.example.livecaption cp /data/local/tmp/talk.pcm files/
```

## 実測

英語の技術講演の 5 分を実時間で流し、英語の文が確定してから訳し終わるまでを測りました（2026-12）。

| 端末 | 翻訳 | 文 | 中央値 | 最大 |
|---|---|---|---|---|
| Windows（Ryzen AI MAX+ 395、CPU） | phi-4-mini | 54 | 2.9 秒 | 4.9 秒 |
| Android スマホ（Snapdragon 8 Elite） | qwen2.5-1.5b | 50 | 2.5 秒 | 3.4 秒 |
| XREAL AURA（Android XR） | qwen2.5-1.5b | 54 | 33 秒 | 46 秒 |

AURA は 1 文の翻訳に約 6 秒かかり、話す速さに追いつきません。

## 既知の制約

- 文字起こし（Nemotron のライブ）は英語専用です。
- Android は CPU だけで推論します。小さいモデル（qwen2.5-1.5b）は間に合いますが、Windows の phi-4-mini より訳が粗く、用語集が効かないこともあります。
- Android でほかのアプリの音を取ること（AudioPlaybackCapture）には対応していません。
- Windows App SDK をアプリに同梱すると Foundry Local の初期化に失敗するため、ランタイムを別に入れる形にしています。

## フォルダ構成

| パス | 内容 |
|---|---|
| `windows/src/LiveCaption.Core` | 音声の取得、文字起こし、文の区切り、翻訳 |
| `windows/src/LiveCaption.App` | WinUI 3 のアプリ |
| `android/app` | Android のアプリ（`core/` が処理、`ui/` が画面） |
| `shared/` | 翻訳の指示・訳の例・用語集 |

## ライセンス

このリポジトリのコードは [Boost Software License 1.0](LICENSE)（SPDX: `BSL-1.0`）で公開しています。

Foundry Local の SDK（NuGet の `Microsoft.AI.Foundry.Local`、Foundry Local for Android）は Microsoft がそれぞれのライセンスで提供しているもので、このリポジトリのライセンスの**対象外**です。Android の AAR はリポジトリに含めず、`android/libs/fetch-sdk.ps1` が [microsoft/FoundryLocalAndroid の Releases](https://github.com/microsoft/FoundryLocalAndroid/releases) からライセンス文書と一緒に取得します。実行時にダウンロードするモデルも、それぞれ独自のライセンスを持っています。音声の取得には [NAudio](https://github.com/naudio/NAudio)（MIT）を使っています。
