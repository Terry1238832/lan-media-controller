plugins {
    id("com.android.application")
    id("org.jetbrains.kotlin.android")
}

android {
    namespace = "com.local.lanmediacontroller"
    compileSdk = 34

    defaultConfig {
        applicationId = "com.local.lanmediacontroller"
        minSdk = 26
        targetSdk = 34
        versionCode = 500
        versionName = "5.0.0"
    }

    sourceSets["main"].assets.srcDirs("../../shared/Isle", "../../windows/Scenes")
    androidResources { noCompress += "m4a" }

    signingConfigs {
        create("release") {
            val ksPath = System.getenv("ANDROID_KEYSTORE_PATH")
            if (!ksPath.isNullOrBlank() && file(ksPath).exists()) {
                storeFile = file(ksPath)
                storePassword = System.getenv("ANDROID_KEYSTORE_PASS") ?: error("ANDROID_KEYSTORE_PASS is required")
                keyAlias = System.getenv("ANDROID_KEY_ALIAS") ?: "lmc"
                keyPassword = System.getenv("ANDROID_KEY_PASS") ?: storePassword
            }
        }
    }

    buildTypes {
        release {
            isMinifyEnabled = false
            val ksPath = System.getenv("ANDROID_KEYSTORE_PATH")
            signingConfig = if (!ksPath.isNullOrBlank() && file(ksPath).exists()) {
                signingConfigs.getByName("release")
            } else {
                null
            }
        }
    }

    compileOptions {
        sourceCompatibility = JavaVersion.VERSION_17
        targetCompatibility = JavaVersion.VERSION_17
    }
    kotlinOptions {
        jvmTarget = "17"
    }
}

dependencies {
    implementation("androidx.core:core-ktx:1.13.1")
    testImplementation("junit:junit:4.13.2")
    testImplementation("org.json:json:20240303")
}
