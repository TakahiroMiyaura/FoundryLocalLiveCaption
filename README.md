# FoundryLocalLiveCaption

English | [日本語](README.ja.md)

A sample that turns an English talk into Japanese subtitles entirely on the device (Windows / Android).
Transcription and translation run on [Foundry Local](https://github.com/microsoft/Foundry-Local), so neither the audio nor the text leaves the device. The network is used only to download the models the first time.

```mermaid
flowchart LR
    Cap["Audio"] --> Asr["Transcription"] --> Seg["Sentence splitting"] --> Tr["Translation"] --> View["Subtitles"]
```

Audio (PCM 16kHz, mono, 16bit) is transcribed live by Nemotron, split into sentences by pauses, sentence endings and word count, and translated by a chat model with the glossary. Subtitles are shown on screen and saved as Markdown.

| | Windows | Android |
|---|---|---|
| UI | WinUI 3 (`windows/src/LiveCaption.App`) | Jetpack Compose (`android/`) |
| Audio | App audio / PC audio / microphone (WASAPI) | Microphone |
| SDK | `Microsoft.AI.Foundry.Local` 2.5.0 (NuGet) | Foundry Local for Android 0.1.6 (Embedded) |
| Transcription | `nemotron-speech-streaming-en-0.6b` | Same |
| Translation (default) | `phi-4-mini` | `qwen2.5-1.5b` |

Both apps use the same translation instructions, examples and glossaries (`shared/`).

### How Foundry Local is used

Both apps **embed** Foundry Local. They do not use the Foundry Local service (the `foundry` command or the local REST endpoint), so nothing needs to be installed or started separately.

- Windows: the NuGet SDK initializes Foundry Local inside the app process (`FoundryLocalManager.CreateAsync`), downloads and loads the models, and calls `ChatSession` (translation) and `AudioSession` (transcription) directly ([LocalAi.cs](windows/src/LiveCaption.Core/LocalAi.cs), [CaptionEngine.cs](windows/src/LiveCaption.Core/CaptionEngine.cs)).
- Android: the Embedded AAR is used, and the app calls `ChatClient` and `AudioClient` directly ([CaptionEngine.kt](android/app/src/main/java/com/example/livecaption/core/CaptionEngine.kt)).

All inference runs inside the app process, with no HTTP traffic.

## Articles

The design and implementation of these apps are explained in two articles on Zenn (in Japanese).

- [Foundry Localで英語の講演を端末の中だけで日本語字幕にする - Windows編](https://zenn.dev/miyaura/articles/foundrylocal-caption-part1-windows-d5820978daebf2)
- [Foundry Localで英語の講演を端末の中だけで日本語字幕にする - Android・XREAL AURA編](https://zenn.dev/miyaura/articles/foundrylocal-caption-part2-android-7ea2fc4220d2c6)

## Run on Windows

Requirements:

- Windows 11 (x64)
- [.NET 10 SDK](https://dotnet.microsoft.com/download)
- [Windows App SDK 2.7 runtime](https://learn.microsoft.com/windows/apps/windows-app-sdk/downloads)

```powershell
cd windows
dotnet run --project src/LiveCaption.App
```

The first run downloads the models (a few GB in total). When the status says it is ready, pick the audio input and target, then press 開始 (Start). To watch a stream or a recording, choose アプリの音 (App audio) and pick the browser, so that notification sounds are not captured. Transcripts are saved to `Documents\FoundryLocalLiveCaption\<date-time>.md`.

## Run on Android

Requirements:

- An arm64 device with Android 13 (API 33) or later
- JDK 17 or later
- Android SDK (installed with [Android Studio](https://developer.android.com/studio)). Set the `ANDROID_HOME` environment variable to the SDK folder, or open `android/` in Android Studio once so that it creates `local.properties`
- [GitHub CLI](https://cli.github.com/) (used to fetch the SDK)

The Foundry Local for Android AAR is not included in this repository. Fetch it from GitHub Releases before building.

```powershell
cd android
./libs/fetch-sdk.ps1      # downloads the AAR and checks its SHA-256
./gradlew installDebug
```

The first run downloads the models (about 2.5 GB in total). Pressing 開始 (Start) asks for the microphone permission. 表示 (Display) changes the font size, the number of lines, whether to show English, the glossary and the translation model. Transcripts are saved to `transcripts/` in the app's folder.

## Glossary

Write product names and other terms for each talk in `shared/glossary/*.json`; they are added to the translation instructions.

```json
{
  "title": "AI の技術講演（例）",
  "terms": [
    { "term": "Foundry Local", "heard": ["foundry low cal"] },
    { "term": "GA", "ja": "一般提供（GA）", "heard": ["G eight"], "note": "generally available" }
  ]
}
```

`heard` lists forms that transcription tends to produce by mistake, `ja` is the Japanese term, and `note` is a hint for the model.

## Play a recorded talk on Android

Instead of the microphone, the app can play an audio file. Convert it to PCM (16kHz, mono, 16bit), put it in the app's folder, and pass it at launch. The app starts captioning as soon as the models are ready.

```powershell
ffmpeg -ss 600 -t 300 -i talk.mp4 -vn -ac 1 -ar 16000 -f s16le talk.pcm
adb push talk.pcm /sdcard/Android/data/com.example.livecaption/files/
adb shell am start -n com.example.livecaption/.MainActivity --es pcm talk.pcm
adb logcat -s LiveCaption     # status and the time to translate each sentence
```

On devices where adb cannot write to the external folder, such as XREAL AURA, use the internal folder.

```powershell
adb push talk.pcm /data/local/tmp/
adb shell run-as com.example.livecaption cp /data/local/tmp/talk.pcm files/
```

## Measurements

Five minutes of an English technical talk played in real time; time from an English sentence being committed to its translation being complete (December 2026).

| Device | Translation | Sentences | Median | Max |
|---|---|---|---|---|
| Windows (Ryzen AI MAX+ 395, CPU) | phi-4-mini | 54 | 2.9 s | 4.9 s |
| Android phone (Snapdragon 8 Elite) | qwen2.5-1.5b | 50 | 2.5 s | 3.4 s |
| XREAL AURA (Android XR) | qwen2.5-1.5b | 54 | 33 s | 46 s |

On AURA one sentence takes about 6 seconds to translate, which cannot keep up with speech.

## Known limitations

- Transcription (Nemotron live) supports English only.
- Android runs inference on the CPU only. A small model (qwen2.5-1.5b) keeps up, but its translations are rougher than phi-4-mini on Windows, and the glossary is sometimes ignored.
- Capturing other apps' audio on Android (AudioPlaybackCapture) is not supported.
- Bundling the Windows App SDK into the app makes Foundry Local fail to initialize, so the runtime is installed separately.

## Layout

| Path | Contents |
|---|---|
| `windows/src/LiveCaption.Core` | Audio capture, transcription, sentence splitting, translation |
| `windows/src/LiveCaption.App` | WinUI 3 app |
| `android/app` | Android app (`core/` for processing, `ui/` for the screen) |
| `shared/` | Translation instructions, examples and glossaries |

## License

The code in this repository is released under the [Boost Software License 1.0](LICENSE) (SPDX: `BSL-1.0`).

The Foundry Local SDKs (`Microsoft.AI.Foundry.Local` on NuGet and Foundry Local for Android) are provided by Microsoft under their own licenses and are **not** covered by this repository's license. The Android AAR is not included; `android/libs/fetch-sdk.ps1` downloads it, together with its license documents, from [microsoft/FoundryLocalAndroid Releases](https://github.com/microsoft/FoundryLocalAndroid/releases). The models downloaded at run time have their own licenses. Audio capture uses [NAudio](https://github.com/naudio/NAudio) (MIT).
