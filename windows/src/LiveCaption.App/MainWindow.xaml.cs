// Copyright (c) 2026 Takahiro Miyaura
// SPDX-License-Identifier: BSL-1.0
// Distributed under the Boost Software License, Version 1.0.
// See the LICENSE file in the project root.

using System.Collections.ObjectModel;
using FoundryLocalLiveCaption.Core;
using FoundryLocalLiveCaption.Core.Audio;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace FoundryLocalLiveCaption.App;

/// <summary>字幕の画面。モデルの準備、音の入力の選択、字幕の表示と保存をする。</summary>
public sealed partial class MainWindow : Window
{
    const int MaxLines = 200;

    readonly string _sharedDir = Path.Combine(AppContext.BaseDirectory, "shared");
    CaptionEngine? _engine;
    GlossaryItem? _engineGlossary;
    CancellationTokenSource? _runCts;
    Task? _runTask;
    bool _followLatest = true;
    bool _closing;

    public CaptionSettings Settings { get; } = new();
    public ObservableCollection<CaptionLine> Lines { get; } = [];

    public MainWindow()
    {
        InitializeComponent();
        AppWindow.Resize(new(1280, 720));
        AppWindow.Closing += AppWindow_Closing;

        GlossaryBox.ItemsSource = LoadGlossaries();
        GlossaryBox.SelectedIndex = 0;
        SourceKindBox.SelectedIndex = 0;

        _ = PrepareEngineAsync();
    }

    /// <summary>モデルを用意する。初回はダウンロードがあるので時間がかかる。</summary>
    async Task PrepareEngineAsync()
    {
        try
        {
            var glossary = (GlossaryItem)GlossaryBox.SelectedItem;
            var status = new Progress<string>(m => StatusText.Text = m);
            _engine = await Task.Run(() => CaptionEngine.CreateAsync(
                new CaptionEngineOptions { SharedDirectory = _sharedDir, Glossary = LoadGlossary(glossary) }, status));
            _engineGlossary = glossary;
            StatusText.Text = $"準備ができました（文字起こし: {_engine.AsrModelId} / 翻訳: {_engine.TranslatorModelId}）。すべてこの PC の中で処理します";
            StartButton.IsEnabled = true;
        }
        catch (Exception ex)
        {
            StatusText.Text = $"モデルを用意できませんでした: {ex.Message}";
        }
    }

    async void StartButton_Click(object sender, RoutedEventArgs e)
    {
        if (_runTask is not null)
        {
            await StopAsync();
            return;
        }
        if (_engine is null || SourceBox.SelectedItem is not SourceItem source) return;

        StartButton.IsEnabled = false;
        SetInputsEnabled(false);
        try
        {
            var glossary = (GlossaryItem)GlossaryBox.SelectedItem;
            if (glossary != _engineGlossary)
            {
                StatusText.Text = "用語集を読み込んでいます";
                await _engine.UseGlossaryAsync(LoadGlossary(glossary));
                _engineGlossary = glossary;
            }

            _runCts = new CancellationTokenSource();
            _runTask = RunAsync(source, _runCts.Token);
            StartButton.Content = "停止";
        }
        catch (Exception ex)
        {
            StatusText.Text = $"始められませんでした: {ex.Message}";
            SetInputsEnabled(true);
        }
        finally
        {
            StartButton.IsEnabled = true;
        }
    }

    /// <summary>字幕を流す。止めるまで、届いた変化を画面と記録ファイルに反映する。</summary>
    async Task RunAsync(SourceItem source, CancellationToken ct)
    {
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "FoundryLocalLiveCaption");
        Directory.CreateDirectory(folder);
        var transcriptPath = Path.Combine(folder, $"{DateTime.Now:yyyyMMdd-HHmmss}.md");
        var lines = new Dictionary<int, CaptionLine>();
        StatusText.Text = $"字幕を出しています: {source.Label}";
        try
        {
            using var writer = new TranscriptWriter(transcriptPath);
            await foreach (var e in _engine!.RunAsync(source.Create(), ct))
            {
                writer.Handle(e);
                switch (e)
                {
                    case EnglishPending p:
                        PendingText.Text = p.Text;
                        break;
                    case SentenceCommitted c:
                        var line = new CaptionLine(c.English, Settings);
                        lines[c.Id] = line;
                        Lines.Add(line);
                        if (Lines.Count > MaxLines) Lines.RemoveAt(0);
                        ScrollToLatest();
                        break;
                    case TranslationUpdated t when lines.TryGetValue(t.Id, out var target):
                        target.Japanese = t.Japanese;
                        if (t.IsComplete)
                        {
                            lines.Remove(t.Id);
                            LatencyText.Text = $"訳すまで {t.Latency.TotalSeconds:F1} 秒";
                        }
                        ScrollToLatest();
                        break;
                }
            }
            StatusText.Text = $"止まりました。記録: {transcriptPath}";
        }
        catch (OperationCanceledException)
        {
            StatusText.Text = $"止めました。記録: {transcriptPath}";
        }
        catch (Exception ex)
        {
            StatusText.Text = $"止まりました: {ex.Message}";
        }
        finally
        {
            PendingText.Text = "";
            _runTask = null;
            StartButton.Content = "開始";
            SetInputsEnabled(true);
        }
    }

    async Task StopAsync()
    {
        if (_runTask is not { } running) return;
        StartButton.IsEnabled = false;
        _runCts?.Cancel();
        await running;
        StartButton.IsEnabled = true;
    }

    /// <summary>いちばん下を見ているときだけ、新しい字幕に合わせてスクロールする。</summary>
    void ScrollToLatest()
    {
        if (!_followLatest) return;
        CaptionScroll.UpdateLayout();
        CaptionScroll.ChangeView(null, CaptionScroll.ScrollableHeight, null, disableAnimation: true);
    }

    void CaptionScroll_ViewChanged(object? sender, ScrollViewerViewChangedEventArgs e)
    {
        if (!e.IsIntermediate) _followLatest = CaptionScroll.VerticalOffset >= CaptionScroll.ScrollableHeight - 8;
    }

    void SourceKindBox_SelectionChanged(object sender, SelectionChangedEventArgs e) => LoadSources();

    void RefreshButton_Click(object sender, RoutedEventArgs e) => LoadSources();

    /// <summary>選んだ種類に合わせて、対象（アプリや機器）の一覧を作る。</summary>
    void LoadSources()
    {
        var items = new List<SourceItem>();
        try
        {
            switch (SourceKindBox.SelectedIndex)
            {
                case 0:
                    foreach (var app in WasapiAudioSource.ListAudioApps().OrderByDescending(a => a.IsPlaying))
                        items.Add(new($"{(app.IsPlaying ? "♪ " : "")}{app.Name}（PID {app.ProcessId}）",
                            () => new WasapiAudioSource(CaptureTarget.Process, processId: app.ProcessId)));
                    break;
                case 1:
                case 2:
                    var target = SourceKindBox.SelectedIndex == 1 ? CaptureTarget.Speaker : CaptureTarget.Microphone;
                    foreach (var device in WasapiAudioSource.ListDevices().Where(d => d.Target == target).OrderByDescending(d => d.IsDefault))
                        items.Add(new($"{device.Name}{(device.IsDefault ? "（既定）" : "")}",
                            () => new WasapiAudioSource(target, device.Name)));
                    break;
            }
        }
        catch (Exception ex)
        {
            StatusText.Text = $"一覧を作れませんでした: {ex.Message}";
        }
        SourceBox.ItemsSource = items;
        SourceBox.SelectedIndex = items.Count > 0 ? 0 : -1;
        SourceBox.PlaceholderText = items.Count > 0 ? "" : SourceKindBox.SelectedIndex == 0 ? "音を鳴らしているアプリがありません" : "機器がありません";
    }

    List<GlossaryItem> LoadGlossaries()
    {
        var items = new List<GlossaryItem> { new("なし", null) };
        var dir = Path.Combine(_sharedDir, "glossary");
        if (Directory.Exists(dir))
        {
            foreach (var path in Directory.GetFiles(dir, "*.json"))
                items.Add(new(Glossary.Load(path).Title ?? Path.GetFileNameWithoutExtension(path), path));
        }
        return items;
    }

    static Glossary LoadGlossary(GlossaryItem item) => item.Path is null ? Glossary.Empty : Glossary.Load(item.Path);

    void SetInputsEnabled(bool enabled)
    {
        SourceKindBox.IsEnabled = enabled;
        SourceBox.IsEnabled = enabled;
        GlossaryBox.IsEnabled = enabled;
    }

    void TopMostSwitch_Toggled(object sender, RoutedEventArgs e)
    {
        if (AppWindow.Presenter is OverlappedPresenter presenter) presenter.IsAlwaysOnTop = TopMostSwitch.IsOn;
    }

    /// <summary>閉じる前に字幕を止め、セッションと Foundry Local を閉じる。</summary>
    async void AppWindow_Closing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (_closing) return;
        args.Cancel = true;
        _closing = true;
        await StopAsync();
        if (_engine is not null) await _engine.DisposeAsync();
        Close();
    }
}
