# バッテリー劣化レコーダー

- **Android 版** (Shizuku) … このページ / `app/`
- **Windows 版** (exe / PowerShell) … [`windows/`](windows/README.md)

---

## Android 版 (Shizuku)

Shizuku 経由で shell 権限のコマンドを実行し、端末のバッテリー劣化度（健全性 %）を取得して
端末内データベース (Room) に記録する Android アプリです。

## 機能
- Shizuku の接続状態表示・権限リクエスト
- ワンタップで取得 → 自動保存
- 劣化度・満充電容量・設計容量・サイクル数・温度・電圧を記録
- 劣化度の推移グラフ、履歴一覧（タップで生データ表示 / 削除）
- 1日1回の自動記録 (WorkManager、Shizuku 起動中のみ)
- CSV 書き出し（Excel 対応 BOM 付き）

## 劣化度の取得元（上から優先）
| 優先 | 情報源 | 備考 |
|---|---|---|
| 1 | `BatteryManager` State of Health | Android 14+。`pm grant` で `BATTERY_STATS` を付与して取得 |
| 2 | Health HAL `batteryStateOfHealth` | `dumpsys android.hardware.health.IHealth/default` |
| 3 | Samsung `fg_asoc` | `/sys/class/power_supply/battery/fg_asoc` |
| 4 | 満充電容量 ÷ 設計容量 | 満充電: HAL → sysfs `charge_full` → batterystats 学習容量 → 推定容量 → Charge counter 推定 / 設計: HAL → sysfs → power_profile |

端末ごとに取れる値が違うため、各記録には「算出元」と取得した生データを保存しています。
機種によっては Charge counter からの推定値しか得られず、精度が低い場合があります。

## ビルド
Android Studio (Ladybug 以降) で開いてビルドするか:
```
./gradlew assembleDebug
```
- compileSdk 35 / minSdk 26 / AGP 8.7.3 / Kotlin 2.0.21 / Gradle 8.11.1

## 使い方
1. 端末に [Shizuku](https://shizuku.rikka.app/) をインストールし、ワイヤレスデバッグ等でサービスを開始
2. 本アプリを起動 →「許可する」で Shizuku 権限を付与
3. 「今すぐ取得して記録」をタップ
