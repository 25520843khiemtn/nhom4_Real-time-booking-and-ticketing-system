@echo off
title Khoi Chay Cum Multi-Server + Load Balancer + 2 Client - Nhom 4
if exist "start_cluster_demo.ps1" (
    powershell.exe -NoProfile -ExecutionPolicy Bypass -File "start_cluster_demo.ps1"
) else if exist "scripts\start_cluster_demo.ps1" (
    powershell.exe -NoProfile -ExecutionPolicy Bypass -File "scripts\start_cluster_demo.ps1"
) else (
    echo [LOI] Khong tim thay file start_cluster_demo.ps1
    pause
    exit /b 1
)
if %errorlevel% neq 0 pause
