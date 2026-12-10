@echo off
title Mo Cong Windows Firewall cho Demo LAN - Nhom 4 Cinema

net session >nul 2>&1
if %errorlevel% neq 0 (
    echo ==============================================================
    echo  [CANH BAO] Can chay script nay voi quyen ADMINISTRATOR!
    echo  Hay bam CHUOT PHAI vao file nay -^> chon "Run as administrator"
    echo ==============================================================
    pause
    exit /b 1
)

echo ==============================================================
echo  DANG MO CONG TCP TREN WINDOWS FIREWALL CHO DEMO MANG LAN...
echo ==============================================================

for %%P in (9000 8001 8002 9001 9002) do (
    netsh advfirewall firewall delete rule name="TicketBooking-Nhom4-TCP-%%P" >nul 2>&1
    netsh advfirewall firewall add rule name="TicketBooking-Nhom4-TCP-%%P" dir=in action=allow protocol=TCP localport=%%P >nul
    echo  [OK] Da mo cong TCP %%P
)

echo.
echo ==============================================================
echo  HOAN TAT! DIA CHI IP LAN (IPv4) CUA MAY NAY:
echo ==============================================================
ipconfig | findstr /i "IPv4"
echo.
echo  - May Client khac chung Wi-Fi nhap:  ^<IP_O_TREN^>  ^| Port: 9000
echo  - Dien thoai quet QR thanh toan / check-in cung Wi-Fi se vao ngay!
echo ==============================================================
pause
