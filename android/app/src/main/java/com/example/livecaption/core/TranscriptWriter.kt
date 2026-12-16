// Copyright (c) 2026 Takahiro Miyaura
// SPDX-License-Identifier: BSL-1.0
// Distributed under the Boost Software License, Version 1.0.
// See the LICENSE file in the project root.

package com.example.livecaption.core

import java.io.File
import java.time.LocalDateTime
import java.time.format.DateTimeFormatter
import kotlin.time.Duration

/** 確定した字幕を、時刻付きの Markdown として保存する（Windows 版と同じ形）。 */
class TranscriptWriter(file: File) : AutoCloseable {
    private val writer = file.bufferedWriter()
    private val english = mutableMapOf<Int, Pair<String, Duration>>()

    init {
        writer.appendLine("# Transcript ${LocalDateTime.now().format(DateTimeFormatter.ofPattern("yyyy-MM-dd HH:mm"))}")
        writer.appendLine()
        writer.flush()
    }

    fun handle(e: CaptionEvent) {
        when (e) {
            is CaptionEvent.SentenceCommitted -> english[e.id] = e.english to e.audioTime
            is CaptionEvent.TranslationUpdated -> if (e.isComplete) {
                val (en, at) = english.remove(e.id) ?: return
                val time = at.toComponents { h, m, s, _ -> "%02d:%02d:%02d".format(h, m, s) }
                writer.appendLine("**[$time]** $en")
                writer.appendLine("> ${e.japanese}")
                writer.appendLine()
                writer.flush()
            }
            is CaptionEvent.EnglishPending -> {}
        }
    }

    override fun close() = writer.close()
}
