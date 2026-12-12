# Licenças de terceiros

Os avisos que acompanham o PS3 Kit estão em [portatil/LICENCAS.txt](portatil/LICENCAS.txt). O `scripts/empacotar.ps1`
copia esse arquivo para a pasta do programa, ao lado do `LEIA-ME.txt` e da licença do próprio PS3 Kit
(`LICENCA-GPL-3.0.txt`).

## O que vai dentro do programa e de onde veio cada texto

Copiado por comando em 12/12/2026, dos arquivos dos próprios pacotes, nunca escrito de memória. **Ao mudar a versão do
.NET ou de um pacote, copie de novo.**

| O que | Versão | Licença | Arquivo de origem |
|---|---|---|---|
| FluentFTP | 55.1.0 | MIT | pacote NuGet: `LICENSE.TXT` |
| CommunityToolkit.Mvvm | 8.4.2 | MIT | pacote NuGet: `License.md` e `ThirdPartyNotices.txt` |
| .NET (runtime) | 10.0.15 | MIT | pacote `microsoft.netcore.app.runtime.win-x64`: `LICENSE.TXT` e `THIRD-PARTY-NOTICES.TXT` |
| WPF / Windows Desktop | 10.0.15 | MIT | pacote `microsoft.windowsdesktop.app.runtime.win-x64`: `LICENSE`; avisos de terceiros do SDK 10.0.404 (`Microsoft.NET.Sdk.WindowsDesktop`) |
| Termos da biblioteca .NET | - | - | `LICENSE.txt` da instalação do .NET |

A lista de pacotes foi conferida no `project.assets.json` do programa: além dos dois pacotes acima só aparece o
`Microsoft.NET.ILLink.Tasks`, que é ferramenta de compilação e não vai no pacote.

As quatro licenças são MIT, compatível com a GPL versão 3 do PS3 Kit.

**Não achado nesta conferência** (conferir antes de distribuir para muita gente):

- licença própria de `D3DCompiler_47_cor3.dll` e `vcruntime140_cor3.dll`, que vêm com o WPF;
- avisos de terceiros dentro do pacote do Windows Desktop (por isso foram usados os do SDK).

## O que não vai dentro do programa

- **webMAN MOD** (aldostools e colaboradores, GPL-3.0): fica no PS3. O PS3 Kit só conversa com ele pela rede, pelas
  páginas e pelo FTP que ele oferece. Nenhum trecho do código dele foi copiado.
- **Programas da tela Programas:** baixados na hora, só da página de versões do autor de cada um no GitHub, com
  conferência do tamanho e da soma que o GitHub publica. Nunca embutidos, nunca guardados no repositório e nunca
  executados no computador. A lista (nome, autor, licença, repositório) está em
  `src/PS3Kit.Core/Programs/ProgramCatalog.cs`.
- **Respostas guardadas do webMAN** (`tests/PS3Kit.Core.Tests/Fixtures`): páginas que o webMAN devolveu a um console de
  teste, com identificadores zerados e nomes trocados por inventados. Servem só aos testes.
