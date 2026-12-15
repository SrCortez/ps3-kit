<#
Tira uma foto do que a TV do PS3 está mostrando e traz para o computador, pela rede.

O webMAN MOD grava a foto no HD do console (comando /xmb.ps3$screenshot/<caminho>) e ela sai por FTP.
Serve para ver avisos, erros e o resultado de um envio sem ninguém na sala.

Limites: só funciona com o console no menu (com jogo aberto não sai foto). O arquivo temporário é apagado do console.
Para apertar botões de longe existe /pad.ps3?<botão> (cross, circle, up, down, left, right...): usar só com
autorização do dono do console, e desligar o controle virtual depois (/pad.ps3?off).

Uso:  .\foto-da-tv.ps1 -Ip <endereço do PS3> -Saida foto.png
#>
param(
    [Parameter(Mandatory)][string]$Ip,
    [Parameter(Mandatory)][string]$Saida
)
$ErrorActionPreference = 'Stop'
$remoto = '/dev_hdd0/tmp/ps3kit-foto.bmp'
$bmp = [IO.Path]::ChangeExtension([IO.Path]::GetFullPath($Saida), '.tmp.bmp')

& curl.exe -s -m 20 -o NUL ("http://$Ip/xmb.ps3" + '$screenshot' + $remoto)
Start-Sleep -Seconds 2
& curl.exe -s -m 60 -o $bmp "ftp://$Ip$remoto"
if (-not (Test-Path $bmp) -or (Get-Item $bmp).Length -lt 1000) { throw 'O PS3 não entregou a foto. Ele está no menu, com o webMAN e o FTP ligados?' }
& curl.exe -s -m 10 -o NUL "http://$Ip/delete.ps3$remoto"

Add-Type -AssemblyName System.Drawing
$img = [System.Drawing.Image]::FromFile($bmp)
$tamanho = "$($img.Width)x$($img.Height)"
try { $img.Save([IO.Path]::GetFullPath($Saida), [System.Drawing.Imaging.ImageFormat]::Png) } finally { $img.Dispose() }
Remove-Item $bmp
Write-Output "Foto gravada em $Saida ($tamanho)"
