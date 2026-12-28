# Changelog do PS3 Kit

As mudanças de cada versão, a mais nova primeiro. O número da versão fica num lugar só: `Directory.Build.props`. A
janela **Sobre** mostra esse número.

## [0.6.0] — versão de testes

- **Espanhol:** o programa inteiro em espanhol, com textos escritos para quem lê nessa língua: telas, mensagens, motivos de
  recusa e dúvidas frequentes. Os menus do PS3 aparecem com o nome que o console mostra em espanhol. Num Windows em espanhol
  o programa já abre assim; em outro, a troca fica na janela Sobre, que agora tem um botão para cada idioma.
- **LEIA-ME:** a lista de quando o programa usa a internet agora inclui o aviso de versão nova.

## [0.5.3] — versão de testes

- **Tempo restante:** quando a instalação demora mais que o previsto, ou a rede cai e o programa espera o PS3, a previsão
  some em vez de mostrar "cerca de 1 s" ou um número parado. Com medições espaçadas, uma velocidade em queda não passa
  mais por estável.
- **Contraste:** links, texto de sucesso e contorno dos campos de digitar e de escolher ficaram mais escuros, para serem
  lidos e vistos com mais facilidade.
- **Modo demonstração:** não grava mais nada no registro de envios de verdade, abre sempre com a fila de exemplo limpa,
  guarda a troca de idioma, mostra os nomes de exemplo no idioma do programa e calcula o tempo restante no ritmo dele.

## [0.5.2] — versão de testes

- **Aviso de versão nova em inglês:** com o programa em inglês, o botão da faixa abre a página Update do site em inglês,
  em vez da página em português.
- **Dúvidas frequentes em inglês:** tirada a frase que dizia que a página Update do site só existia em português.

## [0.5.1] — versão de testes

- **Aviso de versão nova:** o botão da faixa agora abre a página Atualizar do site do PS3 Kit, com o que mudou e como
  atualizar sem perder as configurações, em vez da página do GitHub. A consulta para saber se há versão nova continua
  igual, e nada é baixado sozinho.

## [0.5.0] — versão de testes

- **ROMs na fila:** arraste a pasta com o nome do sistema (SNES, MEGADRIVE, MAME…) ou um arquivo de extensão conhecida; o
  programa envia para a pasta em que o webMAN procura ROMs. Elas aparecem também na Biblioteca.
- **Placa de rede:** com VPN ou placa virtual ligada, dá para escolher na tela Conectar por qual placa falar com o PS3.
- **Cabo direto:** com o PS3 ligado direto no computador, sem roteador, a tela Conectar mostra o endereço a digitar no
  console. Nada muda na configuração do Windows.

## [0.4.0] — versão de testes

- **Aviso de versão nova:** ao abrir, o programa consulta a página dele no GitHub e mostra uma faixa no alto da janela
  quando há versão mais nova. Nada é baixado sozinho; o aviso pode ser desligado na janela Sobre.
- **Inglês:** as dúvidas frequentes, os motivos de recusa de arquivo, a lista de programas e as mensagens de erro que
  ainda saíam em português agora seguem o idioma do programa.
- **Janela Sobre:** a lista de onde o programa usa a internet estava incompleta (faltava a tela Temas).
- **Dúvidas frequentes:** corrigido o que dizia sobre arquivo de mais de 4 GB no modo rede instável e sobre apagar
  itens que o programa não enviou.
- **Leitor de tela:** as dúvidas frequentes eram anunciadas com um nome interno antes do texto; recusas de arquivo, dicas
  de conexão e respostas do resumo agora são faladas quando aparecem.
- **Envio:** um arquivo com o mesmo nome de outro já enviado podia ser juntado ao antigo, ou dado por já enviado. Agora o
  programa confere se é o mesmo arquivo: se não for, tema e capa enviados por ele são trocados e o resto ganha outro nome.
- **Fila:** a fila guardada de um PS3 não é mais usada ao enviar para outro; arquivo do computador que não pode ser lido
  tem aviso próprio, em vez de "a conexão caiu"; uma pasta grande não trava mais a janela ao ser adicionada.
- **Modo rede instável:** uma consulta que falha no meio não derruba mais o envio.
- **Saves:** com um save sendo copiado, a fila, o reiniciar e o desligar esperam, e fechar o programa pergunta antes. Fechar
  também pergunta com uma ISO sendo criada ou extraída.
- **Programas e Temas:** com a fila em andamento, o programa dizia que o arquivo estava na fila sem ele estar. Um site que
  não responde não deixa mais o download esperando para sempre.
- **Ferramentas:** criar ISO recusa, dizendo qual, pasta com atalho ou com pedaço faltando de arquivo dividido; antes a
  imagem saía incompleta sem aviso.
- **Biblioteca e Console:** nomes que só diferem em maiúsculas não impedem mais a lista; tempo ligado acima de 24 horas
  aparecia em dias.
- **Botões desligados:** nas telas Conectar e Fila, o motivo aparece escrito, não só ao passar o mouse.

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
