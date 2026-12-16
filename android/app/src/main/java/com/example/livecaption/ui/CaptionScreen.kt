// Copyright (c) 2026 Takahiro Miyaura
// SPDX-License-Identifier: BSL-1.0
// Distributed under the Boost Software License, Version 1.0.
// See the LICENSE file in the project root.

package com.example.livecaption.ui

import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.safeDrawingPadding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.lazy.rememberLazyListState
import androidx.compose.foundation.selection.selectable
import androidx.compose.material3.Button
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.ModalBottomSheet
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.RadioButton
import androidx.compose.material3.Slider
import androidx.compose.material3.Switch
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.font.FontStyle
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.example.livecaption.CaptionLine
import com.example.livecaption.CaptionSettings
import com.example.livecaption.CaptionUiState
import com.example.livecaption.TRANSLATOR_MODELS
import kotlin.math.roundToInt

private val EnglishColor = Color(0xFF9AA0A6)
private val PendingColor = Color(0xFF6B7280)
private val CaptionSettings.englishFontSize get() = (fontSize * 0.5f).coerceAtLeast(12f).sp

/** 字幕の画面。黒地に英語（小さく灰色）と日本語（大きく白）。AR グラスでは黒が透ける。 */
@Composable
fun CaptionScreen(
    state: CaptionUiState,
    onStart: () -> Unit,
    onStop: () -> Unit,
    onClear: () -> Unit,
    onSettingsChange: ((CaptionSettings) -> CaptionSettings) -> Unit,
    onSelectTranslatorModel: (String) -> Unit,
) {
    var showSettings by remember { mutableStateOf(false) }

    Column(
        Modifier
            .fillMaxSize()
            .background(Color.Black)
            .safeDrawingPadding()
    ) {
        Row(
            Modifier.fillMaxWidth().padding(horizontal = 16.dp, vertical = 8.dp),
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.spacedBy(8.dp),
        ) {
            if (state.running) {
                Button(onClick = onStop) { Text("停止") }
            } else {
                Button(onClick = onStart, enabled = state.ready) { Text("開始") }
            }
            OutlinedButton(onClick = { showSettings = true }) { Text("表示") }
            OutlinedButton(onClick = onClear, enabled = state.lines.isNotEmpty()) { Text("消去") }
            Spacer(Modifier.weight(1f))
            state.latencySeconds?.let {
                Text("訳すまで %.1f 秒".format(it), color = EnglishColor, style = MaterialTheme.typography.labelMedium)
            }
        }

        Captions(state, Modifier.weight(1f).fillMaxWidth())

        Text(
            state.status,
            color = EnglishColor,
            style = MaterialTheme.typography.labelSmall,
            maxLines = 2,
            modifier = Modifier.padding(horizontal = 16.dp, vertical = 6.dp),
        )
    }

    if (showSettings) {
        SettingsSheet(state, onSettingsChange, onSelectTranslatorModel, onDismiss = { showSettings = false })
    }
}

@Composable
private fun Captions(state: CaptionUiState, modifier: Modifier) {
    val settings = state.settings
    val lines = if (settings.maxLines > 0) state.lines.takeLast(settings.maxLines) else state.lines
    val listState = rememberLazyListState()

    val last = lines.lastOrNull()
    LaunchedEffect(lines.size, last?.japanese, state.pending) {
        val info = listState.layoutInfo
        val atBottom = info.visibleItemsInfo.lastOrNull()?.index?.let { it >= info.totalItemsCount - 3 } ?: true
        if (atBottom && info.totalItemsCount > 0) listState.scrollToItem(info.totalItemsCount - 1)
    }

    LazyColumn(
        modifier.padding(horizontal = 20.dp),
        state = listState,
        verticalArrangement = Arrangement.spacedBy(14.dp),
    ) {
        items(lines, key = { it.id }) { CaptionItem(it, settings) }
        if (state.pending.isNotEmpty()) {
            item(key = "pending") {
                Text(
                    state.pending,
                    color = PendingColor,
                    fontStyle = FontStyle.Italic,
                    fontSize = settings.englishFontSize,
                )
            }
        }
    }
}

@Composable
private fun CaptionItem(line: CaptionLine, settings: CaptionSettings) {
    Column {
        if (settings.showEnglish) {
            Text(line.english, color = EnglishColor, fontSize = settings.englishFontSize)
        }
        Text(
            line.japanese,
            color = Color.White,
            fontSize = settings.fontSize.sp,
            lineHeight = (settings.fontSize * 1.35f).sp,
        )
    }
}

@Composable
private fun Choice(label: String, selected: Boolean, enabled: Boolean, onClick: () -> Unit) {
    Row(
        Modifier.fillMaxWidth().selectable(selected = selected, enabled = enabled, onClick = onClick),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        RadioButton(selected = selected, onClick = null, enabled = enabled)
        Spacer(Modifier.width(8.dp))
        Text(label)
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
private fun SettingsSheet(
    state: CaptionUiState,
    onSettingsChange: ((CaptionSettings) -> CaptionSettings) -> Unit,
    onSelectTranslatorModel: (String) -> Unit,
    onDismiss: () -> Unit,
) {
    val s = state.settings
    ModalBottomSheet(onDismissRequest = onDismiss) {
        Column(Modifier.padding(horizontal = 24.dp).padding(bottom = 32.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
            Text("文字の大きさ: ${s.fontSize.roundToInt()}")
            Slider(
                value = s.fontSize,
                onValueChange = { v -> onSettingsChange { it.copy(fontSize = v) } },
                valueRange = 16f..64f,
                steps = 23,
            )
            Text("表示する行数: ${if (s.maxLines == 0) "すべて" else s.maxLines}")
            Slider(
                value = s.maxLines.toFloat(),
                onValueChange = { v -> onSettingsChange { it.copy(maxLines = v.roundToInt()) } },
                valueRange = 0f..10f,
                steps = 9,
            )
            Row(verticalAlignment = Alignment.CenterVertically) {
                Text("英語も出す", Modifier.weight(1f))
                Switch(checked = s.showEnglish, onCheckedChange = { v -> onSettingsChange { it.copy(showEnglish = v) } })
            }
            HorizontalDivider()
            Text("用語集" + if (state.running) "（止めてから替えられます）" else "")
            state.glossaries.forEach { (label, path) ->
                Choice(label, selected = s.glossaryPath == path, enabled = !state.running) {
                    onSettingsChange { it.copy(glossaryPath = path) }
                }
            }
            HorizontalDivider()
            Text("翻訳のモデル（小さいほど速い。初回はダウンロードがあります）")
            TRANSLATOR_MODELS.forEach { model ->
                Choice(model, selected = s.translatorModel == model, enabled = !state.running && state.ready) {
                    onSelectTranslatorModel(model)
                }
            }
        }
    }
}
