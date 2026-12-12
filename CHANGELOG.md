# Changelog do PS3 Kit

As mudanças de cada versão, a mais nova primeiro. O número da versão fica num lugar só: `Directory.Build.props`. A
janela **Sobre** mostra esse número.

## [Ainda não lançado]

- Nada ainda.

## [0.1.0] — versão de testes

Primeira versão. Testada com um único PS3 (firmware 4.93 com HEN, webMAN MOD 1.47.50).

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
