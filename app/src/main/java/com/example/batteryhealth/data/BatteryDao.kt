package com.example.batteryhealth.data

import androidx.room.Dao
import androidx.room.Delete
import androidx.room.Insert
import androidx.room.Query
import kotlinx.coroutines.flow.Flow

@Dao
interface BatteryDao {
    @Query("SELECT * FROM battery_records ORDER BY timestamp DESC")
    fun observeAll(): Flow<List<BatteryRecord>>

    @Query("SELECT * FROM battery_records ORDER BY timestamp ASC")
    suspend fun getAllAscending(): List<BatteryRecord>

    @Insert
    suspend fun insert(record: BatteryRecord): Long

    @Delete
    suspend fun delete(record: BatteryRecord)
}
