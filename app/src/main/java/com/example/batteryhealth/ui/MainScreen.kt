package com.example.batteryhealth.ui

import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.text.selection.SelectionContainer
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Delete
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.Card
import androidx.compose.material3.CardDefaults
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Scaffold
import androidx.compose.material3.SnackbarHost
import androidx.compose.material3.SnackbarHostState
import androidx.compose.material3.Switch
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.material3.TopAppBar
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.lifecycle.compose.LifecycleResumeEffect
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import androidx.lifecycle.viewmodel.compose.viewModel
import com.example.batteryhealth.MainViewModel
import com.example.batteryhealth.data.BatteryRecord
import com.example.batteryhealth.shizuku.ShizukuState
import java.text.SimpleDateFormat
import java.util.Date
import java.util.Locale

@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun MainScreen(vm: MainViewModel = viewModel()) {
    val records by vm.records.collectAsStateWithLifecycle()
    val state by vm.shizukuState.collectAsStateWithLifecycle()
    val busy by vm.busy.collectAsStateWithLifecycle()
    val message by vm.message.collectAsStateWithLifecycle()
    val autoRecord by vm.autoRecord.collectAsStateWithLifecycle()

    val snackbar = remember { SnackbarHostState() }
    var detail by remember { mutableStateOf<BatteryRecord?>(null) }

    val exportLauncher = rememberLauncherForActivityResult(
        ActivityResultContracts.CreateDocument("text/csv")
    ) { uri -> if (uri != null) vm.exportCsv(uri) }

    LifecycleResumeEffect(Unit) {
        vm.refreshState()
        onPauseOrDispose { }
    }
    LaunchedEffect(message) {
        message?.let {
            snackbar.showSnackbar(it)
            vm.consumeMessage()
        }
    }

    Scaffold(
        topBar = { TopAppBar(title = { Text("バッテリー劣化レコーダー") }) },
        snackbarHost = { SnackbarHost(snackbar) },
    ) { padding ->
        LazyColumn(
            modifier = Modifier
                .fillMaxSize()
                .padding(padding),
            contentPadding = PaddingValues(16.dp),
            verticalArrangement = Arrangement.spacedBy(12.dp),
        ) {
            item { ShizukuCard(state, onRequest = { vm.requestPermission() }) }

            item {
                Card(Modifier.fillMaxWidth()) {
                    Column(Modifier.padding(16.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                        Button(
                            onClick = { vm.measure() },
                            enabled = state == ShizukuState.READY && !busy,
                            modifier = Modifier.fillMaxWidth(),
                        ) {
                            if (busy) {
                                CircularProgressIndicator(Modifier.size(18.dp), strokeWidth = 2.dp)
                                Spacer(Modifier.width(8.dp))
                            }
                            Text("今すぐ取得して記録")
                        }
                        Row(verticalAlignment = Alignment.CenterVertically) {
                            Column(Modifier.weight(1f)) {
                                Text("1日1回 自動記録")
                                Text(
                                    "Shizuku が起動中のときのみ記録されます",
                                    style = MaterialTheme.typography.bodySmall,
                                )
                            }
                            Switch(checked = autoRecord, onCheckedChange = vm::setAutoRecord)
                        }
                    }
                }
            }

            records.firstOrNull()?.let { latest ->
                item { LatestCard(latest, onDetail = { detail = latest }) }
            }

            item {
                Card(Modifier.fillMaxWidth()) {
                    Column(Modifier.padding(16.dp)) {
                        Text("劣化度の推移", fontWeight = FontWeight.Bold)
                        Spacer(Modifier.size(8.dp))
                        HealthChart(records)
                    }
                }
            }

            item {
                Row(verticalAlignment = Alignment.CenterVertically) {
                    Text("履歴 (${records.size}件)", fontWeight = FontWeight.Bold, modifier = Modifier.weight(1f))
                    OutlinedButton(
                        onClick = { exportLauncher.launch("battery_health_${fileStamp()}.csv") },
                        enabled = records.isNotEmpty(),
                    ) { Text("CSV書き出し") }
                }
            }

            items(records, key = { it.id }) { r ->
                HistoryRow(r, onClick = { detail = r }, onDelete = { vm.delete(r) })
            }
        }
    }

    detail?.let { r ->
        AlertDialog(
            onDismissRequest = { detail = null },
            confirmButton = { TextButton(onClick = { detail = null }) { Text("閉じる") } },
            title = { Text(formatTime(r.timestamp)) },
            text = {
                SelectionContainer {
                    Text(
                        r.rawDump,
                        fontFamily = FontFamily.Monospace,
                        fontSize = 11.sp,
                        modifier = Modifier.horizontalScroll(rememberScrollState()),
                    )
                }
            },
        )
    }
}

@Composable
private fun ShizukuCard(state: ShizukuState, onRequest: () -> Unit) {
    val (text, color) = when (state) {
        ShizukuState.READY -> "Shizuku: 接続済み" to MaterialTheme.colorScheme.primaryContainer
        ShizukuState.NO_PERMISSION -> "Shizuku: 権限が必要です" to MaterialTheme.colorScheme.tertiaryContainer
        ShizukuState.NOT_RUNNING -> "Shizuku が起動していません。Shizuku アプリでサービスを開始してください" to MaterialTheme.colorScheme.errorContainer
        ShizukuState.UNSUPPORTED -> "Shizuku のバージョンが古すぎます (v11 以上が必要)" to MaterialTheme.colorScheme.errorContainer
    }
    Card(Modifier.fillMaxWidth(), colors = CardDefaults.cardColors(containerColor = color)) {
        Row(Modifier.padding(16.dp), verticalAlignment = Alignment.CenterVertically) {
            Text(text, Modifier.weight(1f))
            if (state == ShizukuState.NO_PERMISSION) {
                Button(onClick = onRequest) { Text("許可する") }
            }
        }
    }
}

@Composable
private fun LatestCard(r: BatteryRecord, onDetail: () -> Unit) {
    Card(Modifier.fillMaxWidth().clickable(onClick = onDetail)) {
        Column(Modifier.padding(16.dp), verticalArrangement = Arrangement.spacedBy(4.dp)) {
            Text("最新の記録  ${formatTime(r.timestamp)}", style = MaterialTheme.typography.labelMedium)
            Text(
                r.healthPercent?.let { "%.1f%%".format(it) } ?: "算出不可",
                style = MaterialTheme.typography.displayMedium,
                fontWeight = FontWeight.Bold,
            )
            Text("算出元: ${r.healthSource ?: "-"}", style = MaterialTheme.typography.bodySmall)
            Spacer(Modifier.size(4.dp))
            InfoLine("満充電容量", r.fullChargeMah?.let { "$it mAh" })
            InfoLine("設計容量", r.designCapacityMah?.let { "$it mAh" })
            InfoLine("充電サイクル", r.cycleCount?.let { "$it 回" })
            InfoLine("残量", r.level?.let { "$it %" })
            InfoLine("温度", r.temperatureC?.let { "%.1f ℃".format(it) })
            InfoLine("電圧", r.voltageMv?.let { "$it mV" })
            Text("タップで取得した生データを表示", style = MaterialTheme.typography.bodySmall)
        }
    }
}

@Composable
private fun InfoLine(label: String, value: String?) {
    Row {
        Text(label, Modifier.weight(1f))
        Text(value ?: "-")
    }
}

@Composable
private fun HistoryRow(r: BatteryRecord, onClick: () -> Unit, onDelete: () -> Unit) {
    var confirm by remember { mutableStateOf(false) }
    Card(Modifier.fillMaxWidth().clickable(onClick = onClick)) {
        Row(Modifier.padding(start = 16.dp, top = 8.dp, bottom = 8.dp), verticalAlignment = Alignment.CenterVertically) {
            Column(Modifier.weight(1f)) {
                Text(formatTime(r.timestamp), style = MaterialTheme.typography.labelMedium)
                Text(
                    buildString {
                        append(r.healthPercent?.let { "劣化度 %.1f%%".format(it) } ?: "劣化度 -")
                        r.fullChargeMah?.let { append(" / $it mAh") }
                        r.cycleCount?.let { append(" / ${it}回") }
                    }
                )
            }
            IconButton(onClick = { confirm = true }) {
                Icon(Icons.Default.Delete, contentDescription = "削除")
            }
        }
    }
    if (confirm) {
        AlertDialog(
            onDismissRequest = { confirm = false },
            title = { Text("この記録を削除しますか？") },
            confirmButton = { TextButton(onClick = { confirm = false; onDelete() }) { Text("削除") } },
            dismissButton = { TextButton(onClick = { confirm = false }) { Text("キャンセル") } },
        )
    }
}

private fun formatTime(t: Long) = SimpleDateFormat("yyyy/MM/dd HH:mm", Locale.JAPAN).format(Date(t))
private fun fileStamp() = SimpleDateFormat("yyyyMMdd_HHmm", Locale.US).format(Date())
