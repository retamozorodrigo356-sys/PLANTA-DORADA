@echo off
chcp 65001 >nul
title Configurar SQL Server para Docker - Planta Minera Dorado S.A.
cd /d "%~dp0"
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\configurar_sql_docker.ps1"
