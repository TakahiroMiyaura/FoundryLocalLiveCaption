// Copyright (c) 2026 Takahiro Miyaura
// SPDX-License-Identifier: BSL-1.0
// Distributed under the Boost Software License, Version 1.0.
// See the LICENSE file in the project root.

package com.example.livecaption.core

import android.annotation.SuppressLint
import android.media.AudioFormat
import android.media.AudioRecord
import android.media.MediaRecorder
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.currentCoroutineContext
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.flow
import kotlinx.coroutines.flow.flowOn
import kotlinx.coroutines.isActive
import java.io.File

/** 音声の形式（16kHz・モノラル・16bit）。Nemotron のライブ文字起こしに合わせる。 */
object Pcm {
    const val SAMPLE_RATE = 16_000
    const val BYTES_PER_SECOND = SAMPLE_RATE * 2
    const val CHUNK_BYTES = BYTES_PER_SECOND / 10
}

/** マイクの音を 100ms ずつ返す。RECORD_AUDIO の許可を得てから呼ぶ。 */
@SuppressLint("MissingPermission")
fun micPcm(): Flow<ByteArray> = flow {
    val minBuffer = AudioRecord.getMinBufferSize(Pcm.SAMPLE_RATE, AudioFormat.CHANNEL_IN_MONO, AudioFormat.ENCODING_PCM_16BIT)
    val recorder = AudioRecord(
        MediaRecorder.AudioSource.VOICE_RECOGNITION,
        Pcm.SAMPLE_RATE,
        AudioFormat.CHANNEL_IN_MONO,
        AudioFormat.ENCODING_PCM_16BIT,
        maxOf(minBuffer, Pcm.CHUNK_BYTES * 4),
    )
    check(recorder.state == AudioRecord.STATE_INITIALIZED) { "マイクを開けません" }
    try {
        recorder.startRecording()
        val buffer = ByteArray(Pcm.CHUNK_BYTES)
        while (currentCoroutineContext().isActive) {
            val read = recorder.read(buffer, 0, buffer.size)
            check(read >= 0) { "マイクから読めません: $read" }
            if (read > 0) emit(buffer.copyOf(read))
        }
    } finally {
        recorder.release()
    }
}.flowOn(Dispatchers.IO)

/** PCM のファイルを、実際の時間の速さで 100ms ずつ返す（録画した講演で試すとき）。 */
fun filePcm(file: File): Flow<ByteArray> = flow {
    val started = System.nanoTime()
    var sent = 0L
    file.inputStream().buffered().use { input ->
        val buffer = ByteArray(Pcm.CHUNK_BYTES)
        while (true) {
            val read = input.readNBytes(buffer, 0, buffer.size)
            if (read <= 0) break
            emit(buffer.copyOf(read))
            sent += read
            delay(sent * 1000 / Pcm.BYTES_PER_SECOND - (System.nanoTime() - started) / 1_000_000)
        }
    }
}.flowOn(Dispatchers.IO)
