package com.example.batteryhealth.battery

import android.content.Context
import android.content.Intent
import android.content.IntentFilter
import android.os.BatteryManager
import android.os.Build
import com.example.batteryhealth.data.BatteryRecord
import com.example.batteryhealth.shizuku.ShizukuShell
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import kotlin.math.roundToInt

/**
 * Shizuku 経由で複数の情報源からバッテリー情報を集め、劣化度を算出する。
 * 端末によって取れる情報が異なるため、優先度順にフォールバックする。
 */
class BatteryCollector(private val context: Context) {

    suspend fun collect(): BatteryRecord = withContext(Dispatchers.IO) {
        val pkg = context.packageName

        // BATTERY_STATS は development 権限なので shell から付与できる (State of Health 取得用)
        runCatching { ShizukuShell.exec("pm grant $pkg android.permission.BATTERY_STATS") }

        val batteryOut = ShizukuShell.exec("dumpsys battery")
        val statsOut = ShizukuShell.exec("dumpsys batterystats | grep -iE 'battery capacity'")
        val halOut = ShizukuShell.exec(
            "dumpsys android.hardware.health.IHealth/default 2>&1 | head -c 30000"
        )
        val sysfsOut = ShizukuShell.exec(SYSFS_SCRIPT)

        val battery = BatteryParser.parseDumpsysBattery(batteryOut)
        val stats = BatteryParser.parseBatteryStats(statsOut)
        val hal = BatteryParser.parseHealthHal(halOut)
        val sysfs = BatteryParser.parseSysfs(sysfsOut)
        val samsung = BatteryParser.parseSamsung(batteryOut)

        val apiSoh = readApiStateOfHealth()
        val apiCycle = readApiCycleCount()
        val powerProfileMah = readPowerProfileCapacity()

        // ---- 設計容量 ----
        val design = BatteryParser.toMah(hal.designCapacityUah)
            ?: BatteryParser.toMah(sysfs["charge_full_design"]?.toLongOrNull())
            ?: powerProfileMah

        // ---- 現在の満充電容量 ----
        val level = battery.level
        val chargeCounterEstimate = if (battery.chargeCounterUah != null && level != null && level >= 15) {
            BatteryParser.toMah(battery.chargeCounterUah)?.let { (it * 100.0 / level).roundToInt() }
        } else null

        val (full, fullSource) = listOf(
            BatteryParser.toMah(hal.fullChargeUah) to "Health HAL",
            BatteryParser.toMah(sysfs["charge_full"]?.toLongOrNull()) to "sysfs charge_full",
            stats.lastLearnedMah to "batterystats 学習容量",
            stats.estimatedMah to "batterystats 推定容量",
            chargeCounterEstimate to "Charge counter からの推定",
        ).firstOrNull { it.first != null } ?: (null to null)

        // ---- 劣化度 (%) ----
        val samsungAsoc = sysfs["fg_asoc"]?.toIntOrNull()?.takeIf { it in 1..150 }
        val (health, healthSource) = when {
            apiSoh != null -> apiSoh.toDouble() to "BatteryManager State of Health"
            hal.stateOfHealth != null -> hal.stateOfHealth.toDouble() to "Health HAL State of Health"
            samsung.bsoh != null -> samsung.bsoh.toDouble() to "Samsung mSavedBatteryBsoh"
            samsung.asoc != null -> samsung.asoc.toDouble() to "Samsung mSavedBatteryAsoc"
            samsungAsoc != null -> samsungAsoc.toDouble() to "Samsung fg_asoc"
            full != null && design != null && design > 0 ->
                (full * 1000.0 / design).roundToInt() / 10.0 to "$fullSource ÷ 設計容量"
            else -> null to null
        }

        // Galaxy などは API が常に 0 を返すため、0 は他に情報がない場合のみ採用
        val cycle = apiCycle?.takeIf { it > 0 }
            ?: hal.cycleCount?.takeIf { it > 0 }
            ?: battery.cycleCount
            ?: samsung.cycleCount
            ?: sysfs["cycle_count"]?.toIntOrNull()
            ?: sysfs["battery_cycle"]?.toIntOrNull()
            ?: apiCycle
            ?: hal.cycleCount

        val raw = buildString {
            appendLine("== 算出結果 ==")
            appendLine("health=$health ($healthSource)")
            appendLine("full=$full mAh ($fullSource), design=$design mAh")
            appendLine("apiSoh=$apiSoh, apiCycle=$apiCycle, powerProfile=$powerProfileMah mAh")
            appendLine("chargeCounterEstimate=$chargeCounterEstimate mAh")
            appendLine("cycle=$cycle, samsung: usage=${samsung.usage}, asoc=${samsung.asoc}, bsoh=${samsung.bsoh}")
            appendLine("model=${Build.MANUFACTURER} ${Build.MODEL} / Android ${Build.VERSION.RELEASE}")
            appendLine()
            appendLine("== dumpsys battery ==").appendLine(batteryOut.trim()).appendLine()
            appendLine("== batterystats (capacity) ==").appendLine(statsOut.trim()).appendLine()
            appendLine("== sysfs ==").appendLine(sysfsOut.trim()).appendLine()
            appendLine("== Health HAL ==").appendLine(halOut.trim().take(5000))
        }

        BatteryRecord(
            timestamp = System.currentTimeMillis(),
            level = level,
            healthPercent = health,
            healthSource = healthSource,
            fullChargeMah = full,
            designCapacityMah = design,
            cycleCount = cycle,
            temperatureC = battery.temperatureTenthC?.let { it / 10.0 },
            voltageMv = battery.voltageMv,
            rawDump = raw,
        )
    }

    /** Android 14+ の BATTERY_PROPERTY_STATE_OF_HEALTH (SystemApi, BATTERY_STATS 必須) */
    private fun readApiStateOfHealth(): Int? {
        if (Build.VERSION.SDK_INT < 34) return null
        return try {
            val bm = context.getSystemService(BatteryManager::class.java)
            bm.getIntProperty(BATTERY_PROPERTY_STATE_OF_HEALTH).takeIf { it in 1..150 }
        } catch (e: Exception) {
            null
        }
    }

    /** Android 14+ の公開 API でサイクル数を取得 */
    private fun readApiCycleCount(): Int? {
        if (Build.VERSION.SDK_INT < 34) return null
        val intent = context.registerReceiver(null, IntentFilter(Intent.ACTION_BATTERY_CHANGED))
        return intent?.getIntExtra(BatteryManager.EXTRA_CYCLE_COUNT, -1)?.takeIf { it >= 0 }
    }

    /** 端末の power_profile.xml に記載された公称容量 (内部 API をリフレクションで取得) */
    private fun readPowerProfileCapacity(): Int? = try {
        val clazz = Class.forName("com.android.internal.os.PowerProfile")
        val profile = clazz.getConstructor(Context::class.java).newInstance(context)
        val value = clazz.getMethod("getBatteryCapacity").invoke(profile) as Double
        value.roundToInt().takeIf { it > 500 }
    } catch (e: Throwable) {
        null
    }

    private companion object {
        const val BATTERY_PROPERTY_STATE_OF_HEALTH = 10

        // 一般的な sysfs のパスを探索。読めない端末 (SELinux 制限) では何も出力されない
        val SYSFS_SCRIPT = """
            for f in charge_full charge_full_design cycle_count fg_asoc battery_cycle; do
              for d in /sys/class/power_supply/battery /sys/class/power_supply/bms; do
                if [ -r "${'$'}d/${'$'}f" ]; then
                  v=${'$'}(cat "${'$'}d/${'$'}f" 2>/dev/null)
                  if [ -n "${'$'}v" ]; then echo "${'$'}d/${'$'}f=${'$'}v"; break; fi
                fi
              done
            done
        """.trimIndent()
    }
}
