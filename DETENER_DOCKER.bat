@echo off
chcp 65001 >nul
title Detener Sistema Docker - Planta Minera Dorado S.A.
cd /d "%~dp0"
echo Deteniendo contenedores web de Planta Minera Dorado S.A. (tu BD SQL Server local sigue intacta)...
docker compose down --remove-orphans
echo.
echo Acceso web detenido correctamente.
timeout /t 3 >nul
