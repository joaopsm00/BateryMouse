@echo off
rem Remove o widget e tira o certificado dele dos confiaveis.
setlocal
title Remover o widget do Battery Control
set "CER=%~dp0BatteryControlWidget.cer"
set "PS=%WINDIR%\System32\WindowsPowerShell\v1.0\powershell.exe"
if not exist "%CER%" echo Deixe este arquivo na mesma pasta do BatteryControlWidget.cer. & pause & exit /b 1
"%PS%" -NoProfile -Command "Get-AppxPackage BatteryControl.Widget | Remove-AppxPackage; $c = New-Object Security.Cryptography.X509Certificates.X509Certificate2 $env:CER; Start-Process certutil.exe -ArgumentList ('-delstore TrustedPeople ' + $c.Thumbprint) -Verb RunAs -WindowStyle Hidden -Wait; if ((Get-AppxPackage BatteryControl.Widget) -or (Test-Path ('Cert:\LocalMachine\TrustedPeople\' + $c.Thumbprint))) { exit 1 }"
if errorlevel 1 (echo Nao deu para remover tudo. Tente de novo e clique em Sim no pedido do Windows.) else echo Widget e certificado removidos.
pause
