# PS3 Kit

> **Versão de testes (0.5.0).** Pode ter falhas. Se algo der errado, avise.

Programa grátis para Windows que envia pela rede de casa, para um PS3 desbloqueado, os arquivos que você já tem
(pacotes `.pkg`, temas `.p3t`, imagens `.iso`) e manda o console instalar. Conversa com o
[webMAN MOD](https://github.com/aldostools/webMAN-MOD) que está no PS3: sem pendrive e sem digitar endereço no
navegador do console.

![A fila de envio do PS3 Kit, com dois pacotes e um tema](docs/imagens/tela-fila.png)

*A fila de envio. As capturas desta página foram feitas no modo demonstração, com nomes inventados.*

## Baixar

Página de versões: <https://github.com/SrCortez/ps3-kit/releases>. Site do programa: <https://ps3kit.pages.dev>.

- Windows 10 ou 11, de 64 bits.
- Nada a instalar: extraia o zip, abra a pasta `PS3 Kit` e dê dois cliques em **PS3 Kit.exe**.
- Na primeira vez o Windows pode mostrar "O Windows protegeu o computador", porque o programa não é assinado. Como
  abrir e como conferir se o download está inteiro: [docs/site/pagina-de-download.md](docs/site/pagina-de-download.md).
- O que mudou em cada versão: [CHANGELOG.md](CHANGELOG.md).

## O que o PS3 precisa ter

- Estar desbloqueado (HEN ou CFW) e com o webMAN MOD instalado. O PS3 Kit não instala nenhum dos dois.
- A cada vez que ligar: ative o HEN e espere o aviso do webMAN aparecer na tela.
- Estar no mesmo roteador que o computador. Por cabo de rede o envio é bem mais rápido que por Wi-Fi.

## O que ele faz

- **Conectar:** procura o PS3 na rede ou aceita o endereço digitado; guarda os consoles já usados. Quando não conecta,
  diz o que conferir. Com mais de uma placa de rede ligada, deixa escolher qual usar.
- **Fila de envio:** arraste arquivos ou uma pasta. O programa reconhece cada arquivo pelo conteúdo, junta as partes de
  um mesmo jogo, confere o espaço livre no PS3, envia por FTP, manda instalar e mostra o resumo do que entrou e do que
  não entrou, com o motivo. Aceita também a pasta de ROMs de um sistema. Se a rede cair no meio, espera e continua. No **modo rede instável** é o PS3 que puxa o
  arquivo do computador.
- **Console:** temperatura, ventoinha, espaço livre e o que o PS3 está fazendo; atualizar a lista de jogos, recarregar
  o menu, reiniciar e desligar; avisa se existe webMAN MOD mais novo.
- **Biblioteca:** o que está no PS3 (pacotes, imagens, jogos instalados), com tamanho, e a remoção de pacotes e imagens
  (com um aviso a mais para o que não foi enviado pelo programa).
- **Saves:** guarda no computador os saves do console e devolve ao mesmo console e ao mesmo usuário.
- **Programas:** instala e atualiza programas livres de PS3 (webMAN MOD, lançadores de PS2 e PSP, prepISO e outros),
  baixados só da página de versões do autor de cada um no GitHub, com conferência de tamanho e de soma.
- **Temas:** mostra os temas de PS3 do catálogo do ThemeLab PS, com prévia, autor e licença; baixa o escolhido, confere
  tamanho e soma e põe na fila. Tema novo publicado no catálogo aparece na lista sem versão nova do programa.
- **Ferramentas:** diz o que é um arquivo, extrai uma `.iso` para uma pasta, cria uma `.iso` a partir de uma pasta de jogo e confere se a cópia que está no PS3 é
  igual à do computador.
- **Dúvidas frequentes:** as respostas de [docs/duvidas-frequentes.md](docs/duvidas-frequentes.md), dentro do programa.

![A tela Console, com temperatura, ventoinha e espaço livre](docs/imagens/tela-console.png)

![A tela Programas, com a lista de programas livres de PS3](docs/imagens/tela-programas.png)

![A tela Temas, com os temas do catálogo do ThemeLab PS](docs/imagens/tela-temas.png)

## O que ele nunca faz

- Não traz, não baixa e não indica jogo, DLC, atualização de jogo, firmware, chave ou licença. Só lida com arquivos que
  já estão no seu computador.
- Não desbloqueia o PS3: não instala HEN nem firmware.
- Não decripta, não reassina e não troca a identificação do console.
- Não executa neste computador nada do que baixa, e não baixa programa nem tema sem você clicar.
- Não tem conta, anúncio nem coleta de dados, e não se atualiza sozinho. Só fala com a internet em quatro lugares: ao
  abrir, para ver no GitHub se saiu versão nova do PS3 Kit (dá para desligar na janela Sobre); na tela Console, para
  consultar no GitHub se há webMAN mais novo (dá para desligar); na tela Programas, quando você pede; e na tela Temas,
  que lê a lista e as prévias do site do ThemeLab PS quando é aberta.

## Aviso legal

O PS3 Kit não fornece jogos, firmware nem chaves, e não diz onde consegui-los. Use o programa só com arquivos que você
já tem. O autor não apoia a pirataria e não responde pelo uso que cada pessoa faz do programa. O programa é oferecido
como está, sem garantia de nenhum tipo.

PlayStation e PS3 são marcas da Sony Interactive Entertainment. O PS3 Kit é um projeto independente, sem ligação com a
Sony nem com os autores do webMAN MOD e dos outros programas de PS3 que ele ajuda a instalar.

## Achou um erro?

Avise em <https://github.com/SrCortez/ps3-kit/issues>. Falha de segurança não vai ali: veja o
[SECURITY.md](SECURITY.md).

Quando algo dá errado, a janela de erro tem o botão **Copiar detalhes**: mande esse texto junto com o que você estava
fazendo, o modelo do PS3, o firmware e a versão do webMAN. Os registros de erro ficam em `%LOCALAPPDATA%\PS3Kit\log`.

## Apoie o projeto

O programa é grátis e continua grátis. Se ele ajudou você, um Pix a partir de R$ 2 ajuda a manter o desenvolvimento: [apoiar com Pix](https://livepix.gg/srcortez). Doar não libera nada a mais.

## Para quem programa

Requer o .NET 10 SDK (`winget install --id Microsoft.DotNet.SDK.10 -e`).

```
dotnet build
dotnet test
dotnet run --project src/PS3Kit.App
dotnet run --project src/PS3Kit.App -- --demo
```

- `--demo` abre as telas contra um PS3 que só existe dentro do programa: não usa a rede e guarda os dados à parte.
- Os testes não tocam rede nem console: usam dublês e respostas guardadas do webMAN (`tests/PS3Kit.Core.Tests/Fixtures`),
  com nomes e endereços inventados.
- `scripts/empacotar.ps1` monta o zip e a soma SHA-256 em `publish`. A versão fica num lugar só, o
  `Directory.Build.props`.
- O repositório público é uma cópia limpa do repositório de trabalho: deixa de fora os documentos internos e é
  recusada se sobrar nome, caminho de máquina, endereço de rede de verdade ou link quebrado. Por isso o histórico
  público começa num commit único.

Estrutura:

- `src/PS3Kit.Core`: regras (webMAN, FTP, fila, reconhecimento de arquivo, biblioteca, saves, programas), sem interface.
- `src/PS3Kit.App`: interface WPF (usa `CommunityToolkit.Mvvm`). Os textos das telas ficam em
  `src/PS3Kit.App/Strings.resx`.
- `tests/PS3Kit.Core.Tests` e `tests/PS3Kit.App.Tests`: testes (xunit); os das telas rodam sem abrir janela.
- `tools/PS3Kit.Probe`: programa de linha de comando para exercitar o envio contra um console, fora da interface.

Regras do projeto para quem mexe no código: textos ao usuário em português do Brasil, sem jargão, e todo erro diz o
que fazer; nada de terceiro embutido além das bibliotecas listadas abaixo; nenhum link, lista ou fonte de jogos,
firmware ou chaves, nem em código, teste ou documento; `dotnet build` sem avisos.

## Créditos e licenças

- **Licença do PS3 Kit:** [GPL versão 3](LICENSE). É software livre: você pode usar, estudar, modificar e
  redistribuir; quem redistribuir uma versão modificada tem de manter a mesma licença e oferecer o código-fonte. O
  programa é oferecido sem garantia. Copyright (C) 2026 SrCortez.
- **No PS3, nunca dentro do programa:** o webMAN MOD (aldostools e colaboradores, GPL-3.0), com quem o PS3 Kit conversa.
- **Baixados na hora, nunca embutidos:** os programas da tela Programas. Cada um é do seu autor; a tela mostra o autor
  e a licença de cada um.
- **Dentro do programa:** .NET e WPF (Microsoft), CommunityToolkit.Mvvm e FluentFTP. Os avisos de licença estão em
  [docs/portatil/LICENCAS.txt](docs/portatil/LICENCAS.txt), que acompanha o programa; de onde veio cada texto está em
  [docs/licencas-de-terceiros.md](docs/licencas-de-terceiros.md).
