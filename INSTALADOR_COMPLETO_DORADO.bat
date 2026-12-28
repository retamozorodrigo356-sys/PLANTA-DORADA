@echo off
chcp 65001 >nul
title Instalador Maestro - Planta Minera Dorado S.A.
cd /d "%~dp0"
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\instalador_maestro.ps1" %*
