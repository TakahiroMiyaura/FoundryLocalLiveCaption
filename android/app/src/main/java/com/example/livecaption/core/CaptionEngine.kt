// Copyright (c) 2026 Takahiro Miyaura
// SPDX-License-Identifier: BSL-1.0
// Distributed under the Boost Software License, Version 1.0.
// See the LICENSE file in the project root.

package com.example.livecaption.core

import android.content.Context
import com.microsoft.foundrylocal.api.AudioClient
import com.microsoft.foundrylocal.api.AudioStreamResult
import com.microsoft.foundrylocal.api.AudioStreamSettings
import com.microsoft.foundrylocal.api.Configuration
import com.microsoft.foundrylocal.api.FoundryLocalManager
import com.microsoft.foundrylocal.api.Model
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.NonCancellable
import kotlinx.coroutines.channels.Channel
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.buffer
import kotlinx.coroutines.flow.channelFlow
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import java.util.concurrent.atomic.AtomicLong
import kotlin.time.Duration
import kotlin.time.Duration.Companion.milliseconds
import kotlin.time.TimeSource

/** 字幕の変化。画面はこれを受けて表示を更新する。 */
sealed interface CaptionEvent {
    /** まだ文になっていない英語。 */
    data class EnglishPending(val text: String) : CaptionEvent
    /** 英語の文が確定した。[audioTime] は音声の先頭からの位置。 */
    data class SentenceCommitted(val id: Int, val english: String, val audioTime: Duration) : CaptionEvent
    /** 訳の途中経過と完了。[latency] は文が確定してからの時間。 */
    data class TranslationUpdated(val id: Int, val japanese: String, val isComplete: Boolean, val latency: Duration) : CaptionEvent
}

/**
 * Foundry Local の準備から字幕を流すまで（Windows 版の CaptionEngine と同じ役割）。
 * 音声 → 文字起こし → 文の区切り → 翻訳 を別々のコルーチンで回す。
 */
class CaptionEngine private constructor(
    private val manager: FoundryLocalManager,
    private val context: Context,
    private val asrModel: Model,
    private val asr: AudioClient,
    private var chatModel: Model,
    private var glossary: Glossary,
    private var translator: Translator,
) : AutoCloseable {

    val asrModelId: String get() = asrModel.info.name
    val translatorModelId: String get() = chatModel.info.name

    companion object {
        const val ASR_MODEL = "nemotron-speech-streaming-en-0.6b"

        /** モデルを用意する（初回はダウンロードする）。[onStatus] に進み具合を伝える。 */
        suspend fun create(context: Context, translatorModel: String, glossary: Glossary, onStatus: (String) -> Unit) =
            withContext(Dispatchers.Default) {
                onStatus("Foundry Local を準備しています")
                val manager = FoundryLocalManager.create(
                    context.applicationContext,
                    Configuration(appName = "FoundryLocalLiveCaption", disableTelemetry = true),
                )
                val chat = prepare(manager, translatorModel, "翻訳", onStatus)
                val asr = prepare(manager, ASR_MODEL, "文字起こし", onStatus)
                val translator = Translator(chat.createChatClient(), context.assets, glossary)
                CaptionEngine(manager, context.applicationContext, asr, asr.createAudioClient(), chat, glossary, translator)
            }

        /** 別名（alias）でモデルを探し、ダウンロードと読み込みをする。 */
        private suspend fun prepare(manager: FoundryLocalManager, alias: String, label: String, onStatus: (String) -> Unit): Model {
            val catalog = manager.getCatalog()
            val models = catalog.listModels()
            val info = models.filter { it.alias.equals(alias, ignoreCase = true) }
                .ifEmpty { models.filter { it.name.startsWith(alias, ignoreCase = true) } }
                .minByOrNull { it.fileSizeMb }
                ?: error("モデルがカタログにありません: $alias")
            val model = catalog.getModel(if (':' in info.name) info.name else "${info.name}:${info.version}")
            if (!model.isCached()) {
                model.download(progress = { onStatus("${label}のモデルをダウンロードしています: $alias ${it.toInt()}%") })
            }
            if (!model.isLoaded()) {
                onStatus("${label}のモデルを読み込んでいます: $alias")
                model.load()
            }
            return model
        }
    }

    /** 用語集を替える。字幕を流していない間に呼ぶ。 */
    suspend fun useGlossary(glossary: Glossary) {
        this.glossary = glossary
        translator = Translator(chatModel.createChatClient(), context.assets, glossary)
    }

    /** 翻訳のモデルを替え、前のモデルはメモリから外す。字幕を流していない間に呼ぶ。 */
    suspend fun useTranslatorModel(alias: String, onStatus: (String) -> Unit) = withContext(Dispatchers.Default) {
        val next = prepare(manager, alias, "翻訳", onStatus)
        if (next.info.name == chatModel.info.name) return@withContext
        runCatching { chatModel.unload() }
        chatModel = next
        translator = Translator(next.createChatClient(), context.assets, glossary)
    }

    /** 音声を字幕にする。止めるときは集めているコルーチンを取り消す。 */
    fun run(pcm: Flow<ByteArray>): Flow<CaptionEvent> = channelFlow {
        data class Sentence(val id: Int, val english: String, val committedAt: TimeSource.Monotonic.ValueTimeMark)

        val sentences = Channel<Sentence>(Channel.UNLIMITED)
        val segmenter = SentenceSegmenter()
        val clock = TimeSource.Monotonic.markNow()
        val fedBytes = AtomicLong()
        val translator = translator
        var nextId = 0

        fun commit(english: String?) {
            if (english == null) return
            val id = ++nextId
            trySend(CaptionEvent.SentenceCommitted(id, english, (fedBytes.get() * 1000 / Pcm.BYTES_PER_SECOND).milliseconds))
            sentences.trySend(Sentence(id, english, TimeSource.Monotonic.markNow()))
        }

        fun update(block: SentenceSegmenter.() -> List<String?>) = synchronized(segmenter) {
            segmenter.block().forEach(::commit)
            trySend(CaptionEvent.EnglishPending(segmenter.pending))
        }

        val transcribe = launch(Dispatchers.Default) {
            val session = asr.createStreamSession(AudioStreamSettings(Pcm.SAMPLE_RATE, 1, 16, "en"))
            fun handle(r: AudioStreamResult) {
                if (r.text.isNotEmpty() || r.isFinal) update {
                    append(r.text, clock.elapsedNow()) + if (r.isFinal) listOf(complete()) else emptyList()
                }
            }
            try {
                pcm.buffer(Channel.UNLIMITED).collect { chunk ->
                    fedBytes.addAndGet(chunk.size.toLong())
                    handle(session.pushAudioChunk(chunk))
                }
            } finally {
                withContext(NonCancellable) {
                    runCatching { session.stop() }
                    update { listOf(complete()) }
                    sentences.close()
                }
            }
        }

        val tick = launch(Dispatchers.Default) {
            while (isActive) {
                delay(200)
                update { listOf(tick(clock.elapsedNow())) }
            }
        }

        launch(Dispatchers.Default) {
            for (s in sentences) {
                val ja = StringBuilder()
                translator.translate(s.english).collect { token ->
                    ja.append(token)
                    send(CaptionEvent.TranslationUpdated(s.id, ja.toString().trim(), false, s.committedAt.elapsedNow()))
                }
                send(CaptionEvent.TranslationUpdated(s.id, ja.toString().trim(), true, s.committedAt.elapsedNow()))
            }
            tick.cancel()
        }
        transcribe.join()
    }

    override fun close() = manager.close()
}
