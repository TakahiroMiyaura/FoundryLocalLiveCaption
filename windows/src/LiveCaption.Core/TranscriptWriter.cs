// Copyright (c) 2026 Takahiro Miyaura
// SPDX-License-Identifier: BSL-1.0
// Distributed under the Boost Software License, Version 1.0.
// See the LICENSE file in the project root.

namespace FoundryLocalLiveCaption.Core;

/// <summary>確定した字幕を、時刻付きの Markdown として保存する。</summary>
public sealed class TranscriptWriter(string path, TimeSpan offset = default) : IDisposable
{
    readonly StreamWriter _writer = new(path, append: false) { AutoFlush = true };
    readonly Dictionary<int, string> _english = new();
    readonly Dictionary<int, TimeSpan> _times = new();
    bool _headerWritten;

    public void Handle(CaptionEvent e)
    {
        if (!_headerWritten)
        {
            _writer.WriteLine($"# Transcript {DateTime.Now:yyyy-MM-dd HH:mm}");
            _writer.WriteLine();
            _headerWritten = true;
        }
        switch (e)
        {
            case SentenceCommitted s:
                _english[s.Id] = s.English;
                _times[s.Id] = s.AudioTime + offset;
                break;
            case TranslationUpdated { IsComplete: true } t when _english.Remove(t.Id, out var en):
                _times.Remove(t.Id, out var at);
                _writer.WriteLine($"**[{at:hh\\:mm\\:ss}]** {en}");
                _writer.WriteLine($"> {t.Japanese}");
                _writer.WriteLine();
                break;
        }
    }

    public void Dispose() => _writer.Dispose();
}
