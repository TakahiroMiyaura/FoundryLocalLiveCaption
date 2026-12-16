// Copyright (c) 2026 Takahiro Miyaura
// SPDX-License-Identifier: BSL-1.0
// Distributed under the Boost Software License, Version 1.0.
// See the LICENSE file in the project root.

package com.example.livecaption.core

import kotlin.time.Duration
import kotlin.time.Duration.Companion.seconds

/** 区切りの条件。値は Windows 版と同じ。 */
data class SegmenterOptions(
    /** この時間、断片が届かなければ話の間とみなす。 */
    val pause: Duration = 1.0.seconds,
    /** [minWords] 未満の文は、この長さの間が空くまで次とまとめる。 */
    val longPause: Duration = 2.5.seconds,
    /** この語数を超えたら、間が無くても区切る。 */
    val maxWords: Int = 30,
    /** この語数に満たない文は、文末の記号や短い間では区切らない。 */
    val minWords: Int = 4,
)

/**
 * 文字起こしの断片（前回からの差分）を足していき、「話の間」「文末の記号」「長さの上限」で文を切り出す。
 * スレッドセーフではない。
 */
class SentenceSegmenter(private val options: SegmenterOptions = SegmenterOptions()) {
    private val buffer = StringBuilder()
    private var lastFragmentAt = Duration.ZERO
    private var words = 0

    /** まだ文にしていない英語。 */
    val pending: String get() = buffer.toString().trim()

    /** 断片を足す。区切れた文を返す。 */
    fun append(fragment: String, now: Duration): List<String> {
        val sentences = mutableListOf<String>()
        val text = if (buffer.isEmpty()) fragment.trimStart(' ', '.', ',', '?', '!') else fragment
        if (text.isEmpty()) return sentences

        WORD.findAll(text).forEachIndexed { i, m ->
            val startsWord = i > 0 || buffer.isEmpty() || m.value[0].isWhitespace()
            if (startsWord && words >= options.maxWords) flush()?.let(sentences::add)
            buffer.append(if (buffer.isEmpty()) m.value.trimStart() else m.value)
            if (startsWord) words++
        }
        lastFragmentAt = now

        if (text.trimEnd().let { it.isNotEmpty() && it.last() in ".?!" } && words >= options.minWords) flush()?.let(sentences::add)
        return sentences
    }

    /** 定期的に呼ぶ。話の間が続いていれば、たまっている文を返す。 */
    fun tick(now: Duration): String? {
        val silence = now - lastFragmentAt
        val paused = silence >= options.longPause || (silence >= options.pause && words >= options.minWords)
        return if (paused) flush() else null
    }

    /** 残りを文として返す。 */
    fun complete(): String? = flush()

    private fun flush(): String? {
        val text = pending
        buffer.clear()
        words = 0
        return text.ifEmpty { null }
    }

    private companion object {
        val WORD = Regex("""\s*\S+""")
    }
}
