# Changelog do PS3 Kit

As mudanças de cada versão, a mais nova primeiro. O número da versão fica num lugar só: `Directory.Build.props`. A
janela **Sobre** mostra esse número.

## [Ainda não lançado]

## [0.3.0] — versão de testes

- **Ferramentas:** "Criar ISO de uma pasta de jogo" junta a pasta (a que tem `PS3_GAME`) num arquivo `.iso` só, no
  formato do makeps3iso: arquivo acima de 4 GB entra inteiro, arquivo partido em `.66600` volta a ser um, e a
  atualização de sistema do disco (`PS3_UPDATE`) fica de fora. Função em teste.

## [0.2.0] — versão de testes

- **Ícone:** o programa ganhou ícone, e ele fica também ao lado do relógio do Windows. Um clique ali traz a janela de
  volta; quando a fila termina com você em outra janela, um aviso diz quantos itens foram concluídos e quantos falharam.
- **Fila:** tema enviado pela tela Temas aparece com o nome do catálogo, não com o nome do arquivo.
- **Programas:** "Já baixei, instalar" pergunta antes de pôr na fila um arquivo cujo nome não é o daquele programa.
- **Dúvidas frequentes:** seção nova com os códigos de erro que o PS3 mostra na TV e a causa mais comum de cada um.
- **Temas:** tela nova com os temas de PS3 do catálogo do ThemeLab PS (prévia, autor, licença). "Enviar para o PS3"
  baixa o tema, confere tamanho e soma e põe na fila; o resumo oferece aplicar. A lista vem do site a cada abertura
  do programa, então tema novo aparece sem versão nova. Temas da PSN não aparecem.
- Download de programa ou tema tenta de novo uma vez quando a conexão cai antes de o arquivo chegar.
- "Iniciar agora" não afirma mais que o jogo está abrindo: pede para conferir na TV. O botão não aparece para imagem
  comum de PS2 em console com HEN, onde ela não abre.
- O aviso de imagem de PS2 sai da tela quando o jogo sai da fila.
- Biblioteca: depois de remover uma imagem de disco, a lista de jogos do webMAN é atualizada.
- A capa de mesmo nome que está ao lado da imagem de disco vai junto, sem precisar ser escolhida.

## [0.1.0] — versão de testes

Primeira versão.

- **Conectar:** procura o PS3 na rede, aceita endereço digitado, guarda os consoles usados e diz o que conferir quando
  não conecta. FTP com usuário e senha, para quem configurou no webMAN.
- **Fila de envio:** arrastar arquivos ou pasta; reconhece pacote, tema e imagem de disco pelo conteúdo; junta as
  partes de um mesmo jogo; confere o espaço livre; envia, manda instalar e mostra o resumo. Continua de onde parou
  depois de fechar o programa. Avisa na TV e pode desligar o PS3 ao terminar.
- **Queda de rede:** durante o envio o programa espera e retoma; se o PS3 apagar o arquivo pela metade, recomeça do
  zero e avisa. Durante a instalação mostra "PS3 sem resposta" e volta sozinho quando o console responde.
- **Modo rede instável:** o PS3 puxa o arquivo do computador, em vez de o computador empurrar por FTP.
- **Console:** temperatura, ventoinha, espaço livre, tempo ligado; atualizar a lista de jogos, recarregar o menu,
  reiniciar e desligar; aviso de webMAN MOD mais novo.
- **Biblioteca:** o que está no PS3, com tamanho, e a remoção de pacotes e imagens (com um aviso a mais para o
  que não foi enviado pelo programa).
- **Saves:** guardar no computador e devolver ao mesmo console e usuário.
- **Programas:** instalar e atualizar programas livres de PS3, baixados só da página de versões do autor no GitHub.
- **Ferramentas:** dizer o que é um arquivo, extrair `.iso` para pasta e conferir a cópia do PS3 com a do computador.
- **Dúvidas frequentes** dentro do programa. Telas em português e em inglês.
