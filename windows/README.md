# バッテリー劣化レコーダー for Windows

Windows ノート PC のバッテリー状況を取得して、劣化具合（健全性 %）を CSV に記録するツールです。
2 つの形で用意しています。機能と記録データの形式は同じです。

| 版 | ファイル | 特長 |
|---|---|---|
| **exe 版（おすすめ）** | `BatteryHealthRecorder.exe`（ソース: `src/`） | ウィンドウ画面 (GUI) で操作。自動記録時にウィンドウが出ない |
| PowerShell 版 | `BatteryHealthRecorder.bat` + `.ps1` | スクリプトの中身を確認・編集しやすい |

どちらも Windows に最初から入っている機能（.NET Framework 4.8 / PowerShell）だけで動き、インストールや管理者権限は不要です。

## 機能
- バッテリー情報を取得して記録（設計容量・満充電容量・健全性・劣化度・サイクル数・充電残量・電圧）
- 履歴の表示と劣化ペース（ポイント/年）、健全性 80% に達する時期の目安
- グラフ付き HTML レポート（ライト/ダーク対応、マウスで各記録の値を表示、記録一覧つき）
- タスク スケジューラで 1 日 1 回の自動記録（毎日指定時刻 + ログオン時、1 日 1 回まで）
- 複数バッテリー搭載機にも対応（バッテリーごとに記録）
- 記録は Excel で開ける BOM 付き UTF-8 の CSV

## 動作環境
- Windows 10 / 11（exe 版: .NET Framework 4.8 ＝標準搭載 / PowerShell 版: Windows PowerShell 5.1 または PowerShell 7）
- 管理者権限は不要

## 使い方（exe 版）
1. `BatteryHealthRecorder.exe` をダブルクリック → ウィンドウが開く
2. 「今すぐ記録」で記録、下の「毎日自動で記録する」にチェックを入れると自動記録を開始（時刻も変更可）

ウィンドウには次の内容が表示されます。
- 健全性（状態: 良好 / 劣化が進行 / 交換推奨）・劣化度・満充電容量・サイクル数・劣化ペース・80% 到達の目安
- 健全性の推移グラフ（交換目安の 80% を破線で表示、マウスを乗せると各記録の値を表示）
- 記録の一覧（新しい順）
- 「HTML レポート」でブラウザ用のレポート、「データ フォルダ」で CSV の保存先を開く
- バッテリーが複数ある PC では、上部の選択欄で切り替え

- 初回は「Windows によって PC が保護されました」と表示されることがあります（署名なしの exe のため）。
  「詳細情報」→「実行」で起動できます。
- 自動記録を登録すると、exe は `%LOCALAPPDATA%\BatteryHealthRecorder\` にコピーされ、そちらが実行されます。
  ダウンロードした exe は移動・削除してもかまいません。
- PowerShell 版から乗り換える場合も、記録データはそのまま引き継がれます（exe 版で「毎日自動で記録する」をオンにすると自動記録が置き換わります）。

コマンド プロンプトからも使えます（`BatteryHealthRecorder.exe help` で一覧、`menu` で従来のコンソール メニュー）:
```
BatteryHealthRecorder.exe record
BatteryHealthRecorder.exe show --last 50
BatteryHealthRecorder.exe report
BatteryHealthRecorder.exe install --at 21:00
BatteryHealthRecorder.exe uninstall
```

### exe のビルド
.NET SDK 8 以降があれば Windows / Linux / macOS のどれでもビルドできます。
```
dotnet build windows/src/BatteryHealthRecorder.csproj -c Release
# → windows/src/bin/Release/net48/BatteryHealthRecorder.exe
```
GitHub Actions（`.github/workflows/windows-exe.yml`）でもビルドされ、成果物としてダウンロードできます。

## 使い方（PowerShell 版）
1. `windows` フォルダを PC の好きな場所にコピー
2. `BatteryHealthRecorder.bat` をダブルクリック → メニューが開く
3. 「1. 今すぐ取得して記録」で記録、「4. 毎日の自動記録を登録」で自動記録を開始

コマンドラインからも使えます:
```
.\BatteryHealthRecorder.bat record      # 取得して記録
.\BatteryHealthRecorder.bat show        # 履歴と劣化ペースを表示
.\BatteryHealthRecorder.bat report      # グラフ付きレポートを作成して開く
.\BatteryHealthRecorder.bat install     # 自動記録を登録（-At 21:00 で時刻を指定）
.\BatteryHealthRecorder.bat uninstall   # 自動記録を解除
.\BatteryHealthRecorder.bat open        # データ フォルダを開く
```
`-DataDir <フォルダ>` で保存先を変えられます（OneDrive 上に置けば複数 PC の記録をまとめられます）。

> スクリプトを別の場所に移動したら、`install` をもう一度実行してください（タスクはスクリプトのパスを覚えています）。

## 保存されるファイル
既定の保存先: `%LOCALAPPDATA%\BatteryHealthRecorder\`

| ファイル | 内容 |
|---|---|
| `battery_history.csv` | 記録データ |
| `battery_report.html` | 最後に作成したレポート |
| `recorder.log` | 自動記録の実行ログ・エラー |

CSV の列: `Timestamp, ComputerName, BatteryId, Manufacturer, SerialNumber, Chemistry, DesignCapacity_mWh, FullChargeCapacity_mWh, HealthPercent, WearPercent, CycleCount, ChargePercent, RemainingCapacity_mWh, Voltage_mV, PowerOnline, Charging, Source`

## 劣化度の取得元
**健全性 (%) = 満充電容量 ÷ 設計容量 × 100**、劣化度 = 100 − 健全性

| 優先 | 情報源 | 取得する値 |
|---|---|---|
| 1 | WMI `root\wmi`（`BatteryStaticData` / `BatteryFullChargedCapacity` / `BatteryCycleCount` / `BatteryStatus`） | 設計容量・満充電容量・サイクル数・残容量・電圧・充電状態 |
| 2 | `powercfg /batteryreport /xml` | WMI で取れなかった設計容量・満充電容量・サイクル数を補完 |
| 3 | `Win32_Battery` | 充電残量（%）のみ |

どの情報源から取ったかは `Source` 列に残ります。

## 注意
- 満充電容量はバッテリー内部の推定値で、充放電の仕方やキャリブレーションで日々数 % 上下します。
  1 回の値ではなく、長期の傾向（劣化ペース）を見てください。劣化ペースは 14 日以上・3 件以上の記録から最小二乗法で計算します。
- 新しいバッテリーでは健全性が 100% を超えることがあります。
- 機種やドライバーによっては、設計容量やサイクル数を提供していないため「不明」になります。
- PowerShell 版では、自動記録の実行時に PowerShell のウィンドウが一瞬表示されることがあります（exe 版では表示されません）。
