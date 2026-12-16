// Copyright (c) 2026 Takahiro Miyaura
// SPDX-License-Identifier: BSL-1.0
// Distributed under the Boost Software License, Version 1.0.
// See the LICENSE file in the project root.

using System.Text;
using System.Text.Json;

namespace FoundryLocalLiveCaption.Core;

/// <summary>用語集の 1 項目。<see cref="Heard"/> は音声認識が聞き間違えやすい形。</summary>
public sealed record GlossaryTerm(string Term, string? Ja = null, string[]? Heard = null, string? Note = null);

/// <summary>講演ごとの用語集（shared/glossary/*.json）。翻訳の指示に埋め込む。</summary>
public sealed record Glossary(string? Title, GlossaryTerm[] Terms)
{
    public static Glossary Empty { get; } = new(null, []);

    static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    public static Glossary Load(string path) =>
        JsonSerializer.Deserialize<Glossary>(File.ReadAllText(path), JsonOptions) ?? Empty;

    /// <summary>翻訳の指示に入れる形にする。</summary>
    public string ToPromptText()
    {
        if (Terms.Length == 0) return "(none)";
        var sb = new StringBuilder();
        foreach (var t in Terms)
        {
            sb.Append("- ").Append(t.Term);
            if (t.Heard is { Length: > 0 }) sb.Append(" (may be misrecognized as: ").AppendJoin(", ", t.Heard).Append(')');
            sb.Append(" => ").Append(t.Ja ?? t.Term);
            if (t.Note is not null) sb.Append(" / ").Append(t.Note);
            sb.AppendLine();
        }
        return sb.ToString().TrimEnd();
    }
}
