@echo off
rem Battery Control: baixa o codigo do GitHub e monta o app neste PC, com o compilador que ja vem no Windows.
rem Nao precisa de administrador e nao muda nada na seguranca do Windows.
setlocal
title Instalar Battery Control
set "PASTA=%LOCALAPPDATA%\BatteryControl"
set "SITE=https://raw.githubusercontent.com/joaopsm00/BateryMouse/main"
set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
set "ARQS=BateriaMouse.cs Painel.cs Faixa.cs Sobreposicao.cs Atualizar.cs Info.cs Cores.cs Som.cs WidgetLink.cs"

if not exist "%CSC%" set "ERRO=Este Windows nao tem o compilador do .NET Framework 4." & goto falha
if not exist "%PASTA%" mkdir "%PASTA%"
cd /d "%PASTA%" || (set "ERRO=Nao deu para abrir a pasta %PASTA%." & goto falha)

echo Baixando o codigo...
for %%A in (%ARQS%) do (
  curl.exe -fsSL -o "%%A" "%SITE%/%%A" || (set "ERRO=Nao deu para baixar %%A. Confira a internet." & goto falha)
)

echo Montando o app...
"%CSC%" /nologo /target:winexe /optimize+ /codepage:65001 /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /out:BateriaMouse.exe %ARQS%
if errorlevel 1 set "ERRO=Nao deu para montar. Se o app ja estiver aberto, feche-o e tente de novo." & goto falha
if not exist BateriaMouse.exe set "ERRO=O arquivo montado sumiu. O antivirus pode ter bloqueado: mande um print do aviso." & goto falha

echo Abrindo...
start "" "%PASTA%\BateriaMouse.exe"
echo.
echo Pronto! A bateria aparece perto do relogio.
echo Para abrir sempre: botao direito nela, "Iniciar com o Windows".
"%WINDIR%\System32\timeout.exe" /t 8 >nul
exit /b 0

:falha
echo.
echo ERRO: %ERRO%
echo.
pause
exit /b 1
