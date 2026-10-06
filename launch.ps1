# 再雇用制度管理システム 起動用（デスクトップのショートカットから実行）
# 1) 専用 LocalDB インスタンスを起動  2) すでに動いていればブラウザを開くだけ
# 3) 動いていなければサーバーを裏で起動し、応答を確認してからブラウザを開く
$ErrorActionPreference = 'Stop'
$root    = Split-Path -Parent $MyInvocation.MyCommand.Path
$publish = Join-Path $root 'publish'
$exe     = Join-Path $publish 'Reemploy.Web.exe'
$url     = 'http://localhost:5300'
$logDir  = Join-Path $root 'logs'
Add-Type -AssemblyName System.Windows.Forms

function Show-Error([string]$msg) {
    [System.Windows.Forms.MessageBox]::Show($msg, '再雇用制度管理システム', 'OK', 'Error') | Out-Null
}

function Test-Up {
    try { (Invoke-WebRequest -Uri "$url/Account/Login" -UseBasicParsing -TimeoutSec 3).StatusCode -eq 200 } catch { $false }
}

try {
    if (-not (Test-Path $exe)) { Show-Error "実行ファイルが見つかりません。`n$exe"; exit 1 }

    # すでに起動済みならブラウザを開くだけ
    if (Test-Up) { Start-Process $url; exit 0 }

    # 専用 LocalDB インスタンス（なければ作成）
    $info = & sqllocaldb info 2>$null
    if (-not ($info -contains 'Reemploy')) { & sqllocaldb create Reemploy 2>&1 | Out-Null }
    & sqllocaldb start Reemploy 2>&1 | Out-Null

    # ポート 5300 を別のプログラムが使っていないか
    $busy = Get-NetTCPConnection -LocalPort 5300 -State Listen -ErrorAction SilentlyContinue
    if ($busy) {
        $p = Get-Process -Id $busy[0].OwningProcess -ErrorAction SilentlyContinue
        if ($p -and $p.ProcessName -eq 'Reemploy.Web') { Stop-Process -Id $p.Id -Force; Start-Sleep -Seconds 1 }
        else { Show-Error "ポート 5300 を別のプログラム（$($p.ProcessName)）が使用しています。終了してから再度起動してください。"; exit 1 }
    }

    New-Item -ItemType Directory -Force $logDir | Out-Null
    $stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
    $env:ASPNETCORE_ENVIRONMENT = 'Production'
    Start-Process -FilePath $exe -WorkingDirectory $publish -WindowStyle Hidden `
        -RedirectStandardOutput (Join-Path $logDir "server-$stamp.log") -RedirectStandardError (Join-Path $logDir "server-$stamp.err.log")

    # 初回はデータベース作成とデモデータ投入のため時間がかかる（最大 3 分待つ）
    for ($i = 0; $i -lt 90; $i++) {
        Start-Sleep -Seconds 2
        if (Test-Up) { Start-Process "$url/Account/Login"; exit 0 }
        if (-not (Get-Process -Name 'Reemploy.Web' -ErrorAction SilentlyContinue)) { break }
    }
    Show-Error "起動できませんでした。ログを確認してください。`n$logDir"
    exit 1
}
catch {
    Show-Error ("起動中にエラーが発生しました。`n" + $_.Exception.Message)
    exit 1
}
