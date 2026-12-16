// Copyright (c) 2026 Takahiro Miyaura
// SPDX-License-Identifier: BSL-1.0
// Distributed under the Boost Software License, Version 1.0.
// See the LICENSE file in the project root.

using System.Diagnostics;
using System.Text;
using System.Threading.Channels;
using FoundryLocalLiveCaption.Core.Audio;

namespace FoundryLocalLiveCaption.Core;

/// <summary>字幕の変化。画面はこれを受けて表示を更新する。</summary>
public abstract record CaptionEvent;

/// <summary>まだ文になっていない英語。</summary>
public sealed record EnglishPending(string Text) : CaptionEvent;

/// <summary>英語の文が確定した。<paramref name="AudioTime"/> は音声の先頭からの位置。</summary>
public sealed record SentenceCommitted(int Id, string English, TimeSpan AudioTime) : CaptionEvent;

/// <summary>訳の途中経過と完了。<paramref name="Latency"/> は文が確定してからの時間。</summary>
public sealed record TranslationUpdated(int Id, string Japanese, bool IsComplete, TimeSpan Latency) : CaptionEvent;

/// <summary>
/// 音声 → 文字起こし → 文の区切り → 翻訳。それぞれを別のタスクで回し、訳している間も音声を取りこぼさない。
/// </summary>
public sealed class CaptionPipeline(LiveTranscriber transcriber, Translator translator)
{
    readonly record struct Sentence(int Id, string English, long CommittedAt);

    public async IAsyncEnumerable<CaptionEvent> RunAsync(IAudioSource source, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct = default)
    {
        var events = Channel.CreateUnbounded<CaptionEvent>(new() { SingleReader = true });
        var sentences = Channel.CreateUnbounded<Sentence>(new() { SingleReader = true });
        var segmenter = new SentenceSegmenter();
        var clock = Stopwatch.StartNew();
        long fedBytes = 0;
        var nextId = 0;

        void Commit(string? english)
        {
            if (english is null) return;
            var id = ++nextId;
            var audioTime = TimeSpan.FromSeconds((double)Interlocked.Read(ref fedBytes) / AudioFormat.BytesPerSecond);
            events.Writer.TryWrite(new SentenceCommitted(id, english, audioTime));
            sentences.Writer.TryWrite(new Sentence(id, english, Stopwatch.GetTimestamp()));
        }

        void Update(Func<SentenceSegmenter, IEnumerable<string?>> step)
        {
            lock (segmenter)
            {
                foreach (var s in step(segmenter)) Commit(s);
                events.Writer.TryWrite(new EnglishPending(segmenter.Pending));
            }
        }

        var feed = Task.Run(async () =>
        {
            try
            {
                await foreach (var pcm in source.ReadAsync(ct))
                {
                    transcriber.Append(pcm);
                    Interlocked.Add(ref fedBytes, pcm.Length);
                }
            }
            finally
            {
                transcriber.Complete();
            }
        }, ct);

        var transcribe = Task.Run(async () =>
        {
            try
            {
                await foreach (var segment in transcriber.ReadAsync(ct))
                {
                    Update(s => segment.IsFinal ? [s.Complete()] : [.. s.Append(segment.Text, clock.Elapsed)]);
                }
            }
            finally
            {
                Update(s => [s.Complete()]);
                sentences.Writer.Complete();
            }
        }, ct);

        var tick = Task.Run(async () =>
        {
            using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(200));
            while (!transcribe.IsCompleted && await timer.WaitForNextTickAsync(ct))
            {
                Update(s => [s.Tick(clock.Elapsed)]);
            }
        }, ct);

        var translate = Task.Run(async () =>
        {
            await foreach (var sentence in sentences.Reader.ReadAllAsync(ct))
            {
                var ja = new StringBuilder();
                await foreach (var token in translator.TranslateAsync(sentence.English, ct))
                {
                    ja.Append(token);
                    events.Writer.TryWrite(new TranslationUpdated(sentence.Id, ja.ToString().Trim(), false, Stopwatch.GetElapsedTime(sentence.CommittedAt)));
                }
                events.Writer.TryWrite(new TranslationUpdated(sentence.Id, ja.ToString().Trim(), true, Stopwatch.GetElapsedTime(sentence.CommittedAt)));
            }
        }, ct);

        _ = Task.WhenAll(feed, transcribe, tick, translate)
            .ContinueWith(t => events.Writer.TryComplete(t.Exception?.GetBaseException()), TaskScheduler.Default);

        await foreach (var e in events.Reader.ReadAllAsync(ct)) yield return e;
    }
}
