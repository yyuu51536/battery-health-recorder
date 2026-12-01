package com.example.batteryhealth.shizuku

import com.example.batteryhealth.IShellService
import kotlin.system.exitProcess

/**
 * Shizuku の UserService として shell 権限の別プロセスで動くサービス。
 * ここで実行したコマンドは adb shell と同等の権限を持つ。
 */
class ShellService : IShellService.Stub() {

    override fun destroy() {
        exitProcess(0)
    }

    override fun exec(command: String): String {
        return try {
            val process = ProcessBuilder("sh", "-c", command)
                .redirectErrorStream(true)
                .start()
            val output = process.inputStream.bufferedReader().use { it.readText() }
            process.waitFor()
            // Binder のトランザクション上限 (約1MB) を超えないよう切り詰める
            if (output.length > MAX_OUTPUT) output.substring(0, MAX_OUTPUT) else output
        } catch (e: Exception) {
            "ERROR: ${e.message}"
        }
    }

    private companion object {
        const val MAX_OUTPUT = 200_000
    }
}
