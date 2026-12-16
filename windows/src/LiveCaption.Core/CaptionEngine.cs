// Copyright (c) 2026 Takahiro Miyaura
// SPDX-License-Identifier: BSL-1.0
// Distributed under the Boost Software License, Version 1.0.
// See the LICENSE file in the project root.

using FoundryLocalLiveCaption.Core.Audio;
using Microsoft.AI.Foundry.Local;

namespace FoundryLocalLiveCaption.Core;

/// <summary>字幕に使うモデルと翻訳の指示。</summary>
public sealed record CaptionEngineOptions
{
    public string AsrModel { get; init; } = "nemotron-speech-streaming-en-0.6b";
    public string TranslatorModel { get; init; } = "phi-4-mini";

    /// <summary>翻訳の指示と例を置く <c>shared</c> フォルダ。</summary>
    public string SharedDirectory { get; init; } = Path.Combine(AppContext.BaseDirectory, "shared");

    public Glossary Glossary { get; init; } = Glossary.Empty;
}

/// <summary>
/// Foundry Local の準備から字幕を流すまで。CLI とアプリで共通に使う。
/// 作るときにモデルを読み込み、<see cref="RunAsync"/> は何度でも呼べる。
/// </summary>
public sealed class CaptionEngine : IAsyncDisposable
{
    readonly IModel _asr;
    readonly IModel _chat;
    readonly CaptionEngineOptions _options;
    Translator _translator;

    CaptionEngine(IModel asr, IModel chat, CaptionEngineOptions options, Translator translator)
    {
        _asr = asr;
        _chat = chat;
        _options = options;
        _translator = translator;
    }

    public string AsrModelId => _asr.Info.Id;
    public string TranslatorModelId => _chat.Info.Id;

    /// <summary>モデルを用意する（初回はダウンロードする）。<paramref name="status"/> に進み具合を伝える。</summary>
    public static async Task<CaptionEngine> CreateAsync(CaptionEngineOptions options, IProgress<string>? status = null, CancellationToken ct = default)
    {
        status?.Report("Foundry Local を準備しています");
        var catalog = await LocalAi.InitializeAsync(ct);
        var chat = await LocalAi.PrepareModelAsync(catalog, options.TranslatorModel, "翻訳", status, ct);
        var asr = await LocalAi.PrepareModelAsync(catalog, options.AsrModel, "文字起こし", status, ct);
        status?.Report("翻訳の準備をしています");
        var translator = await CreateTranslatorAsync(chat, options.SharedDirectory, options.Glossary, ct);
        return new CaptionEngine(asr, chat, options, translator);
    }

    /// <summary>shared フォルダの指示と例で翻訳を用意する。</summary>
    public static async Task<Translator> CreateTranslatorAsync(IModel chat, string sharedDirectory, Glossary glossary, CancellationToken ct = default)
    {
        var prompts = Path.Combine(sharedDirectory, "prompts");
        var systemPrompt = File.ReadAllText(Path.Combine(prompts, "translate-system.txt")).Replace("{glossary}", glossary.ToPromptText());
        var translator = new Translator(chat, systemPrompt, TranslationExample.Load(Path.Combine(prompts, "translate-examples.json")));
        await translator.PrepareAsync(ct);
        return translator;
    }

    /// <summary>用語集を替える。字幕を流していない間に呼ぶ。</summary>
    public async Task UseGlossaryAsync(Glossary glossary, CancellationToken ct = default)
    {
        var next = await CreateTranslatorAsync(_chat, _options.SharedDirectory, glossary, ct);
        _translator.Dispose();
        _translator = next;
    }

    /// <summary>音声を字幕にする。止めるときは <paramref name="ct"/> を取り消す。</summary>
    public async IAsyncEnumerable<CaptionEvent> RunAsync(IAudioSource source,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct = default)
    {
        await using var transcriber = LiveTranscriber.Start(_asr, ct);
        var pipeline = new CaptionPipeline(transcriber, _translator);
        await foreach (var e in pipeline.RunAsync(source, ct)) yield return e;
    }

    public ValueTask DisposeAsync()
    {
        _translator.Dispose();
        LocalAi.Shutdown();
        return ValueTask.CompletedTask;
    }
}
