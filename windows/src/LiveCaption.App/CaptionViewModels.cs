// Copyright (c) 2026 Takahiro Miyaura
// SPDX-License-Identifier: BSL-1.0
// Distributed under the Boost Software License, Version 1.0.
// See the LICENSE file in the project root.

using System.ComponentModel;
using System.Runtime.CompilerServices;
using FoundryLocalLiveCaption.Core.Audio;
using Microsoft.UI.Xaml;

namespace FoundryLocalLiveCaption.App;

/// <summary>変更を画面に知らせる。</summary>
public abstract class Observable : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected void Set<T>(ref T field, T value, [CallerMemberName] string? name = null, params string[] also)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        PropertyChanged?.Invoke(this, new(name));
        foreach (var other in also) PropertyChanged?.Invoke(this, new(other));
    }
}

/// <summary>字幕の見た目。</summary>
public sealed class CaptionSettings : Observable
{
    double _fontSize = 32;
    bool _showEnglish = true;

    /// <summary>日本語の文字の大きさ。英語はその半分。</summary>
    public double FontSize
    {
        get => _fontSize;
        set => Set(ref _fontSize, value, also: nameof(EnglishFontSize));
    }

    public double EnglishFontSize => Math.Max(12, _fontSize * 0.5);

    public bool ShowEnglish
    {
        get => _showEnglish;
        set => Set(ref _showEnglish, value, also: nameof(EnglishVisibility));
    }

    public Visibility EnglishVisibility => _showEnglish ? Visibility.Visible : Visibility.Collapsed;
}

/// <summary>字幕の 1 行（英語の文とその訳）。</summary>
public sealed class CaptionLine(string english, CaptionSettings settings) : Observable
{
    string _japanese = "…";

    public string English { get; } = english;
    public CaptionSettings Settings { get; } = settings;

    public string Japanese
    {
        get => _japanese;
        set => Set(ref _japanese, value);
    }
}

/// <summary>音の入力の候補（画面の一覧に出す）。</summary>
public sealed record SourceItem(string Label, Func<IAudioSource> Create);

/// <summary>用語集の候補。</summary>
public sealed record GlossaryItem(string Label, string? Path);
