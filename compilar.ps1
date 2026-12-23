# Compila o app com o compilador C# que ja vem no Windows.
param([string]$Saida = "$PSScriptRoot\BateriaMouse.exe")
$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$fontes = "BateriaMouse.cs", "Painel.cs", "Faixa.cs", "Sobreposicao.cs", "Atualizar.cs", "Info.cs", "Cores.cs", "Som.cs", "WidgetLink.cs" | ForEach-Object { "$PSScriptRoot\$_" }
& $csc /nologo /target:winexe /optimize+ /codepage:65001 `
    /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll `
    "/out:$Saida" $fontes
exit $LASTEXITCODE
