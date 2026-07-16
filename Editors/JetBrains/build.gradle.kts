import org.jetbrains.intellij.platform.gradle.TestFrameworkType

plugins {
    id("java")
    id("org.jetbrains.intellij.platform") version "2.18.1"
}

group = "dev.frogengine"
version = "0.9.0"

repositories {
    mavenCentral()
    intellijPlatform {
        defaultRepositories()
    }
}

dependencies {
    intellijPlatform {
        val localIdePath = providers.gradleProperty("localIdePath").orNull
        if (localIdePath != null) {
            local(localIdePath)
        } else {
            rider("2025.3")
        }
        testFramework(TestFrameworkType.Platform)
    }

    testImplementation("junit:junit:4.13.2")
}

java {
    toolchain {
        languageVersion = JavaLanguageVersion.of(21)
    }
}

intellijPlatform {
    pluginConfiguration {
        name = "Froglet Language"
        version = project.version.toString()

        ideaVersion {
            sinceBuild = "253"
            untilBuild = "253.*"
        }

        vendor {
            name = "FrogEngine"
        }
    }
}

tasks {
    withType<JavaCompile>().configureEach {
        options.encoding = "UTF-8"
        options.release = 21
    }

    test {
        useJUnit()
        maxHeapSize = "4g"
        jvmArgs("-XX:-HeapDumpOnOutOfMemoryError")
    }

    register<Exec>("generateLanguageMetadata") {
        workingDir(rootProject.projectDir.parentFile.parentFile)
        commandLine("node", "Editors/Language/generate.mjs")
    }

    register<Exec>("checkLanguageMetadata") {
        workingDir(rootProject.projectDir.parentFile.parentFile)
        commandLine("node", "Editors/Language/generate.mjs", "--check")
    }

    register<Exec>("testLanguageMetadata") {
        workingDir(rootProject.projectDir.parentFile.parentFile)
        commandLine("node", "Editors/Language/test-metadata.mjs")
    }

    check {
        dependsOn("checkLanguageMetadata")
        dependsOn("testLanguageMetadata")
    }
}
