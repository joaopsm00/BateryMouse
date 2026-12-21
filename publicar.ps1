# Prepara uma versao nova para o "Procurar atualizacao" dos apps instalados.
# 1. Suba o numero em Updater.Version (Atualizar.cs).
# 2. .\publicar.ps1 "o que mudou"
# 3. Faca o commit da pasta dist e envie para o GitHub.
param([string]$Novidades = "")
$ErrorActionPreference = "Stop"
$versao = [regex]::Match((Get-Content "$PSScriptRoot\Atualizar.cs" -Raw), 'Version = "([\d.]+)"').Groups[1].Value
if (-not $versao) { throw "Versao nao encontrada em Atualizar.cs" }
$dist = "$PSScriptRoot\dist"
New-Item -ItemType Directory -Force $dist | Out-Null
& "$PSScriptRoot\compilar.ps1" -Saida "$dist\BateriaMouse.exe"
if ($LASTEXITCODE -ne 0) { throw "A compilacao falhou" }
$hash = (Get-FileHash "$dist\BateriaMouse.exe" -Algorithm SHA256).Hash.ToLower()
$texto = "$versao`n$hash`n$Novidades`n"
[IO.File]::WriteAllText("$dist\versao.txt", $texto, (New-Object Text.UTF8Encoding $false))
"Versao $versao pronta em dist\ ($hash)"
