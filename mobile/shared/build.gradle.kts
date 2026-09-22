plugins {
    kotlin("multiplatform")
    kotlin("plugin.serialization")
    id("com.android.library")
}

kotlin {
    androidTarget()
    jvm()
    iosX64()
    iosArm64()
    iosSimulatorArm64()

    sourceSets {
        val commonMain by getting {
            dependencies {
                implementation("org.jetbrains.kotlinx:kotlinx-coroutines-core:1.10.2")
                implementation("org.jetbrains.kotlinx:kotlinx-serialization-json:1.9.0")
            }
        }
        val commonTest by getting {
            dependencies {
                implementation(kotlin("test"))
            }
        }
        val androidMain by getting {
            dependencies {
                implementation("org.jetbrains.kotlinx:kotlinx-coroutines-android:1.10.2")
            }
        }
    }

    targets.withType<org.jetbrains.kotlin.gradle.plugin.mpp.KotlinNativeTarget>().configureEach {
        binaries.framework {
            baseName = "FleetShared"
            isStatic = true
        }
    }
}

android {
    namespace = "com.yeonsik.chatgptcontroller.fleet.shared"
    compileSdk = 35
    defaultConfig {
        minSdk = 26
    }
}

tasks.named<Test>("jvmTest") {
    // The v1 contract remains outside either runtime so Desktop and KMP read
    // the identical source fixtures instead of copied test resources.
    workingDir = rootProject.projectDir.parentFile
    val kotlinTestClasses = layout.buildDirectory.dir("classes/kotlin/jvm/test")
    testClassesDirs = files(
        kotlinTestClasses,
        layout.buildDirectory.dir("classes/java/jvmTest"),
    )
    classpath = files(kotlinTestClasses) + classpath
}
