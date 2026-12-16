// Copyright (c) 2026 Takahiro Miyaura
// SPDX-License-Identifier: BSL-1.0
// Distributed under the Boost Software License, Version 1.0.
// See the LICENSE file in the project root.

using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Threading.Channels;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using NAudio.Wave;

namespace FoundryLocalLiveCaption.Core.Audio;

/// <summary>どこの音を取るか。</summary>
public enum CaptureTarget
{
    /// <summary>PC で鳴っている音（スピーカーへ出ている音をそのまま取る。ループバック）。</summary>
    Speaker,
    /// <summary>マイク。</summary>
    Microphone,
    /// <summary>指定したアプリ（とその子プロセス）が鳴らしている音だけ。</summary>
    Process,
}

/// <summary>
/// Windows の音（WASAPI）を PCM 16kHz・モノラル・16bit で流す。形式の変換は Windows に任せ、
/// 音が届かない間（スピーカーで何も鳴っていないとき）は無音を足す。
/// </summary>
public sealed class WasapiAudioSource(CaptureTarget target, string? deviceName = null, int processId = 0) : IAudioSource
{
    static readonly WaveFormat Format = new(AudioFormat.SampleRate, AudioFormat.BitsPerSample, AudioFormat.Channels);
    const int ChunkBytes = AudioFormat.BytesPerSecond / 10;

    public async IAsyncEnumerable<ReadOnlyMemory<byte>> ReadAsync([EnumeratorCancellation] CancellationToken ct)
    {
        await using var recorder = await BuildRecorderAsync();
        var chunks = Channel.CreateUnbounded<byte[]>(new UnboundedChannelOptions { SingleReader = true });
        recorder.DataAvailable += (data, flags, _, _) =>
        {
            var copy = (flags & AudioClientBufferFlags.Silent) != 0 ? new byte[data.Length] : data.ToArray();
            chunks.Writer.TryWrite(copy);
        };
        recorder.RecordingStopped += (_, e) => chunks.Writer.TryComplete(e.Exception);
        recorder.StartRecording();

        var clock = Stopwatch.StartNew();
        long sentBytes = 0;
        try
        {
            while (!ct.IsCancellationRequested)
            {
                byte[]? chunk = null;
                using (var wait = CancellationTokenSource.CreateLinkedTokenSource(ct))
                {
                    wait.CancelAfter(TimeSpan.FromMilliseconds(200));
                    try
                    {
                        if (!await chunks.Reader.WaitToReadAsync(wait.Token)) break;
                        chunks.Reader.TryRead(out chunk);
                    }
                    catch (OperationCanceledException) when (!ct.IsCancellationRequested) { }
                }

                if (chunk is null)
                {
                    var behind = (long)(clock.Elapsed.TotalSeconds * AudioFormat.BytesPerSecond) - sentBytes;
                    behind -= behind % 2;
                    if (behind < ChunkBytes) continue;
                    chunk = new byte[behind];
                }

                sentBytes += chunk.Length;
                yield return chunk;
            }
        }
        finally
        {
            recorder.StopRecording();
        }
    }

    async Task<WasapiRecorder> BuildRecorderAsync()
    {
        var builder = new WasapiRecorderBuilder().WithFormat(Format).WithBufferLength(100);
        switch (target)
        {
            case CaptureTarget.Speaker:
                builder.WithLoopbackCapture();
                if (deviceName is not null) builder.WithDevice(FindDevice(DataFlow.Render, deviceName));
                break;
            case CaptureTarget.Microphone:
                builder.WithDevice(deviceName is null
                    ? new MMDeviceEnumerator().GetDefaultAudioEndpoint(DataFlow.Capture, Role.Console)
                    : FindDevice(DataFlow.Capture, deviceName));
                break;
            case CaptureTarget.Process:
                builder.WithProcessLoopback((uint)processId, ProcessLoopbackMode.IncludeTargetProcessTree);
                break;
        }
        return await builder.BuildAsync();
    }

    /// <summary>名前の一部で機器を探す。</summary>
    static MMDevice FindDevice(DataFlow flow, string nameContains) =>
        new MMDeviceEnumerator().EnumerateAudioEndPoints(flow, DeviceState.Active)
            .FirstOrDefault(d => d.FriendlyName.Contains(nameContains, StringComparison.OrdinalIgnoreCase))
        ?? throw new ArgumentException($"音の機器が見つかりません: {nameContains}");

    /// <summary>既定のスピーカーに音声セッションを持つアプリを返す。</summary>
    public static IEnumerable<(int ProcessId, string Name, bool IsPlaying)> ListAudioApps()
    {
        var device = new MMDeviceEnumerator().GetDefaultAudioEndpoint(DataFlow.Render, Role.Console);
        var sessions = device.AudioSessionManager.Sessions;
        var seen = new HashSet<int>();
        for (var i = 0; i < sessions.Count; i++)
        {
            var session = sessions[i];
            var pid = (int)session.GetProcessID;
            if (session.IsSystemSoundsSession || pid == 0 || !seen.Add(pid)) continue;
            string name;
            try
            {
                using var process = Process.GetProcessById(pid);
                name = string.IsNullOrEmpty(process.MainWindowTitle) ? process.ProcessName : $"{process.ProcessName}（{process.MainWindowTitle}）";
            }
            catch (ArgumentException) { continue; }
            yield return (pid, name, session.State == AudioSessionState.AudioSessionStateActive);
        }
    }

    /// <summary>使える機器の名前を返す（スピーカー・マイク）。</summary>
    public static IEnumerable<(CaptureTarget Target, string Name, bool IsDefault)> ListDevices()
    {
        var enumerator = new MMDeviceEnumerator();
        foreach (var (flow, kind) in new[] { (DataFlow.Render, CaptureTarget.Speaker), (DataFlow.Capture, CaptureTarget.Microphone) })
        {
            var defaultId = enumerator.TryGetDefaultAudioEndpoint(flow, Role.Console, out var def) ? def!.ID : null;
            foreach (var d in enumerator.EnumerateAudioEndPoints(flow, DeviceState.Active))
                yield return (kind, d.FriendlyName, d.ID == defaultId);
        }
    }
}
