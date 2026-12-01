package com.example.batteryhealth.battery

/**
 * 各種コマンド出力のパーサ。Android 依存なしの純粋関数のみ。
 */
object BatteryParser {

    private fun num(s: String): Long? = s.replace(",", "").trim().toLongOrNull()

    private fun findLong(text: String, regex: Regex): Long? =
        regex.find(text)?.groupValues?.get(1)?.let(::num)

    /** µAh / mAh 混在対策: 大きい値は µAh とみなして mAh に変換 */
    fun toMah(value: Long?): Int? = when {
        value == null || value <= 0 -> null
        value > 100_000 -> (value / 1000).toInt()
        else -> value.toInt()
    }

    // ---- dumpsys battery ----
    data class DumpsysBattery(
        val level: Int?,
        val scale: Int?,
        val voltageMv: Int?,
        val temperatureTenthC: Int?,
        val chargeCounterUah: Long?,
        val cycleCount: Int?,
    )

    fun parseDumpsysBattery(text: String): DumpsysBattery {
        fun field(name: String) = findLong(text, Regex("""(?im)^\s*$name:\s*(-?[\d,]+)"""))
        return DumpsysBattery(
            level = field("level")?.toInt(),
            scale = field("scale")?.toInt(),
            voltageMv = field("voltage")?.toInt(),
            temperatureTenthC = field("temperature")?.toInt(),
            chargeCounterUah = field("Charge counter"),
            // 行頭のみ対象 (Galaxy はログ中に "cycle_count:0" が大量に出るため)
            cycleCount = findLong(text, Regex("""(?im)^\s*cycle[ _]?count:\s*(\d+)"""))?.toInt()?.takeIf { it > 0 },
        )
    }

    // ---- Galaxy (Samsung) 独自の dumpsys battery 項目 ----
    data class SamsungBattery(
        /** mSavedBatteryUsage: 累積放電量 (1/100 サイクル単位)。12141 → 121.41 回 */
        val usage: Long?,
        /** mSavedBatteryAsoc: 健全性 % */
        val asoc: Int?,
        /** mSavedBatteryBsoh: 健全性 % (BatteryManager の SOH と同じ値) */
        val bsoh: Int?,
    ) {
        val cycleCount: Int? get() = usage?.let { (it / 100).toInt() }
    }

    fun parseSamsung(text: String): SamsungBattery {
        fun key(name: String) = findLong(text, Regex("""(?i)\b$name:\s*\[?\s*(\d+)"""))
        return SamsungBattery(
            usage = key("mSavedBatteryUsage")?.takeIf { it > 0 },
            asoc = key("mSavedBatteryAsoc")?.toInt()?.takeIf { it in 1..150 },
            bsoh = key("mSavedBatteryBsoh")?.toInt()?.takeIf { it in 1..150 },
        )
    }

    // ---- dumpsys batterystats (grep 済み) ----
    data class BatteryStats(
        val estimatedMah: Int?,
        val lastLearnedMah: Int?,
        val minLearnedMah: Int?,
        val maxLearnedMah: Int?,
    )

    fun parseBatteryStats(text: String): BatteryStats {
        fun cap(prefix: String) = findLong(
            text, Regex("""(?i)$prefix battery capacity:\s*([\d,]+)\s*mAh""")
        )?.toInt()?.takeIf { it > 0 }
        return BatteryStats(
            estimatedMah = cap("Estimated"),
            lastLearnedMah = cap("Last learned"),
            minLearnedMah = cap("Min learned"),
            maxLearnedMah = cap("Max learned"),
        )
    }

    // ---- Health HAL (dumpsys android.hardware.health.IHealth/default) ----
    data class HealthHal(
        val fullChargeUah: Long?,
        val designCapacityUah: Long?,
        val stateOfHealth: Int?,
        val cycleCount: Int?,
    )

    fun parseHealthHal(text: String): HealthHal {
        fun key(name: String) = findLong(text, Regex("""(?i)\b$name\s*[:=]\s*(-?\d+)"""))
        return HealthHal(
            fullChargeUah = key("batteryFullChargeUah")?.takeIf { it > 0 },
            designCapacityUah = key("batteryFullChargeDesignCapacityUah")?.takeIf { it > 0 },
            stateOfHealth = key("batteryStateOfHealth")?.toInt()?.takeIf { it in 1..150 },
            cycleCount = key("batteryCycleCount")?.toInt()?.takeIf { it >= 0 },
        )
    }

    // ---- sysfs (path=value 形式) ----
    fun parseSysfs(text: String): Map<String, String> =
        text.lineSequence()
            .mapNotNull { line ->
                val idx = line.indexOf('=')
                if (idx <= 0) null
                else line.substring(0, idx).substringAfterLast('/') to line.substring(idx + 1).trim()
            }
            .filter { it.second.isNotEmpty() }
            .toMap()
}
