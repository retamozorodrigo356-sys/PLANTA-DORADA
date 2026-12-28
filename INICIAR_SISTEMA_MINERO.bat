@echo off
title Planta Minera Dorado S.A.
if exist "%~dp0src\InventarioMinero.WPF\bin\Release\net8.0-windows\InventarioMinero.WPF.dll" xcopy /Y /D /Q "%~dp0src\InventarioMinero.WPF\bin\Release\net8.0-windows\InventarioMinero.*.dll" "%~dp0Ejecutable\" >nul 2>&1
cd /d "%~dp0Ejecutable"
start "" "%~dp0Ejecutable\InventarioMinero.WPF.exe"
exit
