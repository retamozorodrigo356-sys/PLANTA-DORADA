@echo off
chcp 65001 >nul
title Planta Minera Dorado S.A. - Servidor Docker y Link Publico
cd /d "%~dp0"

echo ======================================================================
echo   PLANTA MINERA DORADO S.A. - INICIANDO SISTEMA EN DOCKER
echo ======================================================================
echo.

REM 1. Verificar si Docker Desktop esta corriendo
docker info >nul 2>&1
if errorlevel 1 (
    echo [1/3] Docker Desktop no esta abierto. Iniciando Docker Desktop...
    if exist "C:\Program Files\Docker\Docker\Docker Desktop.exe" (
        start "" "C:\Program Files\Docker\Docker\Docker Desktop.exe"
    )
    echo Esperando a que el motor de Docker este listo...
    :WAIT_DOCKER
    timeout /t 4 /nobreak >nul
    docker info >nul 2>&1
    if errorlevel 1 goto WAIT_DOCKER
)

echo [1/3] Motor Docker activo.
echo [2/3] Levantando base de datos, sistema Web y tunel HTTPS...
docker compose up -d
if errorlevel 1 (
    echo.
    echo [ERROR] No se pudo iniciar docker compose. Verifique Docker Desktop.
    pause
    exit /b 1
)

echo [3/3] Obteniendo link publico HTTPS para compartir...
powershell -NoProfile -Command ^
  "$url = $null; " ^
  "for ($i = 0; $i -lt 25; $i++) { " ^
  "  $logs = docker logs dorado-tunnel 2>&1 | Out-String; " ^
  "  $m = [regex]::Matches($logs, 'https://[a-zA-Z0-9-]+\.trycloudflare\.com'); " ^
  "  if ($m.Count -gt 0) { $url = $m[$m.Count - 1].Value; break } " ^
  "  Start-Sleep -Seconds 1; " ^
  "} " ^
  "Write-Host ''; " ^
  "Write-Host '======================================================================' -ForegroundColor Yellow; " ^
  "if ($url) { " ^
  "  Set-Clipboard -Value $url; " ^
  "  Write-Host '  SISTEMA EN LINEA Y LISTO PARA COMPARTIR' -ForegroundColor Green; " ^
  "  Write-Host ''; " ^
  "  Write-Host ('  LINK PUBLICO (INTERNET):  ' + $url) -ForegroundColor Cyan; " ^
  "  Write-Host '  (El link ya fue COPIADO automaticamente a tu portapapeles: Ctrl+V)' -ForegroundColor Green; " ^
  "} else { " ^
  "  Write-Host '  El tunel aun esta conectando. Ejecute: docker logs dorado-tunnel' -ForegroundColor Yellow; " ^
  "} " ^
  "Write-Host '  LINK LOCAL (ESTA PC):     http://localhost:8080' -ForegroundColor Gray; " ^
  "Write-Host '  USUARIOS DE ACCESO:       admin / admin123   |   almacen / almacen123' -ForegroundColor Gray; " ^
  "Write-Host '======================================================================' -ForegroundColor Yellow;"

echo.
pause
