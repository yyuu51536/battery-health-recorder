package com.example.batteryhealth.ui

import androidx.compose.foundation.Canvas
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Modifier
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.Path
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.unit.dp
import com.example.batteryhealth.data.BatteryRecord
import kotlin.math.max

/** 劣化度 (%) の推移を描く簡易折れ線グラフ */
@Composable
fun HealthChart(records: List<BatteryRecord>, modifier: Modifier = Modifier) {
    val points = records.filter { it.healthPercent != null }.sortedBy { it.timestamp }
    if (points.size < 2) {
        Text("2件以上記録するとグラフが表示されます", style = MaterialTheme.typography.bodySmall)
        return
    }
    val values = points.map { it.healthPercent!! }
    val minV = values.min()
    val maxV = values.max()
    // 小さな変化も見えるよう上下に余白を取る (最低 2% 幅)
    val pad = max(1.0, (maxV - minV) * 0.1)
    val lo = minV - pad
    val hi = maxV + pad
    val t0 = points.first().timestamp.toDouble()
    val t1 = points.last().timestamp.toDouble()

    val lineColor = MaterialTheme.colorScheme.primary
    val gridColor = MaterialTheme.colorScheme.outlineVariant

    Column(modifier) {
        Row(Modifier.fillMaxWidth()) {
            Text("%.1f%%".format(hi), style = MaterialTheme.typography.labelSmall)
        }
        Canvas(
            Modifier
                .fillMaxWidth()
                .height(160.dp)
        ) {
            fun x(t: Long) = ((t - t0) / max(1.0, t1 - t0) * size.width).toFloat()
            fun y(v: Double) = ((hi - v) / (hi - lo) * size.height).toFloat()

            for (i in 0..4) {
                val gy = size.height * i / 4f
                drawLine(gridColor, Offset(0f, gy), Offset(size.width, gy), strokeWidth = 1f)
            }
            val path = Path()
            points.forEachIndexed { i, r ->
                val px = x(r.timestamp)
                val py = y(r.healthPercent!!)
                if (i == 0) path.moveTo(px, py) else path.lineTo(px, py)
            }
            drawPath(path, lineColor, style = Stroke(width = 4f))
            points.forEach { r ->
                drawCircle(lineColor, radius = 6f, center = Offset(x(r.timestamp), y(r.healthPercent!!)))
            }
        }
        Text("%.1f%%".format(lo), style = MaterialTheme.typography.labelSmall)
    }
}
