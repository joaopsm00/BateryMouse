@echo off
rem Instala o widget "Bateria" da Xbox Game Bar, que mostra a bateria por cima do jogo em tela cheia.
setlocal
title Instalar o widget do Battery Control
set "MSIX=%~dp0BatteryControlWidget.msix"
set "CER=%~dp0BatteryControlWidget.cer"
set "PS=%WINDIR%\System32\WindowsPowerShell\v1.0\powershell.exe"
if not exist "%MSIX%" set "ERRO=Extraia o zip inteiro antes de abrir este arquivo." & goto falha
if not exist "%CER%" set "ERRO=Extraia o zip inteiro antes de abrir este arquivo." & goto falha

"%PS%" -NoProfile -Command "if (-not (Get-AppxPackage Microsoft.XboxGamingOverlay)) { exit 1 }"
if errorlevel 1 set "ERRO=A Xbox Game Bar nao esta instalada. Instale pela Microsoft Store e tente de novo." & goto falha

"%PS%" -NoProfile -Command "$c = New-Object Security.Cryptography.X509Certificates.X509Certificate2 $env:CER; if (-not (Test-Path ('Cert:\LocalMachine\TrustedPeople\' + $c.Thumbprint))) { exit 1 }"
if not errorlevel 1 goto instalar

echo O widget nao vem da loja, entao o Windows precisa confiar no certificado dele:
echo.
echo   - o certificado "Battery Control" entra em Pessoas Confiaveis deste PC;
echo   - o Windows passa a aceitar qualquer pacote de app assinado com ele;
echo   - o Remover-Widget.bat desfaz isso.
echo.
echo So continue se voce confia em quem te mandou este arquivo.
choice /c SN /n /m "Continuar? [S/N] "
if errorlevel 2 exit /b 0
"%PS%" -NoProfile -Command "try { $p = Start-Process certutil.exe -ArgumentList ('-addstore TrustedPeople \"{0}\"' -f $env:CER) -Verb RunAs -WindowStyle Hidden -PassThru -Wait -ErrorAction Stop; exit $p.ExitCode } catch { exit 1 }"
if errorlevel 1 set "ERRO=O certificado nao foi adicionado. E preciso clicar em Sim no pedido do Windows." & goto falha

:instalar
echo Instalando o widget...
"%PS%" -NoProfile -Command "try { Add-Type -AssemblyName System.IO.Compression.FileSystem; $z = [IO.Compression.ZipFile]::OpenRead($env:MSIX); $r = New-Object IO.StreamReader $z.GetEntry('AppxManifest.xml').Open(); $v = [version]([xml]$r.ReadToEnd()).Package.Identity.Version; $r.Close(); $z.Dispose(); $a = Get-AppxPackage BatteryControl.Widget; if ($a -and [version]$a.Version -ge $v) { 'Ja estava instalado, versao ' + $a.Version; exit 0 }; Add-AppxPackage -Path $env:MSIX -ForceApplicationShutdown -ErrorAction Stop } catch { $_.Exception.Message; exit 1 }"
if errorlevel 1 set "ERRO=O Windows nao instalou o widget. Mande um print desta janela." & goto falha
echo.
echo Pronto! Agora:
echo   1. Deixe o Battery Control aberto (Instalar.bat).
echo   2. Aperte Win + G e abra "Bateria" no menu de widgets.
echo   3. Clique no alfinete para ele ficar por cima do jogo.
echo.
pause
exit /b 0

:falha
echo.
echo ERRO: %ERRO%
echo.
pause
exit /b 1
