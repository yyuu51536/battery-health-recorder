<#
.SYNOPSIS
    Windows のバッテリー状況を取得し、劣化具合 (健全性 %) を CSV に記録するツール。

.DESCRIPTION
    取得元 (上から優先、足りない値は下で補完):
      1. WMI (root\wmi) BatteryStaticData / BatteryFullChargedCapacity / BatteryCycleCount / BatteryStatus
      2. powercfg /batteryreport /xml
      3. Win32_Battery (充電残量のみ)

    健全性 (%) = 満充電容量 ÷ 設計容量 × 100
    劣化度 (%) = 100 - 健全性

.EXAMPLE
    .\BatteryHealthRecorder.ps1                 # メニュー表示
    .\BatteryHealthRecorder.ps1 record          # 取得して記録
    .\BatteryHealthRecorder.ps1 show            # 履歴と劣化ペースを表示
    .\BatteryHealthRecorder.ps1 report          # HTML レポート (グラフ) を作成して開く
    .\BatteryHealthRecorder.ps1 install         # 毎日の自動記録をタスク スケジューラに登録
    .\BatteryHealthRecorder.ps1 uninstall       # 自動記録を解除
#>
[CmdletBinding()]
param(
    [Parameter(Position = 0)]
    [ValidateSet('menu', 'record', 'show', 'report', 'install', 'uninstall', 'open')]
    [string]$Command = 'menu',

    # 記録データの保存先フォルダ
    [string]$DataDir = (Join-Path $env:LOCALAPPDATA 'BatteryHealthRecorder'),

    # record: 今日すでに記録済みなら何もしない (自動記録用)
    [switch]$SkipIfRecordedToday,

    # 画面出力を最小限にする (自動記録用)
    [switch]$Quiet,

    # report: 作成後にブラウザで開かない
    [switch]$NoOpen,

    # show: 表示する履歴の件数
    [int]$Last = 20,

    # install: 毎日の記録時刻 (HH:mm)
    [string]$At = '12:00'
)

$ErrorActionPreference = 'Stop'

$script:TaskName = 'BatteryHealthRecorder'
$script:CsvPath = Join-Path $DataDir 'battery_history.csv'
$script:LogPath = Join-Path $DataDir 'recorder.log'
$script:Inv = [Globalization.CultureInfo]::InvariantCulture
$script:TimeFormat = 'yyyy-MM-dd HH:mm:ss'
$script:Columns = @(
    'Timestamp', 'ComputerName', 'BatteryId', 'Manufacturer', 'SerialNumber', 'Chemistry',
    'DesignCapacity_mWh', 'FullChargeCapacity_mWh', 'HealthPercent', 'WearPercent',
    'CycleCount', 'ChargePercent', 'RemainingCapacity_mWh', 'Voltage_mV',
    'PowerOnline', 'Charging', 'Source'
)

# ---------------------------------------------------------------------------
# ユーティリティ
# ---------------------------------------------------------------------------

function Write-Info([string]$Message, [ConsoleColor]$Color = [ConsoleColor]::Gray) {
    if (-not $Quiet) { Write-Host $Message -ForegroundColor $Color }
}

function Write-Log([string]$Message) {
    try {
        if (-not (Test-Path -LiteralPath $DataDir)) { New-Item -ItemType Directory -Path $DataDir -Force | Out-Null }
        $line = '{0}  {1}' -f (Get-Date).ToString($script:TimeFormat), $Message
        [IO.File]::AppendAllText($script:LogPath, $line + [Environment]::NewLine, (New-Object Text.UTF8Encoding $true))
    } catch { }
}

function ConvertTo-Number($Value) {
    if ($null -eq $Value) { return $null }
    $s = "$Value".Trim()
    if ($s -eq '') { return $null }
    $d = 0.0
    if ([double]::TryParse($s, [Globalization.NumberStyles]::Float, $script:Inv, [ref]$d)) { return $d }
    return $null
}

function ConvertTo-CleanString($Value) {
    if ($null -eq $Value) { return '' }
    return ("$Value" -replace '[\x00-\x1F]', '').Trim()
}

function Format-Num($Value, [string]$Format = '0.0') {
    if ($null -eq $Value) { return '' }
    return ([double]$Value).ToString($Format, $script:Inv)
}

function ConvertTo-Time([string]$Text) {
    $t = [datetime]::MinValue
    if ([datetime]::TryParseExact($Text, $script:TimeFormat, $script:Inv, [Globalization.DateTimeStyles]::None, [ref]$t)) { return $t }
    if ([datetime]::TryParse($Text, [ref]$t)) { return $t }
    return $null
}

function Get-CimSafe([string]$ClassName, [string]$Namespace = 'root\wmi') {
    try {
        return @(Get-CimInstance -Namespace $Namespace -ClassName $ClassName -ErrorAction Stop)
    } catch {
        return @()
    }
}

# ---------------------------------------------------------------------------
# バッテリー情報の取得
# ---------------------------------------------------------------------------

function Get-WmiBatteryData {
    $static = Get-CimSafe 'BatteryStaticData'
    $full = Get-CimSafe 'BatteryFullChargedCapacity'
    $cycle = Get-CimSafe 'BatteryCycleCount'
    $status = Get-CimSafe 'BatteryStatus'

    $names = @(@($static) + @($full) + @($status) |
        ForEach-Object { $_.InstanceName } |
        Where-Object { $_ } |
        Select-Object -Unique)

    $list = @()
    foreach ($n in $names) {
        $s = $static | Where-Object { $_.InstanceName -eq $n } | Select-Object -First 1
        $f = $full | Where-Object { $_.InstanceName -eq $n } | Select-Object -First 1
        $c = $cycle | Where-Object { $_.InstanceName -eq $n } | Select-Object -First 1
        $st = $status | Where-Object { $_.InstanceName -eq $n } | Select-Object -First 1

        $design = $null; $fcc = $null; $cyc = $null
        $name = ''; $maker = ''; $serial = ''
        if ($s) {
            $design = ConvertTo-Number $s.DesignedCapacity
            $name = ConvertTo-CleanString $s.DeviceName
            $maker = ConvertTo-CleanString $s.ManufactureName
            $serial = ConvertTo-CleanString $s.SerialNumber
        }
        if ($f) { $fcc = ConvertTo-Number $f.FullChargedCapacity }
        if ($c) { $cyc = ConvertTo-Number $c.CycleCount }

        $remaining = $null; $voltage = $null; $online = $null; $charging = $null
        if ($st) {
            $remaining = ConvertTo-Number $st.RemainingCapacity
            $voltage = ConvertTo-Number $st.Voltage
            $online = $st.PowerOnline
            $charging = $st.Charging
        }

        # 値が 0 のものは「取得できなかった」とみなす
        if ($design -eq 0) { $design = $null }
        if ($fcc -eq 0) { $fcc = $null }
        if ($cyc -eq 0) { $cyc = $null }

        $list += [pscustomobject]@{
            InstanceName       = $n
            Name               = $name
            Manufacturer       = $maker
            SerialNumber       = $serial
            Chemistry          = ''
            DesignCapacity     = $design
            FullChargeCapacity = $fcc
            CycleCount         = $cyc
            RemainingCapacity  = $remaining
            Voltage            = $voltage
            PowerOnline        = $online
            Charging           = $charging
        }
    }
    return $list
}

function Get-PowercfgBatteryData {
    $tmp = Join-Path ([IO.Path]::GetTempPath()) ('bhr-{0}.xml' -f [guid]::NewGuid().ToString('N'))
    try {
        $proc = Start-Process -FilePath 'powercfg.exe' -ArgumentList @('/batteryreport', '/xml', '/output', ('"{0}"' -f $tmp)) `
            -WindowStyle Hidden -Wait -PassThru
        if ($proc.ExitCode -ne 0) { Write-Log "powercfg の終了コード: $($proc.ExitCode)" }
        if (-not (Test-Path -LiteralPath $tmp)) { return @() }

        $xml = New-Object System.Xml.XmlDocument
        $xml.Load($tmp)

        $list = @()
        $batteries = $null
        if ($xml.DocumentElement -and $xml.DocumentElement.Batteries) {
            $batteries = $xml.DocumentElement.Batteries
        }
        if (-not $batteries -or $batteries -is [string]) { return @() }

        foreach ($b in @($batteries.Battery)) {
            if ($null -eq $b -or $b -is [string]) { continue }
            $design = ConvertTo-Number $b.DesignCapacity
            $fcc = ConvertTo-Number $b.FullChargeCapacity
            $cyc = ConvertTo-Number $b.CycleCount
            if ($design -eq 0) { $design = $null }
            if ($fcc -eq 0) { $fcc = $null }
            if ($cyc -eq 0) { $cyc = $null }
            $list += [pscustomobject]@{
                Name               = ConvertTo-CleanString $b.Id
                Manufacturer       = ConvertTo-CleanString $b.Manufacturer
                SerialNumber       = ConvertTo-CleanString $b.SerialNumber
                Chemistry          = ConvertTo-CleanString $b.Chemistry
                DesignCapacity     = $design
                FullChargeCapacity = $fcc
                CycleCount         = $cyc
            }
        }
        return $list
    } catch {
        Write-Log "powercfg の解析に失敗: $($_.Exception.Message)"
        return @()
    } finally {
        Remove-Item -LiteralPath $tmp -Force -ErrorAction SilentlyContinue
    }
}

# WMI の値を優先し、無ければ powercfg の値を使う。使った取得元を $Sources に追加する
function Select-Value($Wmi, $Powercfg, [string]$Name, $Sources = $null) {
    foreach ($pair in @(@($Wmi, 'WMI'), @($Powercfg, 'powercfg'))) {
        $obj = $pair[0]
        if ($null -eq $obj) { continue }
        $v = $obj.$Name
        if ($null -ne $v -and "$v" -ne '') {
            if ($null -ne $Sources -and -not $Sources.Contains($pair[1])) { $Sources.Add($pair[1]) }
            return $v
        }
    }
    return $null
}

function Get-BatteryRecords {
    $now = (Get-Date).ToString($script:TimeFormat)
    $wmi = @(Get-WmiBatteryData)
    $w32 = @(Get-CimSafe 'Win32_Battery' 'root\cimv2')

    $needPowercfg = ($wmi.Count -eq 0) -or
        (@($wmi | Where-Object { $null -eq $_.DesignCapacity -or $null -eq $_.FullChargeCapacity -or $null -eq $_.CycleCount }).Count -gt 0)
    $pc = @()
    if ($needPowercfg) { $pc = @(Get-PowercfgBatteryData) }

    $count = [Math]::Max($wmi.Count, $pc.Count)
    $records = @()
    for ($i = 0; $i -lt $count; $i++) {
        $w = $null; $p = $null
        if ($i -lt $wmi.Count) { $w = $wmi[$i] }

        # powercfg 側はシリアル番号で突き合わせ、無ければ順番で対応させる
        if ($w -and $w.SerialNumber) {
            $p = $pc | Where-Object { $_.SerialNumber -and $_.SerialNumber -eq $w.SerialNumber } | Select-Object -First 1
        }
        if (-not $p -and $i -lt $pc.Count) { $p = $pc[$i] }

        $sources = New-Object System.Collections.Generic.List[string]
        $design = Select-Value $w $p 'DesignCapacity' $sources
        $fcc = Select-Value $w $p 'FullChargeCapacity' $sources
        $cyc = Select-Value $w $p 'CycleCount' $sources
        $name = Select-Value $w $p 'Name'
        $maker = Select-Value $w $p 'Manufacturer'
        $serial = Select-Value $w $p 'SerialNumber'
        $chem = Select-Value $w $p 'Chemistry'

        $remaining = $null; $voltage = $null; $online = $null; $charging = $null
        if ($w) { $remaining = $w.RemainingCapacity; $voltage = $w.Voltage; $online = $w.PowerOnline; $charging = $w.Charging }

        $charge = $null
        if ($null -ne $remaining -and $fcc) {
            $charge = [Math]::Min(100.0, $remaining / $fcc * 100.0)
        } elseif ($i -lt $w32.Count -and $null -ne $w32[$i].EstimatedChargeRemaining) {
            $charge = [double]$w32[$i].EstimatedChargeRemaining
            if (-not $sources.Contains('Win32_Battery')) { $sources.Add('Win32_Battery') }
        }

        $health = $null; $wear = $null
        if ($design -and $fcc) {
            $health = $fcc / $design * 100.0
            $wear = 100.0 - $health
        }

        $idParts = @(@($name, $serial) | Where-Object { $_ })
        $id = if ($idParts.Count -gt 0) { $idParts -join ' / ' } else { 'Battery{0}' -f ($i + 1) }

        $records += [pscustomobject][ordered]@{
            Timestamp              = $now
            ComputerName           = $env:COMPUTERNAME
            BatteryId              = $id
            Manufacturer           = "$maker"
            SerialNumber           = "$serial"
            Chemistry              = "$chem"
            DesignCapacity_mWh     = Format-Num $design '0'
            FullChargeCapacity_mWh = Format-Num $fcc '0'
            HealthPercent          = Format-Num $health '0.0'
            WearPercent            = Format-Num $wear '0.0'
            CycleCount             = Format-Num $cyc '0'
            ChargePercent          = Format-Num $charge '0'
            RemainingCapacity_mWh  = Format-Num $remaining '0'
            Voltage_mV             = Format-Num $voltage '0'
            PowerOnline            = if ($null -eq $online) { '' } else { "$online" }
            Charging               = if ($null -eq $charging) { '' } else { "$charging" }
            Source                 = ($sources -join '+')
        }
    }
    return $records
}

# ---------------------------------------------------------------------------
# 記録データ (CSV)
# ---------------------------------------------------------------------------

function Get-History {
    if (-not (Test-Path -LiteralPath $script:CsvPath)) { return @() }
    return @(Import-Csv -LiteralPath $script:CsvPath -Encoding UTF8)
}

function Save-Records($Records) {
    if (-not (Test-Path -LiteralPath $DataDir)) { New-Item -ItemType Directory -Path $DataDir -Force | Out-Null }
    $lines = @($Records | Select-Object -Property $script:Columns | ConvertTo-Csv -NoTypeInformation)
    try {
        if (-not (Test-Path -LiteralPath $script:CsvPath)) {
            # Excel で文字化けしないよう BOM 付き UTF-8 で新規作成
            [IO.File]::WriteAllLines($script:CsvPath, [string[]]$lines, (New-Object Text.UTF8Encoding $true))
        } else {
            [IO.File]::AppendAllLines($script:CsvPath, [string[]]($lines | Select-Object -Skip 1), (New-Object Text.UTF8Encoding $false))
        }
    } catch [IO.IOException] {
        throw "CSV に書き込めませんでした。Excel などで開いている場合は閉じてから再実行してください。`n$($script:CsvPath)"
    }
}

# ---------------------------------------------------------------------------
# 分析 (劣化ペース・80% 到達予測)
# ---------------------------------------------------------------------------

function Get-Trend($Rows) {
    $pts = @()
    foreach ($r in $Rows) {
        $t = ConvertTo-Time $r.Timestamp
        $h = ConvertTo-Number $r.HealthPercent
        if ($t -and $null -ne $h) { $pts += [pscustomobject]@{ Time = $t; Health = $h } }
    }
    $pts = @($pts | Sort-Object Time)

    $result = [ordered]@{
        Count         = $pts.Count
        First         = $null
        Latest        = $null
        SpanDays      = 0.0
        PerYear       = $null
        Estimated80   = $null
        Fitted        = $null
    }
    if ($pts.Count -eq 0) { return [pscustomobject]$result }

    $result.First = $pts[0]
    $result.Latest = $pts[$pts.Count - 1]
    $t0 = $pts[0].Time
    $result.SpanDays = ($result.Latest.Time - $t0).TotalDays

    # 満充電容量は日々ぶれるので、最小二乗法の直線で傾向を見る (14 日以上・3 件以上)
    if ($pts.Count -ge 3 -and $result.SpanDays -ge 14) {
        $n = $pts.Count; $sx = 0.0; $sy = 0.0; $sxx = 0.0; $sxy = 0.0
        foreach ($p in $pts) {
            $x = ($p.Time - $t0).TotalDays
            $sx += $x; $sy += $p.Health; $sxx += $x * $x; $sxy += $x * $p.Health
        }
        $den = $n * $sxx - $sx * $sx
        if ($den -ne 0) {
            $slope = ($n * $sxy - $sx * $sy) / $den
            $intercept = ($sy - $slope * $sx) / $n
            $result.PerYear = $slope * 365.0
            $fitted = $intercept + $slope * $result.SpanDays
            $result.Fitted = $fitted
            if ($slope -lt 0 -and $fitted -gt 80) {
                $days = (80 - $fitted) / $slope
                if ($days -lt 365 * 30) { $result.Estimated80 = $result.Latest.Time.AddDays($days) }
            }
        }
    }
    return [pscustomobject]$result
}

function Get-HealthLabel($Health) {
    if ($null -eq $Health) { return '不明' }
    if ($Health -ge 80) { return '良好' }
    if ($Health -ge 60) { return '劣化が進行' }
    return '交換推奨'
}

function Get-HealthColor($Health) {
    if ($null -eq $Health) { return [ConsoleColor]::Gray }
    if ($Health -ge 80) { return [ConsoleColor]::Green }
    if ($Health -ge 60) { return [ConsoleColor]::Yellow }
    return [ConsoleColor]::Red
}

function Write-TrendSummary($Rows) {
    $tr = Get-Trend $Rows
    if ($tr.Count -lt 2) { return }
    $diff = $tr.Latest.Health - $tr.First.Health
    Write-Info ('  初回記録 {0} から {1:0} 日で {2:+0.0;-0.0;0.0} ポイント ({3:0.0}% → {4:0.0}%)' -f `
            $tr.First.Time.ToString('yyyy-MM-dd'), $tr.SpanDays, $diff, $tr.First.Health, $tr.Latest.Health)
    if ($null -ne $tr.PerYear) {
        Write-Info ('  劣化ペース (近似直線): {0:+0.0;-0.0;0.0} ポイント/年' -f $tr.PerYear)
        if ($tr.Estimated80) {
            Write-Info ('  健全性 80% 到達の目安: {0}' -f $tr.Estimated80.ToString('yyyy年M月'))
        }
    } else {
        Write-Info '  ※ 劣化ペースは 14 日以上・3 件以上の記録がたまると表示されます' DarkGray
    }
}

# ---------------------------------------------------------------------------
# コマンド
# ---------------------------------------------------------------------------

function Invoke-Record {
    $history = @(Get-History)
    if ($SkipIfRecordedToday) {
        $today = (Get-Date).ToString('yyyy-MM-dd')
        if (@($history | Where-Object { $_.Timestamp -like "$today*" }).Count -gt 0) {
            Write-Info '今日はすでに記録済みのためスキップしました。'
            return
        }
    }

    Write-Info 'バッテリー情報を取得しています...'
    $records = @(Get-BatteryRecords)
    if ($records.Count -eq 0) {
        Write-Log 'バッテリーが見つかりませんでした'
        throw 'バッテリーが見つかりませんでした (デスクトップ PC、またはドライバーが情報を提供していない可能性があります)。'
    }

    Save-Records $records
    Write-Log ('記録: ' + (($records | ForEach-Object { '{0} 健全性={1}% FCC={2} 設計={3} サイクル={4}' -f $_.BatteryId, $_.HealthPercent, $_.FullChargeCapacity_mWh, $_.DesignCapacity_mWh, $_.CycleCount }) -join ' | '))

    if ($Quiet) { return }
    $history = @(Get-History)
    foreach ($r in $records) {
        $h = ConvertTo-Number $r.HealthPercent
        Write-Host ''
        Write-Host ("■ {0}" -f $r.BatteryId) -ForegroundColor Cyan
        if ($r.Manufacturer) { Write-Host ('  メーカー       : {0}' -f $r.Manufacturer) }
        if ($r.Chemistry) { Write-Host ('  種類           : {0}' -f $r.Chemistry) }
        Write-Host ('  設計容量       : {0} mWh' -f (Coalesce $r.DesignCapacity_mWh '不明'))
        Write-Host ('  満充電容量     : {0} mWh' -f (Coalesce $r.FullChargeCapacity_mWh '不明'))
        Write-Host ('  健全性         : ') -NoNewline
        if ($null -ne $h) {
            Write-Host ('{0}% (劣化 {1}%) [{2}]' -f $r.HealthPercent, $r.WearPercent, (Get-HealthLabel $h)) -ForegroundColor (Get-HealthColor $h)
        } else {
            Write-Host '取得できませんでした' -ForegroundColor Yellow
        }
        Write-Host ('  サイクル数     : {0}' -f (Coalesce $r.CycleCount '不明'))
        Write-Host ('  充電残量       : {0}' -f (Coalesce $(if ($r.ChargePercent) { "$($r.ChargePercent)%" }) '不明'))
        Write-Host ('  取得元         : {0}' -f $r.Source) -ForegroundColor DarkGray
        Write-TrendSummary @($history | Where-Object { $_.BatteryId -eq $r.BatteryId })
    }
    Write-Host ''
    Write-Host ('記録しました: {0}' -f $script:CsvPath) -ForegroundColor Green
}

function Coalesce($Value, $Default) {
    if ($null -eq $Value -or "$Value" -eq '') { return $Default }
    return $Value
}

function Invoke-Show {
    $history = @(Get-History)
    if ($history.Count -eq 0) {
        Write-Host 'まだ記録がありません。まず「record」で記録してください。' -ForegroundColor Yellow
        return
    }
    foreach ($g in ($history | Group-Object BatteryId)) {
        Write-Host ''
        Write-Host ("■ {0}  ({1} 件)" -f $g.Name, $g.Count) -ForegroundColor Cyan
        $g.Group | Select-Object -Last $Last | Format-Table -AutoSize `
            @{ Label = '日時'; Expression = { $_.Timestamp } },
            @{ Label = '健全性%'; Expression = { $_.HealthPercent }; Align = 'Right' },
            @{ Label = '満充電mWh'; Expression = { $_.FullChargeCapacity_mWh }; Align = 'Right' },
            @{ Label = '設計mWh'; Expression = { $_.DesignCapacity_mWh }; Align = 'Right' },
            @{ Label = 'サイクル'; Expression = { $_.CycleCount }; Align = 'Right' },
            @{ Label = '残量%'; Expression = { $_.ChargePercent }; Align = 'Right' } | Out-Host
        Write-TrendSummary $g.Group
    }
    Write-Host ''
    Write-Host ('データ: {0}' -f $script:CsvPath) -ForegroundColor DarkGray
}

function Invoke-Report {
    $history = @(Get-History)
    if ($history.Count -eq 0) {
        Write-Host 'まだ記録がありません。まず「record」で記録してください。' -ForegroundColor Yellow
        return
    }
    $templatePath = Join-Path $PSScriptRoot 'report-template.html'
    if (-not (Test-Path -LiteralPath $templatePath)) { throw "テンプレートが見つかりません: $templatePath" }

    $batteries = @()
    foreach ($g in ($history | Group-Object BatteryId)) {
        $rows = @($g.Group | Sort-Object { ConvertTo-Time $_.Timestamp })
        $tr = Get-Trend $rows
        $last = $rows[$rows.Count - 1]
        $points = @()
        foreach ($r in $rows) {
            $points += [ordered]@{
                t      = $r.Timestamp
                h      = ConvertTo-Number $r.HealthPercent
                full   = ConvertTo-Number $r.FullChargeCapacity_mWh
                design = ConvertTo-Number $r.DesignCapacity_mWh
                cycle  = ConvertTo-Number $r.CycleCount
                charge = ConvertTo-Number $r.ChargePercent
                source = $r.Source
            }
        }
        $batteries += [ordered]@{
            id           = $g.Name
            manufacturer = $last.Manufacturer
            serial       = $last.SerialNumber
            chemistry    = $(if ($last.PSObject.Properties['Chemistry']) { $last.Chemistry } else { '' })
            perYear      = $tr.PerYear
            spanDays     = $tr.SpanDays
            estimated80  = $(if ($tr.Estimated80) { $tr.Estimated80.ToString('yyyy-MM-dd') } else { $null })
            points       = $points
        }
    }
    $payload = [ordered]@{
        computer  = $env:COMPUTERNAME
        generated = (Get-Date).ToString($script:TimeFormat)
        csv       = $script:CsvPath
        batteries = $batteries
    }
    $json = (ConvertTo-Json -InputObject $payload -Depth 8 -Compress).Replace('</', '<\/')

    $template = [IO.File]::ReadAllText($templatePath, [Text.Encoding]::UTF8)
    $html = $template.Replace('/*__BATTERY_DATA__*/null', $json)
    $out = Join-Path $DataDir 'battery_report.html'
    if (-not (Test-Path -LiteralPath $DataDir)) { New-Item -ItemType Directory -Path $DataDir -Force | Out-Null }
    [IO.File]::WriteAllText($out, $html, (New-Object Text.UTF8Encoding $false))
    Write-Host ('レポートを作成しました: {0}' -f $out) -ForegroundColor Green
    if (-not $NoOpen) { Start-Process -FilePath $out }
}

function Invoke-Install {
    $ps = Join-Path $PSHOME 'powershell.exe'
    if (-not (Test-Path -LiteralPath $ps)) { $ps = (Get-Process -Id $PID).Path }
    $scriptPath = $PSCommandPath
    $arg = '-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File "{0}" record -Quiet -SkipIfRecordedToday -DataDir "{1}"' -f $scriptPath, $DataDir

    $time = [datetime]::ParseExact($At, 'HH:mm', $script:Inv)
    $action = New-ScheduledTaskAction -Execute $ps -Argument $arg -WorkingDirectory (Split-Path -Parent $scriptPath)
    $settings = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -StartWhenAvailable `
        -ExecutionTimeLimit (New-TimeSpan -Minutes 5) -MultipleInstances IgnoreNew
    $user = [Security.Principal.WindowsIdentity]::GetCurrent().Name
    $principal = New-ScheduledTaskPrincipal -UserId $user -LogonType Interactive -RunLevel Limited
    $desc = 'バッテリーの健全性を 1 日 1 回記録します (BatteryHealthRecorder)'

    $daily = New-ScheduledTaskTrigger -Daily -At $time
    try {
        # 毎日 + ログオン時 (その日まだ記録していなければ記録)
        $logon = New-ScheduledTaskTrigger -AtLogOn -User $user
        Register-ScheduledTask -TaskName $script:TaskName -Action $action -Trigger @($daily, $logon) `
            -Settings $settings -Principal $principal -Description $desc -Force | Out-Null
        Write-Host ('自動記録を登録しました: 毎日 {0} とログオン時 (1 日 1 回まで)' -f $At) -ForegroundColor Green
    } catch {
        # ログオン トリガーは環境によって管理者権限が必要なため、毎日のみで再試行
        Register-ScheduledTask -TaskName $script:TaskName -Action $action -Trigger $daily `
            -Settings $settings -Principal $principal -Description $desc -Force | Out-Null
        Write-Host ('自動記録を登録しました: 毎日 {0} (PC が起動していなかった場合は次回起動時に実行)' -f $At) -ForegroundColor Green
    }
    Write-Host ('タスク名: {0} / データ: {1}' -f $script:TaskName, $script:CsvPath) -ForegroundColor DarkGray
    Write-Host '※ スクリプトの場所を移動した場合は、もう一度 install を実行してください。' -ForegroundColor DarkGray
}

function Invoke-Uninstall {
    if (Get-ScheduledTask -TaskName $script:TaskName -ErrorAction SilentlyContinue) {
        Unregister-ScheduledTask -TaskName $script:TaskName -Confirm:$false
        Write-Host '自動記録を解除しました (記録済みデータは残っています)。' -ForegroundColor Green
    } else {
        Write-Host '自動記録は登録されていません。' -ForegroundColor Yellow
    }
}

function Invoke-Open {
    if (-not (Test-Path -LiteralPath $DataDir)) { New-Item -ItemType Directory -Path $DataDir -Force | Out-Null }
    Start-Process -FilePath 'explorer.exe' -ArgumentList "`"$DataDir`""
}

function Invoke-Menu {
    while ($true) {
        $task = $null
        try { $task = Get-ScheduledTask -TaskName $script:TaskName -ErrorAction SilentlyContinue } catch { }
        Write-Host ''
        Write-Host '==============================================' -ForegroundColor Cyan
        Write-Host '  バッテリー劣化レコーダー for Windows' -ForegroundColor Cyan
        Write-Host '==============================================' -ForegroundColor Cyan
        Write-Host ('  記録件数: {0} 件   自動記録: {1}' -f @(Get-History).Count, $(if ($task) { '有効' } else { '無効' }))
        Write-Host ''
        Write-Host '  1. 今すぐ取得して記録'
        Write-Host '  2. 履歴と劣化ペースを表示'
        Write-Host '  3. グラフ付きレポートを開く (HTML)'
        Write-Host '  4. 毎日の自動記録を登録'
        Write-Host '  5. 自動記録を解除'
        Write-Host '  6. データ フォルダを開く'
        Write-Host '  0. 終了'
        $choice = Read-Host '番号を入力'
        try {
            switch ($choice) {
                '1' { Invoke-Record }
                '2' { Invoke-Show }
                '3' { Invoke-Report }
                '4' { Invoke-Install }
                '5' { Invoke-Uninstall }
                '6' { Invoke-Open }
                '0' { return }
                default { Write-Host '0〜6 の番号を入力してください。' -ForegroundColor Yellow }
            }
        } catch {
            Write-Host ('エラー: {0}' -f $_.Exception.Message) -ForegroundColor Red
        }
    }
}

# ---------------------------------------------------------------------------
# エントリーポイント
# ---------------------------------------------------------------------------

try {
    switch ($Command) {
        'menu' { Invoke-Menu }
        'record' { Invoke-Record }
        'show' { Invoke-Show }
        'report' { Invoke-Report }
        'install' { Invoke-Install }
        'uninstall' { Invoke-Uninstall }
        'open' { Invoke-Open }
    }
} catch {
    Write-Log "エラー: $($_.Exception.Message)"
    if (-not $Quiet) { Write-Host ('エラー: {0}' -f $_.Exception.Message) -ForegroundColor Red }
    exit 1
}
