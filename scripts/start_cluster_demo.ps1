param(
    [switch]$CheckOnly
)

$ErrorActionPreference = "Stop"
$Host.UI.RawUI.WindowTitle = "Khoi Chay Cum Multi-Server + Load Balancer + 2 Client - Nhom 4"

$root = Split-Path -Parent $PSScriptRoot
$serverDir = Join-Path $root "TicketBooking.Server\bin\Debug"
$lbDir = Join-Path $root "TicketBooking.LoadBalancer\bin\Debug"
$clientDir = Join-Path $root "nhom4_Real-time booking and ticketing system\bin\Debug"

$serverExe = Join-Path $serverDir "TicketBooking.Server.exe"
$lbExe = Join-Path $lbDir "TicketBooking.LoadBalancer.exe"
$clientExe = Join-Path $clientDir "nhom4_Real-time booking and ticketing system.exe"

foreach ($p in @($serverExe, $lbExe, $clientExe)) {
    if (-not (Test-Path -LiteralPath $p)) {
        Write-Host "[LOI] Khong tim thay file:" -ForegroundColor Red
        Write-Host "  $p" -ForegroundColor Yellow
        Write-Host "Hay mo Visual Studio va Build solution (Ctrl+Shift+B) truoc!" -ForegroundColor Cyan
        if (-not $CheckOnly) { Read-Host "Nhan Enter de dong" }
        exit 1
    }
}

if ($CheckOnly) {
    Write-Host "CHECK_OK"
    Write-Host "ROOT=$root"
    Write-Host "SERVER_EXE=$serverExe"
    Write-Host "LB_EXE=$lbExe"
    Write-Host "CLIENT_EXE=$clientExe"
    exit 0
}

Write-Host "===================================================================" -ForegroundColor DarkCyan
Write-Host " DANG KHOI CHAY CUM DAT VE REAL-TIME (2 SERVER + 1 LB + 2 CLIENT)" -ForegroundColor Cyan
Write-Host "===================================================================" -ForegroundColor DarkCyan
Write-Host " Thu muc goc: $root"
Write-Host ""

Write-Host "[1/4] Khoi dong Server-1 (TCP :8001, QR :9001, Peer 127.0.0.1:8002)..." -ForegroundColor Green
Start-Process -FilePath $serverExe -WorkingDirectory $serverDir -ArgumentList @("--id", "Server-1", "--port", "8001", "--peers", "127.0.0.1:8002", "--autostart")

Write-Host "[2/4] Khoi dong Server-2 (TCP :8002, QR :9002, Peer 127.0.0.1:8001)..." -ForegroundColor Green
Start-Process -FilePath $serverExe -WorkingDirectory $serverDir -ArgumentList @("--id", "Server-2", "--port", "8002", "--peers", "127.0.0.1:8001", "--autostart")

Start-Sleep -Seconds 2

Write-Host "[3/4] Khoi dong Load Balancer (TCP :9000 -> Server-1 + Server-2)..." -ForegroundColor Yellow
Start-Process -FilePath $lbExe -WorkingDirectory $lbDir -ArgumentList @("--port", "9000", "--nodes", "Server-1=127.0.0.1:8001;Server-2=127.0.0.1:8002", "--mode", "TlsPing")

Start-Sleep -Seconds 2

Write-Host "[4/4] Mo san 2 cua so Client WinForms..." -ForegroundColor Cyan
Start-Process -FilePath $clientExe -WorkingDirectory $clientDir
Start-Process -FilePath $clientExe -WorkingDirectory $clientDir

Write-Host ""
Write-Host "===================================================================" -ForegroundColor DarkCyan
Write-Host " DA KHOI CHAY XONG 5 CUA SO!" -ForegroundColor Green
Write-Host " - Bam phim S tren cua so Load Balancer de xem bang chia tai truc quan."
Write-Host " - Test Failover: bam 'Dung Server' o Server-1 -> Client tu sang Server-2!"
Write-Host "===================================================================" -ForegroundColor DarkCyan
Start-Sleep -Seconds 3
