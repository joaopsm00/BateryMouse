# Compila o widget e monta BatteryControlWidget.msix, assinado com um certificado proprio ("CN=Battery Control").
# Trabalha em C:\Users\Public\bw-build porque a ferramenta da Microsoft (cswinrt) falha em caminho com acento.
param([string]$Saida = "$PSScriptRoot\..\BatteryControlWidget.msix", [switch]$SemCompilar)
$ErrorActionPreference = "Stop"
$b = "C:\Users\Public\bw-build"
New-Item -ItemType Directory -Force "$b\src", "$b\tmp" | Out-Null
$env:NUGET_PACKAGES = "$b\pk"; $env:TMP = "$b\tmp"; $env:TEMP = "$b\tmp"; $env:DOTNET_CLI_TELEMETRY_OPTOUT = "1"
Copy-Item "$PSScriptRoot\Widget.csproj", "$PSScriptRoot\App.cs" "$b\src"
if (-not $SemCompilar) {
    dotnet publish "$b\src\Widget.csproj" -c Release -o "$b\out" -v q
    if ($LASTEXITCODE) { throw "A compilacao falhou" }
}
$gb = "$b\pk\microsoft.gaming.xboxgamebar\7.3.2607010"
Copy-Item "$gb\lib\uap10.0\Microsoft.Gaming.XboxGameBar.winmd", "$gb\private\Microsoft.Gaming.XboxGameBar.Private.winmd", "$gb\runtimes\win10-x64\native\Microsoft.Gaming.XboxGameBar.dll", "$PSScriptRoot\AppxManifest.xml" "$b\out"
Remove-Item "$b\out\*.pdb" -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force "$b\out\Assets", "$b\out\GameBar" | Out-Null
Add-Type -AssemblyName System.Drawing
foreach ($n in 44, 50, 150) {
    $i = New-Object Drawing.Bitmap $n, $n; $g = [Drawing.Graphics]::FromImage($i)
    $g.SmoothingMode = "AntiAlias"; $g.TextRenderingHint = "AntiAliasGridFit"
    $f = New-Object Drawing.Font "Segoe MDL2 Assets", ($n * 0.7), ([Drawing.GraphicsUnit]::Pixel)
    $s = New-Object Drawing.StringFormat; $s.Alignment = "Center"; $s.LineAlignment = "Center"
    $g.DrawString([string][char]0xE962, $f, [Drawing.Brushes]::White, (New-Object Drawing.RectangleF 0, 0, $n, $n), $s)
    $i.Save("$b\out\Assets\Logo$n.png"); $g.Dispose(); $i.Dispose()
}
Copy-Item "$b\out\Assets\Logo44.png" "$b\out\GameBar\icon.png"
$ferramentas = (Get-ChildItem "$b\pk\microsoft.windows.sdk.buildtools\*\bin\*\x64\makeappx.exe" | Select-Object -Last 1).DirectoryName
& "$ferramentas\makeappx.exe" pack /o /d "$b\out" /p "$b\w.msix" | Select-Object -Last 3
if ($LASTEXITCODE) { throw "makeappx falhou" }
$c = Get-ChildItem Cert:\CurrentUser\My | Where-Object { $_.Subject -eq "CN=Battery Control" -and $_.HasPrivateKey } | Select-Object -First 1
if (-not $c) { $c = New-SelfSignedCertificate -Type Custom -Subject "CN=Battery Control" -KeyUsage DigitalSignature -FriendlyName "Battery Control Widget" -CertStoreLocation Cert:\CurrentUser\My -NotAfter (Get-Date).AddYears(5) -TextExtension @("2.5.29.37={text}1.3.6.1.5.5.7.3.3", "2.5.29.19={text}") }
& "$ferramentas\signtool.exe" sign /fd SHA256 /sha1 $c.Thumbprint "$b\w.msix"
if ($LASTEXITCODE) { throw "signtool falhou" }
Copy-Item "$b\w.msix" $Saida -Force
Export-Certificate -Cert $c -FilePath ([IO.Path]::ChangeExtension($Saida, "cer")) | Out-Null
Get-Item $Saida | Select-Object Name, Length
