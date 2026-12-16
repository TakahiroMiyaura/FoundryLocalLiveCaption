// Copyright (c) 2026 Takahiro Miyaura
// SPDX-License-Identifier: BSL-1.0
// Distributed under the Boost Software License, Version 1.0.
// See the LICENSE file in the project root.

package com.example.livecaption.core

import android.content.res.AssetManager
import com.microsoft.foundrylocal.api.ChatClient
import com.microsoft.foundrylocal.api.ChatCompletionRequest
import com.microsoft.foundrylocal.api.ChatMessage
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.filter
import kotlinx.coroutines.flow.map
import org.json.JSONArray

/**
 * 英語の文を日本語の字幕にする。指示と訳の例は Windows 版と同じ shared/ のファイル。
 * SDK のチャットは会話を持たないので、1 文ごとに「指示 + 訳の例 + 訳したい文」を送る。
 */
class Translator(private val client: ChatClient, assets: AssetManager, glossary: Glossary) {
    private val prefix: List<ChatMessage> = buildList {
        val system = assets.open("prompts/translate-system.txt").bufferedReader().use { it.readText() }
        add(ChatMessage(ChatMessage.ROLE_SYSTEM, system.replace("{glossary}", glossary.toPromptText())))
        val examples = JSONArray(assets.open("prompts/translate-examples.json").bufferedReader().use { it.readText() })
        for (i in 0 until examples.length()) {
            val e = examples.getJSONObject(i)
            add(ChatMessage(ChatMessage.ROLE_USER, input(e.getString("en"))))
            add(ChatMessage(ChatMessage.ROLE_ASSISTANT, e.getString("ja")))
        }
    }

    /** 1 文を訳す。訳はトークンごとに返る。 */
    fun translate(english: String): Flow<String> =
        client.completeChatStreaming(
            ChatCompletionRequest(
                messages = prefix + ChatMessage(ChatMessage.ROLE_USER, input(english)),
                temperature = 0.2f,
                maxTokens = 120,
            )
        ).map { it.delta }.filter { it.isNotEmpty() }

    /** 話しかけられたと受け取って返事をしないよう、訳す英語であることを示す形で渡す。 */
    private fun input(english: String) = "English: $english"
}
