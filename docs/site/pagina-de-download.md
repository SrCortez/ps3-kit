# Baixar e abrir o PS3 Kit

## Baixar

1. Abra a página de versões: <https://github.com/SrCortez/ps3-kit/releases>.
2. Na versão mais nova, baixe o arquivo `PS3Kit-<versão>.zip`.
3. Extraia o zip (botão direito, **Extrair tudo**). Dentro vem a pasta `PS3 Kit`.
4. Abra a pasta e dê dois cliques em **PS3 Kit.exe**. Não precisa instalar nada.

Precisa de Windows 10 ou 11, de 64 bits.

## "O Windows protegeu o computador"

O programa não é assinado (assinatura custa caro e este é um projeto grátis, de uma pessoa). Por isso, na primeira vez,
o Windows pode mostrar essa tela azul. Clique em **Mais informações** e depois em **Executar assim mesmo**.

Se o Windows perguntar se o programa pode usar a rede, permita em **Redes privadas**: é pela rede da sua casa que ele
fala com o PS3.

## Conferir se o download está inteiro

Cada versão traz, ao lado do zip, um arquivo `.sha256` com a soma do zip. Para conferir, abra o PowerShell na pasta
onde o zip foi baixado e rode:

```
Get-FileHash .\PS3Kit-0.5.0.zip -Algorithm SHA256
```

O valor mostrado tem de ser igual ao do arquivo `.sha256` (maiúsculas e minúsculas não importam). Se for diferente,
apague o zip e baixe de novo, sempre da página de versões acima.

## Baixe só da página de versões

O PS3 Kit só é publicado no endereço acima. Cópia achada em outro site pode ter sido alterada.
