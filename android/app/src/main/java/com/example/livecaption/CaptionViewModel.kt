// Copyright (c) 2026 Takahiro Miyaura
// SPDX-License-Identifier: BSL-1.0
// Distributed under the Boost Software License, Version 1.0.
// See the LICENSE file in the project root.

package com.example.livecaption

import android.app.Application
import android.content.Context
import android.util.Log
import androidx.lifecycle.AndroidViewModel
import androidx.lifecycle.viewModelScope
import com.example.livecaption.core.CaptionEngine
import com.example.livecaption.core.CaptionEvent
import com.example.livecaption.core.Glossary
import com.example.livecaption.core.TranscriptWriter
import com.example.livecaption.core.filePcm
import com.example.livecaption.core.micPcm
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.Job
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch
import java.io.File
import java.time.LocalDateTime
import java.time.format.DateTimeFormatter

/** 選べる翻訳のモデル（Foundry Local のカタログの別名）。先頭が既定。 */
val TRANSLATOR_MODELS = listOf("qwen2.5-1.5b", "qwen2.5-7b")

const val LOG_TAG = "LiveCaption"

/** 字幕の 1 行（英語の文とその訳）。 */
data class CaptionLine(val id: Int, val english: String, val japanese: String = "…")

/** 字幕の見た目と、使う用語集・翻訳のモデル。 */
data class CaptionSettings(
    val fontSize: Float = 28f,
    val showEnglish: Boolean = true,
    /** 表示する行数。0 ならすべて。 */
    val maxLines: Int = 0,
    /** 用語集（assets のパス）。 */
    val glossaryPath: String? = null,
    val translatorModel: String = TRANSLATOR_MODELS.first(),
)

data class CaptionUiState(
    val status: String = "",
    val ready: Boolean = false,
    val running: Boolean = false,
    val lines: List<CaptionLine> = emptyList(),
    val pending: String = "",
    val latencySeconds: Double? = null,
    val settings: CaptionSettings = CaptionSettings(),
    val glossaries: List<Pair<String, String?>> = emptyList(),
)

/** 字幕の画面の状態。モデルの準備、開始と停止、記録をする。 */
class CaptionViewModel(application: Application) : AndroidViewModel(application) {
    private val prefs = application.getSharedPreferences("settings", Context.MODE_PRIVATE)
    private val _state = MutableStateFlow(CaptionUiState(settings = loadSettings()))
    val state: StateFlow<CaptionUiState> = _state.asStateFlow()

    private val assets get() = getApplication<Application>().assets
    private var engine: CaptionEngine? = null
    private var engineGlossary: String? = null
    private var preparing: Job? = null
    private var job: Job? = null

    init {
        _state.update { s ->
            s.copy(glossaries = listOf("なし" to null) + Glossary.list(assets).map { (Glossary.load(assets, it).title ?: it) to it })
        }
        prepareEngine()
    }

    private fun setStatus(message: String) {
        Log.i(LOG_TAG, "status: $message")
        _state.update { it.copy(status = message) }
    }

    /** モデルを用意する。その間に翻訳のモデルが替えられていれば、続けてそれに替える。 */
    private fun prepareEngine() {
        if (preparing?.isActive == true) return
        preparing = viewModelScope.launch {
            val settings = _state.value.settings
            try {
                val created = CaptionEngine.create(getApplication(), settings.translatorModel, loadGlossary(settings.glossaryPath), ::setStatus)
                engine = created
                engineGlossary = settings.glossaryPath
                val wanted = _state.value.settings.translatorModel
                if (wanted != settings.translatorModel) created.useTranslatorModel(wanted, ::setStatus)
                setReady(created)
            } catch (e: CancellationException) {
                throw e
            } catch (e: Exception) {
                setStatus("モデルを用意できませんでした: ${e.message}")
            }
        }
    }

    private fun setReady(engine: CaptionEngine) {
        setStatus("準備ができました。すべてこの端末の中で処理します（${engine.asrModelId} / ${engine.translatorModelId}）")
        _state.update { it.copy(ready = true) }
    }

    /** 翻訳のモデルを替える。初回はダウンロードがある。 */
    fun selectTranslatorModel(alias: String) {
        updateSettings { it.copy(translatorModel = alias) }
        val engine = engine ?: return prepareEngine()
        _state.update { it.copy(ready = false) }
        viewModelScope.launch {
            try {
                engine.useTranslatorModel(alias, ::setStatus)
                setReady(engine)
            } catch (e: CancellationException) {
                throw e
            } catch (e: Exception) {
                setStatus("モデルを用意できませんでした: ${e.message}")
            }
        }
    }

    /** 字幕を出す。ふだんはマイク（許可を得てから呼ぶ）、[pcmFile] があればそのファイルを流す。 */
    fun start(pcmFile: File? = null) {
        val engine = engine ?: return
        if (job != null || !_state.value.ready) return
        val glossaryPath = _state.value.settings.glossaryPath
        val dir = File(getApplication<Application>().appFilesDir(), "transcripts").apply { mkdirs() }
        val file = File(dir, LocalDateTime.now().format(DateTimeFormatter.ofPattern("yyyyMMdd-HHmmss")) + ".md")

        _state.update { it.copy(running = true) }
        setStatus("字幕を出しています（${pcmFile?.name ?: "マイク"}）")
        job = viewModelScope.launch {
            try {
                if (glossaryPath != engineGlossary) {
                    engine.useGlossary(loadGlossary(glossaryPath))
                    engineGlossary = glossaryPath
                }
                TranscriptWriter(file).use { writer ->
                    engine.run(pcmFile?.let(::filePcm) ?: micPcm()).collect { e ->
                        if (e is CaptionEvent.TranslationUpdated && e.isComplete) {
                            Log.i(LOG_TAG, "translated #${e.id} ${e.latency.inWholeMilliseconds}ms ${e.japanese}")
                        }
                        writer.handle(e)
                        apply(e)
                    }
                }
                setStatus("止まりました。記録: ${file.absolutePath}")
            } catch (e: CancellationException) {
                setStatus("止めました。記録: ${file.absolutePath}")
                throw e
            } catch (e: Exception) {
                setStatus("止まりました: ${e.message}")
            } finally {
                _state.update { it.copy(running = false, pending = "") }
                job = null
            }
        }
    }

    fun stop() {
        job?.cancel()
    }

    fun clear() = _state.update { it.copy(lines = emptyList()) }

    fun updateSettings(transform: (CaptionSettings) -> CaptionSettings) {
        _state.update { it.copy(settings = transform(it.settings)) }
        val s = _state.value.settings
        prefs.edit()
            .putFloat("fontSize", s.fontSize)
            .putBoolean("showEnglish", s.showEnglish)
            .putInt("maxLines", s.maxLines)
            .putString("glossaryPath", s.glossaryPath)
            .putString("translatorModel", s.translatorModel)
            .apply()
    }

    private fun loadSettings() = CaptionSettings(
        fontSize = prefs.getFloat("fontSize", 28f),
        showEnglish = prefs.getBoolean("showEnglish", true),
        maxLines = prefs.getInt("maxLines", 0),
        glossaryPath = prefs.getString("glossaryPath", null),
        translatorModel = prefs.getString("translatorModel", null)?.takeIf { it in TRANSLATOR_MODELS } ?: TRANSLATOR_MODELS.first(),
    )

    private fun apply(e: CaptionEvent) = _state.update { s ->
        when (e) {
            is CaptionEvent.EnglishPending -> s.copy(pending = e.text)
            is CaptionEvent.SentenceCommitted -> s.copy(lines = (s.lines + CaptionLine(e.id, e.english)).takeLast(MAX_LINES))
            is CaptionEvent.TranslationUpdated -> s.copy(
                lines = s.lines.map { if (it.id == e.id) it.copy(japanese = e.japanese) else it },
                latencySeconds = if (e.isComplete) e.latency.inWholeMilliseconds / 1000.0 else s.latencySeconds,
            )
        }
    }

    private fun loadGlossary(path: String?) = if (path == null) Glossary.Empty else Glossary.load(assets, path)

    override fun onCleared() {
        job?.cancel()
        engine?.close()
    }

    private companion object {
        const val MAX_LINES = 200
    }
}

/** 記録を置くフォルダ（外部ストレージのアプリ用フォルダ。使えなければ内部フォルダ）。 */
fun Context.appFilesDir(): File = getExternalFilesDir(null)?.takeIf { it.isDirectory || it.mkdirs() } ?: filesDir
