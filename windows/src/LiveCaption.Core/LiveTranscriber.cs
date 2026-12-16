// Copyright (c) 2026 Takahiro Miyaura
// SPDX-License-Identifier: BSL-1.0
// Distributed under the Boost Software License, Version 1.0.
// See the LICENSE file in the project root.

using System.Runtime.CompilerServices;
using FoundryLocalLiveCaption.Core.Audio;
using Microsoft.AI.Foundry.Local;

namespace FoundryLocalLiveCaption.Core;

/// <summary>文字起こしの結果。Nemotron は途中結果として前回からの差分を返す。</summary>
public readonly record struct TranscriptSegment(string Text, bool IsFinal);

/// <summary>
/// 英語のライブ文字起こし。AudioSession に ItemQueue で PCM を押し込み続け、結果を受け取る。
/// </summary>
public sealed class LiveTranscriber : IAsyncDisposable
{
    readonly AudioSession _session;
    readonly ItemQueue _queue = new();
    readonly Request _request;
    readonly StreamingResponse _response;

    LiveTranscriber(IModel asrModel, CancellationToken ct)
    {
        _session = new AudioSession(asrModel);
        _session.SetStreaming(true);
        _request = new Request()
            .AddItem(AudioItem.CreateFormatDescriptor("pcm", AudioFormat.SampleRate, AudioFormat.Channels), takeOwnership: true)
            .AddItem(_queue, takeOwnership: false);
        _response = _session.ProcessStreamingRequestAsync(_request, ct);
    }

    /// <summary>ライブ対応の音声認識モデルで文字起こしを始める。</summary>
    public static LiveTranscriber Start(IModel asrModel, CancellationToken ct = default) => new(asrModel, ct);

    /// <summary>PCM（16kHz・モノラル・16bit）を渡す。</summary>
    public void Append(ReadOnlyMemory<byte> pcm) => _queue.Push(BytesItem.CreateOwned(pcm));

    /// <summary>音声の入力を締め切る。</summary>
    public void Complete() => _queue.MarkFinished();

    /// <summary>文字起こしの結果を、届いた順に返す。</summary>
    public async IAsyncEnumerable<TranscriptSegment> ReadAsync([EnumeratorCancellation] CancellationToken ct)
    {
        await foreach (var item in _response.WithCancellation(ct))
        {
            if (item is SpeechSegmentItem segment) yield return new(segment.Text, segment.Kind == SpeechSegmentKind.Final);
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _response.DisposeAsync();
        _request.Dispose();
        _queue.Dispose();
        _session.Dispose();
    }
}
