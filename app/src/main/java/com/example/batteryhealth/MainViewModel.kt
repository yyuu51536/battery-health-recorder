package com.example.batteryhealth

import android.app.Application
import android.content.Context
import android.net.Uri
import androidx.lifecycle.AndroidViewModel
import androidx.lifecycle.viewModelScope
import com.example.batteryhealth.battery.BatteryCollector
import com.example.batteryhealth.data.AppDatabase
import com.example.batteryhealth.data.BatteryRecord
import com.example.batteryhealth.shizuku.ShizukuShell
import com.example.batteryhealth.shizuku.ShizukuState
import com.example.batteryhealth.work.RecordWorker
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.SharingStarted
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.stateIn
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import rikka.shizuku.Shizuku
import java.text.SimpleDateFormat
import java.util.Date
import java.util.Locale

class MainViewModel(app: Application) : AndroidViewModel(app) {

    private val dao = AppDatabase.get(app).batteryDao()
    private val prefs = app.getSharedPreferences("settings", Context.MODE_PRIVATE)

    val records: StateFlow<List<BatteryRecord>> =
        dao.observeAll().stateIn(viewModelScope, SharingStarted.WhileSubscribed(5000), emptyList())

    private val _shizukuState = MutableStateFlow(ShizukuShell.state())
    val shizukuState = _shizukuState.asStateFlow()

    private val _busy = MutableStateFlow(false)
    val busy = _busy.asStateFlow()

    private val _message = MutableStateFlow<String?>(null)
    val message = _message.asStateFlow()

    private val _autoRecord = MutableStateFlow(prefs.getBoolean(KEY_AUTO, false))
    val autoRecord = _autoRecord.asStateFlow()

    private val binderReceived = Shizuku.OnBinderReceivedListener { refreshState() }
    private val binderDead = Shizuku.OnBinderDeadListener { refreshState() }

    init {
        Shizuku.addBinderReceivedListenerSticky(binderReceived)
        Shizuku.addBinderDeadListener(binderDead)
    }

    override fun onCleared() {
        Shizuku.removeBinderReceivedListener(binderReceived)
        Shizuku.removeBinderDeadListener(binderDead)
    }

    fun refreshState() {
        _shizukuState.value = ShizukuShell.state()
    }

    fun requestPermission() = viewModelScope.launch {
        val granted = runCatching { ShizukuShell.requestPermission() }.getOrDefault(false)
        refreshState()
        if (!granted) _message.value = "Shizuku の権限が許可されませんでした"
    }

    fun measure() = viewModelScope.launch {
        if (_busy.value) return@launch
        _busy.value = true
        try {
            val record = BatteryCollector(getApplication()).collect()
            dao.insert(record)
            _message.value = if (record.healthPercent != null) {
                "記録しました: 劣化度 %.1f%%".format(record.healthPercent)
            } else {
                "記録しました (この端末では劣化度を算出できませんでした。詳細を確認してください)"
            }
        } catch (e: Exception) {
            _message.value = "取得に失敗しました: ${e.message}"
        } finally {
            _busy.value = false
            refreshState()
        }
    }

    fun delete(record: BatteryRecord) = viewModelScope.launch { dao.delete(record) }

    fun setAutoRecord(enabled: Boolean) {
        prefs.edit().putBoolean(KEY_AUTO, enabled).apply()
        _autoRecord.value = enabled
        if (enabled) RecordWorker.schedule(getApplication()) else RecordWorker.cancel(getApplication())
    }

    fun exportCsv(uri: Uri) = viewModelScope.launch {
        try {
            val rows = dao.getAllAscending()
            withContext(Dispatchers.IO) {
                getApplication<Application>().contentResolver.openOutputStream(uri)?.bufferedWriter()?.use { w ->
                    w.write("﻿") // Excel で文字化けしないよう BOM を付与
                    w.write("datetime,level,health_percent,health_source,full_charge_mah,design_capacity_mah,cycle_count,temperature_c,voltage_mv\n")
                    val fmt = SimpleDateFormat("yyyy-MM-dd HH:mm:ss", Locale.US)
                    rows.forEach { r ->
                        w.write(
                            listOf(
                                fmt.format(Date(r.timestamp)), r.level, r.healthPercent, r.healthSource,
                                r.fullChargeMah, r.designCapacityMah, r.cycleCount, r.temperatureC, r.voltageMv,
                            ).joinToString(",") { csv(it?.toString() ?: "") } + "\n"
                        )
                    }
                } ?: error("ファイルを開けません")
            }
            _message.value = "${rows.size} 件を書き出しました"
        } catch (e: Exception) {
            _message.value = "書き出しに失敗しました: ${e.message}"
        }
    }

    fun consumeMessage() {
        _message.value = null
    }

    private fun csv(s: String) =
        if (s.any { it == ',' || it == '"' || it == '\n' }) "\"" + s.replace("\"", "\"\"") + "\"" else s

    private companion object {
        const val KEY_AUTO = "auto_record"
    }
}
