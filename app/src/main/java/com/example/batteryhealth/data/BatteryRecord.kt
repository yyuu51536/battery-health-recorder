package com.example.batteryhealth.data

import androidx.room.Entity
import androidx.room.PrimaryKey

@Entity(tableName = "battery_records")
data class BatteryRecord(
    @PrimaryKey(autoGenerate = true) val id: Long = 0,
    val timestamp: Long,
    /** 残量 % */
    val level: Int?,
    /** 劣化度 (健全性) %。100 が新品相当 */
    val healthPercent: Double?,
    /** healthPercent をどの情報源から算出したか */
    val healthSource: String?,
    /** 現在の満充電容量 (mAh) */
    val fullChargeMah: Int?,
    /** 設計容量 (mAh) */
    val designCapacityMah: Int?,
    val cycleCount: Int?,
    val temperatureC: Double?,
    val voltageMv: Int?,
    /** 取得したコマンド出力 (後から再解析できるよう保存) */
    val rawDump: String,
)
