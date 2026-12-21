$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
& $csc /nologo /target:winexe /optimize+ /codepage:65001 `
    /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll `
    "/out:$PSScriptRoot\BateriaMouse.exe" "$PSScriptRoot\BateriaMouse.cs" "$PSScriptRoot\Painel.cs" "$PSScriptRoot\Faixa.cs" "$PSScriptRoot\Sobreposicao.cs"
