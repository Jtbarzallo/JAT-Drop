plugins {
    id("com.android.application")
    id("org.jetbrains.kotlin.android")
}

// La versión sale del archivo VERSION de la raíz (igual que el programa de PC): 1.2.3 → código 10203
val textoVersion = rootProject.file("../VERSION").takeIf { it.exists() }?.readText()?.trim() ?: "1.0.0"
val partes = textoVersion.split(".").map { it.toIntOrNull() ?: 0 } + listOf(0, 0, 0)
val codigo = partes[0] * 10000 + partes[1] * 100 + partes[2]

android {
    namespace = "ec.jat.drop"
    compileSdk = 35

    defaultConfig {
        applicationId = "ec.jat.drop"
        minSdk = 29
        targetSdk = 34
        versionCode = codigo
        versionName = textoVersion
    }

    signingConfigs {
        create("jat") {
            storeFile = file("jat.keystore")
            storePassword = "jatdatos"
            keyAlias = "jat"
            keyPassword = "jatdatos"
            storeType = "PKCS12"
        }
    }

    buildTypes {
        getByName("release") {
            manifestPlaceholders["exportarPantallas"] = "false"
            isMinifyEnabled = false
            signingConfig = signingConfigs.getByName("jat")
        }
        getByName("debug") {
            signingConfig = signingConfigs.getByName("jat")
            applicationIdSuffix = ".prueba"
            // solo en la versión de prueba: abrir pantallas desde las pruebas automáticas (capturas)
            manifestPlaceholders["exportarPantallas"] = "true"
        }
    }

    buildFeatures { buildConfig = true }

    compileOptions {
        sourceCompatibility = JavaVersion.VERSION_17
        targetCompatibility = JavaVersion.VERSION_17
    }
    kotlinOptions { jvmTarget = "17" }

    lint {
        abortOnError = false
        checkReleaseBuilds = false
    }
}

dependencies {
    implementation("androidx.core:core:1.13.1")
    implementation("androidx.activity:activity:1.9.3")
    testImplementation("junit:junit:4.13.2")
    // org.json de verdad para las pruebas en la PC (en Android ya viene incluido)
    testImplementation("org.json:json:20240303")
}
