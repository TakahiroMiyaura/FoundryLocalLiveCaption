// Copyright (c) 2026 Takahiro Miyaura
// SPDX-License-Identifier: BSL-1.0
// Distributed under the Boost Software License, Version 1.0.
// See the LICENSE file in the project root.

using System.Text;
using System.Text.RegularExpressions;

namespace FoundryLocalLiveCaption.Core;

/// <summary>区切りの条件。</summary>
public sealed record SegmenterOptions
{
    /// <summary>この時間、断片が届かなければ話の間とみなす。</summary>
    public TimeSpan Pause { get; init; } = TimeSpan.FromSeconds(1.0);

    /// <summary><see cref="MinWords"/> 未満の文は、この長さの間が空くまで次とまとめる。</summary>
    public TimeSpan LongPause { get; init; } = TimeSpan.FromSeconds(2.5);

    /// <summary>この語数を超えたら、間が無くても区切る。</summary>
    public int MaxWords { get; init; } = 30;

    /// <summary>この語数に満たない文は、文末の記号や短い間では区切らない。</summary>
    public int MinWords { get; init; } = 4;
}

/// <summary>
/// 文字起こしの断片（前回からの差分）を足していき、「話の間」「文末の記号」「長さの上限」で文を切り出す。
/// スレッドセーフではない。
/// </summary>
public sealed partial class SentenceSegmenter(SegmenterOptions? options = null)
{
    readonly SegmenterOptions _options = options ?? new();
    readonly StringBuilder _buffer = new();
    TimeSpan _lastFragmentAt;
    int _words;

    /// <summary>まだ文にしていない英語。</summary>
    public string Pending => _buffer.ToString().Trim();

    /// <summary>断片を足す。区切れた文を返す。</summary>
    public IReadOnlyList<string> Append(string fragment, TimeSpan now)
    {
        var sentences = new List<string>();
        if (_buffer.Length == 0) fragment = fragment.TrimStart(' ', '.', ',', '?', '!');
        if (fragment.Length == 0) return sentences;

        var first = true;
        foreach (Match m in Word().Matches(fragment))
        {
            var startsWord = !first || _buffer.Length == 0 || char.IsWhiteSpace(m.Value[0]);
            first = false;
            if (startsWord && _words >= _options.MaxWords) Add(sentences, Flush());
            _buffer.Append(_buffer.Length == 0 ? m.Value.TrimStart() : m.Value);
            if (startsWord) _words++;
        }
        _lastFragmentAt = now;

        if (fragment.TrimEnd() is [.., '.' or '?' or '!'] && _words >= _options.MinWords) Add(sentences, Flush());
        return sentences;
    }

    /// <summary>定期的に呼ぶ。話の間が続いていれば、たまっている文を返す。</summary>
    public string? Tick(TimeSpan now)
    {
        var silence = now - _lastFragmentAt;
        return silence >= _options.LongPause || (silence >= _options.Pause && _words >= _options.MinWords) ? Flush() : null;
    }

    /// <summary>残りを文として返す。</summary>
    public string? Complete() => Flush();

    string? Flush()
    {
        var text = Pending;
        _buffer.Clear();
        _words = 0;
        return text.Length > 0 ? text : null;
    }

    static void Add(List<string> sentences, string? sentence)
    {
        if (sentence is not null) sentences.Add(sentence);
    }

    [GeneratedRegex(@"\s*\S+")]
    private static partial Regex Word();
}
