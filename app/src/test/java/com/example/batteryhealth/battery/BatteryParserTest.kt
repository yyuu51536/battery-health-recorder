package com.example.batteryhealth.battery

import org.junit.Assert.assertEquals
import org.junit.Test

class BatteryParserTest {

    @Test
    fun dumpsysBattery() {
        val text = """
            Current Battery Service state:
              AC powered: false
              level: 82
              scale: 100
              voltage: 4105
              temperature: 293
              Charge counter: 3650000
        """.trimIndent()
        val r = BatteryParser.parseDumpsysBattery(text)
        assertEquals(82, r.level)
        assertEquals(4105, r.voltageMv)
        assertEquals(293, r.temperatureTenthC)
        assertEquals(3_650_000L, r.chargeCounterUah)
    }

    @Test
    fun batteryStats() {
        val text = """
            Estimated battery capacity: 4,371 mAh
            Last learned battery capacity: 4,120 mAh
            Min learned battery capacity: 4,050 mAh
            Max learned battery capacity: 4,300 mAh
        """.trimIndent()
        val r = BatteryParser.parseBatteryStats(text)
        assertEquals(4371, r.estimatedMah)
        assertEquals(4120, r.lastLearnedMah)
    }

    @Test
    fun healthHal() {
        val text = "HealthInfo{batteryFullChargeUah: 4410000, batteryCycleCount: 312, " +
            "batteryFullChargeDesignCapacityUah: 4700000, batteryStateOfHealth: 93}"
        val r = BatteryParser.parseHealthHal(text)
        assertEquals(4_410_000L, r.fullChargeUah)
        assertEquals(4_700_000L, r.designCapacityUah)
        assertEquals(93, r.stateOfHealth)
        assertEquals(312, r.cycleCount)
    }

    @Test
    fun sysfsAndUnits() {
        val m = BatteryParser.parseSysfs(
            "/sys/class/power_supply/battery/charge_full=4350000\n/sys/class/power_supply/battery/cycle_count=120"
        )
        assertEquals("4350000", m["charge_full"])
        assertEquals(4350, BatteryParser.toMah(4_350_000))
        assertEquals(4350, BatteryParser.toMah(4350))
    }

    @Test
    fun samsungGalaxy() {
        // SM-S938Z / One UI 9.0 の実出力より抜粋
        val text = """
            Current Battery Service state:
              level: 63
              FEATURE_SAVE_BATTERY_CYCLE: true
              battery FirstUseDate: [20260203]
              mSavedBatteryAsoc: [98]
              mSavedBatteryUsage: [12141]
            [BattActionChangedLogBuffer]
            12-01 23:26:53.138  Sending ACTION_BATTERY_CHANGED: level:75, cycle_count:0, cc:3724000
            BatteryInfoBackUp
              mSavedBatteryBsoh: 97
        """.trimIndent()
        val b = BatteryParser.parseDumpsysBattery(text)
        assertEquals(null, b.cycleCount) // ログ中の cycle_count:0 を拾わない
        val s = BatteryParser.parseSamsung(text)
        assertEquals(121, s.cycleCount)
        assertEquals(98, s.asoc)
        assertEquals(97, s.bsoh)
    }
}
