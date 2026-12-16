// Copyright (c) 2026 Takahiro Miyaura
// SPDX-License-Identifier: BSL-1.0
// Distributed under the Boost Software License, Version 1.0.
// See the LICENSE file in the project root.

namespace FoundryLocalLiveCaption.Core.Audio;

/// <summary>音声の入力。PCM 16kHz・モノラル・16bit を少しずつ返す。</summary>
public interface IAudioSource
{
    /// <summary>音声を読み終わるか止められるまで、PCM の塊を返し続ける。</summary>
    IAsyncEnumerable<ReadOnlyMemory<byte>> ReadAsync(CancellationToken ct);
}

/// <summary>音声の形式。Nemotron のライブ文字起こしに合わせる。</summary>
public static class AudioFormat
{
    public const int SampleRate = 16000;
    public const int Channels = 1;
    public const int BitsPerSample = 16;
    public const int BytesPerSecond = SampleRate * Channels * BitsPerSample / 8;
}
