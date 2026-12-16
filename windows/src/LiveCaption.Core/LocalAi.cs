// Copyright (c) 2026 Takahiro Miyaura
// SPDX-License-Identifier: BSL-1.0
// Distributed under the Boost Software License, Version 1.0.
// See the LICENSE file in the project root.

using Microsoft.AI.Foundry.Local;
using Microsoft.Extensions.Logging.Abstractions;

namespace FoundryLocalLiveCaption.Core;

/// <summary>Foundry Local の初期化とモデルの準備。推論はすべてこのプロセスの中で行う。</summary>
public static class LocalAi
{
    /// <summary>Foundry Local を初期化する。不要なテレメトリは送らない。</summary>
    public static async Task<ICatalog> InitializeAsync(CancellationToken ct = default)
    {
        if (!FoundryLocalManager.IsInitialized)
        {
            var config = new Configuration { AppName = "FoundryLocalLiveCaption", DisableNonessentialTelemetry = true };
            await FoundryLocalManager.CreateAsync(config, NullLogger.Instance, ct);
        }
        return await FoundryLocalManager.Instance.GetCatalogAsync(ct);
    }

    /// <summary>
    /// モデルをダウンロードして読み込む。<paramref name="aliasOrId"/> は別名（phi-4-mini）か、
    /// 版を含む ID（phi-4-mini-instruct-vitis-npu:2）。
    /// </summary>
    public static async Task<IModel> PrepareModelAsync(ICatalog catalog, string aliasOrId, string label, IProgress<string>? status = null, CancellationToken ct = default)
    {
        var model = (aliasOrId.Contains(':') ? await catalog.GetModelVariantAsync(aliasOrId, ct) : await catalog.GetModelAsync(aliasOrId, ct))
            ?? throw new InvalidOperationException($"モデルがカタログにありません: {aliasOrId}");
        await model.DownloadAsync(p => status?.Report($"{label}のモデルをダウンロードしています: {aliasOrId} {p:F0}%"), ct);
        status?.Report($"{label}のモデルを読み込んでいます: {aliasOrId}");
        await model.LoadAsync(ct);
        return model;
    }

    public static void Shutdown()
    {
        if (FoundryLocalManager.IsInitialized) FoundryLocalManager.Instance.Dispose();
    }
}
