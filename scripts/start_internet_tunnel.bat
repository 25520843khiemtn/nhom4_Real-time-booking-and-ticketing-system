@echo off
title Demo via Internet (TCP Tunnel Mien Phi - Pinggy) - Nhom 4 Cinema

where ssh >nul 2>&1
if %errorlevel% neq 0 (
    echo [LOI] May nay chua co lenh ssh (OpenSSH Client cua Windows 10/11).
    echo Ban co the cai trong Settings -^> Apps -^> Optional Features -^> OpenSSH Client.
    pause
    exit /b 1
)

echo =====================================================================
echo  MO DUONG HAM TCP INTERNET MIEN PHI CHO LOAD BALANCER (CONG 9000)
echo =====================================================================
echo  1. Dam bao TicketBooking.LoadBalancer (cong 9000) + Server dang chay.
echo  2. Khi hien dong "tcp://^<TEN_MIEN^>:^<PORT^>" o duoi:
echo     - Tren may Client DUNG 4G / MANG KHAC:
echo       * O "IP Load Balancer": dan ^<TEN_MIEN^>
echo       * O "Port":             dan ^<PORT^>
echo     - Bam Dang nhap -^> Dat ve real-time xuyen Internet!
echo  3. Giu cua so nay mo trong suot buoi demo (Ctrl+C de tat).
echo =====================================================================
echo.

ssh -p 443 -o StrictHostKeyChecking=no -o ServerAliveInterval=30 -R0:localhost:9000 tcp@a.pinggy.io

echo.
echo [THONG BAO] Phien tunnel da ket thuc. Nhan phim bat ky de dong...
pause
