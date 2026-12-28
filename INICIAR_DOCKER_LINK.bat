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
REM Limpiar contenedores heredados creados desde otra carpeta/proyecto Compose
for %%C in (dorado-web dorado-tunnel) do (
    for /f "delims=" %%P in ('docker inspect --format "{{index .Config.Labels \"com.docker.compose.project\"}}" %%C 2^>nul') do (
        if /I not "%%P"=="dorado-minero" (
            echo       Reemplazando contenedor previo %%C ^(proyecto %%P^)...
            docker rm -f %%C >nul 2>&1
        )
    )
)
set "COMPOSE_IMG="
for /f "delims=" %%I in ('docker images -q dorado-minero-web:latest 2^>nul') do set "COMPOSE_IMG=%%I"
if defined COMPOSE_IMG (
    echo [3/4] Arrancando imagen dorado-minero-web:latest y tunel HTTPS conectado a tu SQL Server local...
    docker compose up -d --remove-orphans
) else (
    echo [3/4] Construyendo imagen dorado-minero-web:latest y levantando tunel HTTPS...
    docker compose up -d --build --remove-orphans
)
if errorlevel 1 (
    echo.
    echo [ERROR] No se pudo iniciar docker compose. Verifique Docker Desktop.
    pause
    exit /b 1
)

echo [4/4] Verificando salud local y enlace publico HTTPS...
powershell -NoProfile -Command ^
  "$healthOk = $false; " ^
  "for ($i = 0; $i -lt 35; $i++) { " ^
  "  try { $r = Invoke-WebRequest -Uri 'http://localhost:8080/health' -UseBasicParsing -TimeoutSec 3; if ($r.StatusCode -eq 200) { $healthOk = $true; break } } catch {} " ^
  "  Start-Sleep -Seconds 1; " ^
  "} " ^
  "if (-not $healthOk) { " ^
  "  Write-Host '[ERROR] El servidor Web no respondio en http://localhost:8080/health.' -ForegroundColor Red; " ^
  "  docker logs dorado-web --tail 20; exit 1; " ^
  "} " ^
  "$url = $null; " ^
  "for ($i = 0; $i -lt 25; $i++) { " ^
  "  $logs = docker logs dorado-tunnel 2>&1 | Out-String; " ^
  "  $m = [regex]::Matches($logs, 'https://[a-zA-Z0-9-]+\.trycloudflare\.com'); " ^
  "  if ($m.Count -gt 0) { $url = $m[$m.Count - 1].Value; break } " ^
  "  Start-Sleep -Seconds 1; " ^
  "} " ^
  "$pubOk = $false; " ^
  "if ($url) { " ^
  "  $dnsHost = ([Uri]$url).Host; " ^
  "  $dnsReady = $false; " ^
  "  Write-Host '      Esperando publicacion DNS en Cloudflare (sin tocar cache local)...' -ForegroundColor Gray; " ^
  "  for ($i = 0; $i -lt 30; $i++) { " ^
  "    try { " ^
  "      $doh = Invoke-RestMethod -Uri ('https://cloudflare-dns.com/dns-query?name=' + $dnsHost + '&type=A') -Headers @{ Accept = 'application/dns-json' } -TimeoutSec 5; " ^
  "      if ($doh.Status -eq 0 -and $doh.Answer) { $dnsReady = $true; break } " ^
  "    } catch {} " ^
  "    Start-Sleep -Seconds 3; " ^
  "  } " ^
  "  if ($dnsReady) { " ^
  "    Start-Sleep -Seconds 2; " ^
  "    for ($j = 0; $j -lt 10; $j++) { " ^
  "      ipconfig /flushdns | Out-Null; " ^
  "      try { $rp = Invoke-WebRequest -Uri ($url + '/health') -UseBasicParsing -TimeoutSec 4; if ($rp.StatusCode -eq 200) { $pubOk = $true; break } } catch {} " ^
  "      Start-Sleep -Seconds 3; " ^
  "    } " ^
  "  } " ^
  "} " ^
  "Write-Host ''; " ^
  "Write-Host '======================================================================' -ForegroundColor Yellow; " ^
  "if ($url) { " ^
  "  Set-Clipboard -Value $url; " ^
  "  if ($pubOk) { Write-Host '  SISTEMA EN LINEA Y VERIFICADO (HTTP 200)' -ForegroundColor Green } " ^
  "  else { Write-Host '  SISTEMA ACTIVO LOCALMENTE (DNS DE CLOUDFLARE PROPAGANDOSE)' -ForegroundColor Yellow } " ^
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
