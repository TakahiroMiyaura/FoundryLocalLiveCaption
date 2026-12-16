plugins {
    id("com.android.application")
    id("org.jetbrains.kotlin.plugin.compose")
}

val flVersion = providers.gradleProperty("foundryLocal.version").get()

android {
    namespace = "com.example.livecaption"
    compileSdk = 37

    defaultConfig {
        applicationId = "com.example.livecaption"
        // Foundry Local for Android（Embedded）は API 33 以上
        minSdk = 33
        targetSdk = 36
        versionCode = 1
        versionName = "0.1.0"
        ndk { abiFilters += "arm64-v8a" }
    }

    // 翻訳の指示・例・用語集は Windows 版と同じファイルを使う（下の copySharedAssets で shared/ から取り込む）
    sourceSets["main"].assets.directories.add(layout.buildDirectory.dir("generated/sharedAssets").get().asFile.path)

    buildFeatures { compose = true }

    packaging {
        jniLibs { useLegacyPackaging = false }
    }
}

val copySharedAssets by tasks.registering(Sync::class) {
    from(rootProject.file("../shared")) { include("prompts/**", "glossary/**") }
    into(layout.buildDirectory.dir("generated/sharedAssets"))
}
tasks.named("preBuild") { dependsOn(copySharedAssets) }

java {
    toolchain { languageVersion = JavaLanguageVersion.of(17) }
}

dependencies {
    implementation(files(rootProject.file("libs/foundry-local-embedded-sdk-$flVersion.aar")))
    implementation("org.jetbrains.kotlinx:kotlinx-coroutines-android:1.10.2")

    val composeBom = platform("androidx.compose:compose-bom:2026.08.00")
    implementation(composeBom)
    implementation("androidx.activity:activity-compose:1.13.0")
    implementation("androidx.compose.material3:material3")
    implementation("androidx.lifecycle:lifecycle-viewmodel-compose:2.10.0")
    implementation("androidx.lifecycle:lifecycle-runtime-compose:2.10.0")
}
