package com.example.batteryhealth.work

import android.content.Context
import androidx.work.CoroutineWorker
import androidx.work.ExistingPeriodicWorkPolicy
import androidx.work.PeriodicWorkRequestBuilder
import androidx.work.WorkManager
import androidx.work.WorkerParameters
import com.example.batteryhealth.battery.BatteryCollector
import com.example.batteryhealth.data.AppDatabase
import com.example.batteryhealth.shizuku.ShizukuShell
import com.example.batteryhealth.shizuku.ShizukuState
import java.util.concurrent.TimeUnit

/** 1日1回バッテリー情報を自動記録する。Shizuku が停止中ならスキップ。 */
class RecordWorker(context: Context, params: WorkerParameters) : CoroutineWorker(context, params) {

    override suspend fun doWork(): Result {
        if (!ShizukuShell.awaitBinder() || ShizukuShell.state() != ShizukuState.READY) {
            return Result.success() // 次回に任せる
        }
        return try {
            val record = BatteryCollector(applicationContext).collect()
            AppDatabase.get(applicationContext).batteryDao().insert(record)
            Result.success()
        } catch (e: Exception) {
            if (runAttemptCount < 2) Result.retry() else Result.failure()
        }
    }

    companion object {
        private const val NAME = "auto_battery_record"

        fun schedule(context: Context) {
            val request = PeriodicWorkRequestBuilder<RecordWorker>(1, TimeUnit.DAYS).build()
            WorkManager.getInstance(context)
                .enqueueUniquePeriodicWork(NAME, ExistingPeriodicWorkPolicy.KEEP, request)
        }

        fun cancel(context: Context) {
            WorkManager.getInstance(context).cancelUniqueWork(NAME)
        }
    }
}
