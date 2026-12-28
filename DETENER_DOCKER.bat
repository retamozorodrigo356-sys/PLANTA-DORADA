@echo off
chcp 65001 >nul
title Detener Sistema Docker - Planta Minera Dorado S.A.
cd /d "%~dp0"
echo Deteniendo contenedores de Planta Minera Dorado S.A. (los datos quedan guardados)...
docker compose stop
echo.
echo Sistema detenido correctamente.
timeout /t 3 >nul
