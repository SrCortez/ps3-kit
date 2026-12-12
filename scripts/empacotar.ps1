# Monta o pacote do PS3 Kit: exe unico (self-contained, win-x64) dentro de um zip com versao + soma SHA-256.
# Uso: .\scripts\empacotar.ps1           -> publish\PS3Kit-<versao>.zip e .zip.sha256
#      .\scripts\empacotar.ps1 -Forcar   -> empacota mesmo com mudancas sem commit (so para ensaio)
# Nada e enviado a lugar nenhum. A versao fica so no Directory.Build.props.
# Texto sem acento de proposito: o PowerShell 5.1 le .ps1 sem BOM como ANSI.
param([switch]$Forcar)

$ErrorActionPreference = 'Stop'
$raiz = Split-Path $PSScriptRoot -Parent

[xml]$projeto = Get-Content -LiteralPath (Join-Path $raiz 'Directory.Build.props') -Raw
$versao = ($projeto.Project.PropertyGroup | ForEach-Object { $_.Version } | Where-Object { $_ } | Select-Object -First 1)
if (-not $versao) { throw 'Nao achei a versao (<Version>) no Directory.Build.props.' }
$versao = $versao.Trim()

if (-not $Forcar) {
    $git = (Get-Command git -ErrorAction SilentlyContinue).Source
    if (-not $git) { throw 'Nao achei o git. Para empacotar so como ensaio: .\scripts\empacotar.ps1 -Forcar' }
    $mudancas = @(& $git -C $raiz status --porcelain)
    if ($LASTEXITCODE -ne 0) { throw 'O git nao conseguiu ler o estado do repositorio.' }
    if ($mudancas.Count -gt 0) {
        throw "Ha mudancas sem commit; o pacote tem de sair de codigo que esta no git. Faca o commit e rode de novo (ou use -Forcar so para ensaio)."
    }
}

$nomeZip = "PS3Kit-$versao.zip"
$saida = Join-Path $raiz 'publish'
$zip = Join-Path $saida $nomeZip
$temp = Join-Path ([IO.Path]::GetTempPath()) ('ps3kit-empacotar-' + [guid]::NewGuid().ToString('N'))
$dotnet = (Get-Command dotnet -ErrorAction SilentlyContinue).Source
if (-not $dotnet) { $dotnet = Join-Path $env:ProgramFiles 'dotnet\dotnet.exe' }

try {
    & $dotnet publish (Join-Path $raiz 'src\PS3Kit.App') -c Release -r win-x64 --self-contained true `
        -p:PublishSingleFile=true -p:DebugType=none -p:DebugSymbols=false -o $temp
    if ($LASTEXITCODE -ne 0) { throw 'O dotnet publish falhou.' }

    $pasta = Join-Path $temp 'PS3 Kit'
    New-Item -ItemType Directory -Force $pasta | Out-Null
    Get-ChildItem $temp -File | Where-Object { $_.Extension -ne '.pdb' } | ForEach-Object {
        $nome = if ($_.Name -eq 'PS3Kit.App.exe') { 'PS3 Kit.exe' } else { $_.Name }
        Move-Item -LiteralPath $_.FullName -Destination (Join-Path $pasta $nome)
    }
    # A licenca do proprio PS3 Kit e os avisos de licenca de terceiros tem de acompanhar o programa.
    Copy-Item -LiteralPath (Join-Path $raiz 'LICENSE') -Destination (Join-Path $pasta 'LICENCA-GPL-3.0.txt') -Force
    foreach ($arquivo in 'LEIA-ME.txt', 'LICENCAS.txt') {
        Copy-Item -LiteralPath (Join-Path $raiz "docs\portatil\$arquivo") -Destination $pasta -Force
    }

    New-Item -ItemType Directory -Force $saida | Out-Null
    # Entradas uma a uma: Compress-Archive do PS 5.1 grava barras invertidas nos nomes.
    Add-Type -AssemblyName System.IO.Compression
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $zipTemp = "$zip.tmp"
    if (Test-Path -LiteralPath $zipTemp) { Remove-Item -LiteralPath $zipTemp -Force }
    $prefixo = (Get-Item -LiteralPath $pasta).FullName
    $arq = [System.IO.Compression.ZipFile]::Open($zipTemp, [System.IO.Compression.ZipArchiveMode]::Create)
    try {
        Get-ChildItem -LiteralPath $pasta -Recurse -File | ForEach-Object {
            $rel = $_.FullName.Substring($prefixo.Length).TrimStart('\').Replace('\', '/')
            [void][System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($arq, $_.FullName, "PS3 Kit/$rel", [System.IO.Compression.CompressionLevel]::Optimal)
        }
    }
    finally { $arq.Dispose() }

    $soma = (Get-FileHash -LiteralPath $zipTemp -Algorithm SHA256).Hash.ToLowerInvariant()
    Move-Item -LiteralPath $zipTemp -Destination $zip -Force
    [IO.File]::WriteAllText("$zip.sha256", "$soma  $nomeZip`n", (New-Object System.Text.ASCIIEncoding))
}
finally {
    if (Test-Path -LiteralPath $temp) { Remove-Item -LiteralPath $temp -Recurse -Force }
}

Write-Output "Pronto: $saida"
Write-Output "  $nomeZip"
Write-Output "  $nomeZip.sha256  ($soma)"
