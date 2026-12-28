@echo off
chcp 65001 >nul
title Planta Minera Dorado S.A. - Servidor Docker y Link Publico
cd /d "%~dp0"

echo ======================================================================
echo   PLANTA MINERA DORADO S.A. - INICIANDO SISTEMA EN DOCKER
echo ======================================================================
echo.

REM 1. Verificar acceso TCP 1433 al SQL Server local de Windows
echo [1/4] Verificando acceso al SQL Server local (puerto 1433)...
powershell -NoProfile -Command ^
  "Add-Type -AssemblyName System.Data; " ^
  "try { " ^
  "  $c = New-Object System.Data.SqlClient.SqlConnection('Server=tcp:127.0.0.1,1433;Database=master;User Id=dorado_web;Password=DoradoWeb2026!Sql;TrustServerCertificate=True;Connect Timeout=3;'); " ^
  "  $c.Open(); $c.Close(); exit 0; " ^
  "} catch { exit 1 }"
if errorlevel 1 (
    echo       SQL Server aun no esta habilitado para Docker. Configurando (1 sola vez)...
    powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\configurar_sql_docker.ps1" -NoPause
    if errorlevel 1 (
        echo.
        echo [ERROR] No se pudo configurar SQL Server local. Ejecute CONFIGURAR_SQL_DOCKER.bat como Administrador.
        pause
        exit /b 1
    )
)
echo       SQL Server local listo para compartir datos con Docker.

REM 2. Verificar si Docker Desktop esta corriendo
docker info >nul 2>&1
if errorlevel 1 (
    echo [2/4] Docker Desktop no esta abierto. Iniciando Docker Desktop...
    if exist "C:\Program Files\Docker\Docker\Docker Desktop.exe" (
        start "" "C:\Program Files\Docker\Docker\Docker Desktop.exe"
    )
    echo Esperando a que el motor de Docker este listo...
    :WAIT_DOCKER
    timeout /t 4 /nobreak >nul
    docker info >nul 2>&1
    if errorlevel 1 goto WAIT_DOCKER
)

echo [2/4] Motor Docker activo.
set "COMPOSE_IMG="
for /f "delims=" %%I in ('docker compose images -q inventario-web 2^>nul') do set "COMPOSE_IMG=%%I"
if defined COMPOSE_IMG (
    echo [3/4] Arrancando sistema Web precargado y tunel HTTPS conectado a tu SQL Server local...
    docker compose up -d --remove-orphans
) else (
    echo [3/4] Construyendo y levantando sistema Web y tunel HTTPS conectado a tu SQL Server local...
    docker compose up -d --build --remove-orphans
)
if errorlevel 1 (
    echo.
    echo [ERROR] No se pudo iniciar docker compose. Verifique Docker Desktop.
    pause
    exit /b 1
)

echo [4/4] Obteniendo link publico HTTPS para compartir...
powershell -NoProfile -Command ^
  "$url = $null; " ^
  "for ($i = 0; $i -lt 30; $i++) { " ^
  "  $logs = docker logs dorado-tunnel 2>&1 | Out-String; " ^
  "  $m = [regex]::Matches($logs, 'https://[a-zA-Z0-9-]+\.trycloudflare\.com'); " ^
  "  if ($m.Count -gt 0) { $url = $m[$m.Count - 1].Value; break } " ^
  "  Start-Sleep -Seconds 1; " ^
  "} " ^
  "Write-Host ''; " ^
  "Write-Host '======================================================================' -ForegroundColor Yellow; " ^
  "if ($url) { " ^
  "  Set-Clipboard -Value $url; " ^
  "  Write-Host '  SISTEMA EN LINEA (SINCRONIZADO CON TU SQL SERVER LOCAL)' -ForegroundColor Green; " ^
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
