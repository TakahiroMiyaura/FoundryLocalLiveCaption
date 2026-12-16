// Copyright (c) 2026 Takahiro Miyaura
// SPDX-License-Identifier: BSL-1.0
// Distributed under the Boost Software License, Version 1.0.
// See the LICENSE file in the project root.

package com.example.livecaption

import android.Manifest
import android.content.pm.PackageManager
import android.os.Bundle
import android.view.WindowManager
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.activity.result.contract.ActivityResultContracts
import androidx.activity.viewModels
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.darkColorScheme
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.example.livecaption.ui.CaptionScreen
import java.io.File

class MainActivity : ComponentActivity() {
    private val viewModel: CaptionViewModel by viewModels()

    private val requestMic = registerForActivityResult(ActivityResultContracts.RequestPermission()) { granted ->
        if (granted) viewModel.start()
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        enableEdgeToEdge()
        setContent {
            MaterialTheme(colorScheme = darkColorScheme()) {
                val state by viewModel.state.collectAsStateWithLifecycle()
                val keepScreenOn = state.running || !state.ready
                LaunchedEffect(keepScreenOn) {
                    if (keepScreenOn) window.addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
                    else window.clearFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
                }
                LaunchedEffect(state.ready) {
                    if (state.ready && savedInstanceState == null && intent.hasExtra("pcm")) {
                        start()
                        intent.removeExtra("pcm")
                    }
                }
                CaptionScreen(
                    state = state,
                    onStart = ::start,
                    onStop = viewModel::stop,
                    onClear = viewModel::clear,
                    onSettingsChange = viewModel::updateSettings,
                    onSelectTranslatorModel = viewModel::selectTranslatorModel,
                )
            }
        }
    }

    /** マイクで字幕を出す。起動時に `--es pcm <ファイル名>` を渡したときは、準備ができしだいそのファイルを流す（README 参照）。 */
    private fun start() {
        val pcm = intent.getStringExtra("pcm")
        when {
            pcm != null -> viewModel.start(File(appFilesDir(), pcm).takeIf { it.exists() } ?: File(filesDir, pcm))
            checkSelfPermission(Manifest.permission.RECORD_AUDIO) == PackageManager.PERMISSION_GRANTED -> viewModel.start()
            else -> requestMic.launch(Manifest.permission.RECORD_AUDIO)
        }
    }
}
