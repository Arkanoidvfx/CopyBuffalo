plugins {
    id("com.android.application")
    id("org.jetbrains.kotlin.android")
}

android {
    namespace = "com.arkanoid.copybuffalo"
    compileSdk = 35

    defaultConfig {
        applicationId = "com.arkanoid.copybuffalo"
        minSdk = 26
        targetSdk = 35
        val release = providers.gradleProperty("copyBuffaloVersion").orNull
            ?: rootProject.file("../ArkCopyBuffer.csproj").takeIf { it.exists() }
                ?.let { Regex("<Version>([^<]+)</Version>").find(it.readText())?.groupValues?.get(1) }
            ?: "0.0.0"
        val (major, minor, patch) = release.split('.').map(String::toInt)
        require(minor in 0..999 && patch in 0..999)
        versionCode = major * 1_000_000 + minor * 1_000 + patch + 1
        versionName = release
    }

    buildTypes {
        debug {
            applicationIdSuffix = ".debug"
            versionNameSuffix = "-debug"
        }
    }

    compileOptions {
        sourceCompatibility = JavaVersion.VERSION_17
        targetCompatibility = JavaVersion.VERSION_17
    }
    kotlinOptions { jvmTarget = "17" }
}

dependencies {
    implementation("androidx.appcompat:appcompat:1.7.0")
    implementation("com.google.android.material:material:1.12.0")
    implementation("com.journeyapps:zxing-android-embedded:4.3.0")
}
