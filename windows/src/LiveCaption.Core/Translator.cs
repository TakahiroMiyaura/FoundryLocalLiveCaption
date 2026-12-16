// Copyright (c) 2026 Takahiro Miyaura
// SPDX-License-Identifier: BSL-1.0
// Distributed under the Boost Software License, Version 1.0.
// See the LICENSE file in the project root.

using System.Runtime.CompilerServices;
using System.Text.Json;
using Microsoft.AI.Foundry.Local;

namespace FoundryLocalLiveCaption.Core;

/// <summary>訳の例（英語と日本語の組）。</summary>
public sealed record TranslationExample(string En, string Ja)
{
    static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    public static TranslationExample[] Load(string path) =>
        JsonSerializer.Deserialize<TranslationExample[]>(File.ReadAllText(path), JsonOptions) ?? [];
}

/// <summary>
/// 英語の文を日本語の字幕にする。最初に 1 回だけ「指示＋訳の例」を読ませ、
/// そのあとは 1 文訳すたびにその往復を取り消す（毎回読み直さずに済み、前の文の訳も混ざらない）。
/// </summary>
public sealed class Translator(IModel chatModel, string systemPrompt, IReadOnlyList<TranslationExample> examples) : IDisposable
{
    readonly ChatSession _session = CreateSession(chatModel);
    ulong _primedTurns;

    /// <summary>1 文を訳す。訳を少しずつ（トークンごとに）返す。</summary>
    public async IAsyncEnumerable<string> TranslateAsync(string english, [EnumeratorCancellation] CancellationToken ct = default)
    {
        if (_primedTurns == 0) await PrepareAsync(ct);

        using var request = new Request()
            .AddItem(MessageItem.User(Input(english)), takeOwnership: true)
            .SetOptions(Options());
        try
        {
            await using var response = _session.ProcessStreamingRequestAsync(request, ct);
            await foreach (var item in response.WithCancellation(ct))
            {
                if (item is TextItem text) yield return text.Text;
            }
        }
        finally
        {
            if (_session.TurnCount > _primedTurns) _session.UndoTurns(_session.TurnCount - _primedTurns);
        }
    }

    /// <summary>指示と訳の例を読ませる。数秒かかるので、音声を流し始める前に呼んでおく。</summary>
    public async Task PrepareAsync(CancellationToken ct = default)
    {
        if (_primedTurns > 0) return;
        using var request = new Request().AddItem(MessageItem.System(systemPrompt), takeOwnership: true);
        for (var i = 0; i < examples.Count; i++)
        {
            request.AddItem(MessageItem.User(Input(examples[i].En)), takeOwnership: true);
            if (i < examples.Count - 1) request.AddItem(MessageItem.Assistant(examples[i].Ja), takeOwnership: true);
        }
        request.SetOptions(Options());

        await using var response = _session.ProcessStreamingRequestAsync(request, ct);
        await foreach (var _ in response.WithCancellation(ct)) { }
        _primedTurns = _session.TurnCount;
    }

    static ChatSession CreateSession(IModel model)
    {
        var session = new ChatSession(model);
        session.SetStreaming(true);
        return session;
    }

    /// <summary>話しかけられたと受け取って返事をしないよう、訳す英語であることを示す形で渡す。</summary>
    static string Input(string english) => $"English: {english}";

    static RequestOptions Options() => new() { Search = new SearchOptions { Temperature = 0.2f, MaxOutputTokens = 120 } };

    public void Dispose() => _session.Dispose();
}
