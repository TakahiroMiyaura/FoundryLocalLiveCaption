// Copyright (c) 2026 Takahiro Miyaura
// SPDX-License-Identifier: BSL-1.0
// Distributed under the Boost Software License, Version 1.0.
// See the LICENSE file in the project root.

package com.example.livecaption.core

import android.content.res.AssetManager
import org.json.JSONObject

/** 用語集の 1 語。[heard] は文字起こしで誤って出やすい書き方。 */
data class GlossaryTerm(val term: String, val ja: String?, val heard: List<String>, val note: String?)

/** 講演ごとの用語集（shared/glossary の JSON）。翻訳の指示に埋め込む。 */
data class Glossary(val title: String?, val terms: List<GlossaryTerm>) {
    fun toPromptText(): String =
        if (terms.isEmpty()) "(none)"
        else terms.joinToString("\n") { t ->
            buildString {
                append("- ").append(t.term)
                if (t.heard.isNotEmpty()) append(" (may be misrecognized as: ").append(t.heard.joinToString(", ")).append(")")
                append(" => ").append(t.ja ?: t.term)
                if (t.note != null) append(" / ").append(t.note)
            }
        }

    companion object {
        val Empty = Glossary(null, emptyList())

        fun load(assets: AssetManager, path: String): Glossary {
            val json = JSONObject(assets.open(path).bufferedReader().use { it.readText() })
            val terms = json.getJSONArray("terms")
            return Glossary(
                json.optString("title").ifEmpty { null },
                (0 until terms.length()).map { i ->
                    val t = terms.getJSONObject(i)
                    GlossaryTerm(
                        term = t.getString("term"),
                        ja = t.optString("ja").ifEmpty { null },
                        heard = t.optJSONArray("heard")?.let { a -> (0 until a.length()).map(a::getString) } ?: emptyList(),
                        note = t.optString("note").ifEmpty { null },
                    )
                },
            )
        }

        /** assets/glossary にある用語集のパス。 */
        fun list(assets: AssetManager): List<String> =
            assets.list("glossary")?.filter { it.endsWith(".json") }?.map { "glossary/$it" } ?: emptyList()
    }
}
