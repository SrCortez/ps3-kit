# Dúvidas e erros frequentes

<!-- Nota para quem edita: este texto é a fonte única. O programa mostra a mesma coisa na página "Dúvidas
frequentes" e ele será usado no site. Comentários como este não aparecem em nenhum dos dois. -->

## Antes de enviar qualquer coisa

**O que eu preciso fazer no PS3 toda vez que ligo?**
Ative o HEN e espere o aviso do webMAN aparecer na tela. Sem esse aviso o webMAN não está carregado e o
programa não consegue falar com o console. Isso vale a cada vez que o PS3 é ligado.

**O PS3 não aparece na busca. O que faço?**
Confira, nesta ordem: o HEN está ativado e o aviso do webMAN apareceu; o PS3 e o computador estão ligados
no mesmo roteador; o PS3 não está numa rede de convidados. Se nada ajudar, digite o endereço do PS3 à mão
(no console: Configurações > Configurações de Rede > Configurações e Status da Conexão).

**O PS3 abre sozinho a página de configuração do webMAN (`setup.ps3`) e às vezes trava. É o programa?**
Não é o PS3 Kit: ele nunca pede essa página. Quem abre é o menu de jogos do webMAN (a opção "sMAN GUI"),
chamado quando alguém aperta START sozinho ou L2 + R2 juntos no menu do PS3. O controle largado sobre a
mesa costuma apertar L2 e R2 com o próprio peso. Com a lista de jogos vazia, como num console recém-formatado,
esse menu manda atualizar a lista e abre a configuração no navegador do PS3; se isso se repete, o console
pode travar. Para resolver, desmarque "sMAN GUI" na configuração do webMAN e salve, ou apoie o controle
sem peso nos gatilhos.

## Rede

**O PS3 está no Wi-Fi e o envio demora demais. É normal?**
É. O Wi-Fi do PS3 é lento, às vezes menos de 3 MB/s. Prefira ligar o PS3 por cabo de rede. Com cabo, um
jogo de 10 GB costuma levar de 10 a 15 minutos.

**Meu computador está no Wi-Fi e o PS3 no cabo. Funciona?**
Funciona. O jeito de o computador se ligar não importa, desde que ele esteja no mesmo roteador que o PS3.
O que pesa na velocidade é a ligação do PS3.

**O programa diz que o PS3 está em outra rede.**
O endereço digitado pertence a uma rede diferente da do computador. Confira se os dois estão no mesmo
roteador e se o endereço do PS3 não mudou.

**O PS3 não responde nem ao ping, mesmo ligado.**
Rede de convidados e a opção "isolamento de clientes" (ou "isolamento de AP") do roteador escondem os
aparelhos uns dos outros. Ligue o computador e o PS3 na rede principal e desative o isolamento.

**O endereço do PS3 muda de vez em quando.**
O roteador pode dar um endereço novo ao console. Para resolver de vez, fixe o endereço do PS3 no
roteador (reserva de DHCP, em geral na tela "DHCP" ou "LAN" do roteador).

**O PS3 responde mas o envio por FTP falha.**
Algum programa de segurança ou firewall do computador, ou o próprio webMAN, está bloqueando a porta do
FTP. Libere o PS3 Kit no firewall do Windows quando ele pedir. Se o webMAN estiver com limite de
endereços ou modo ADMIN, veja a pergunta sobre segurança abaixo.

**Posso ligar o PS3 direto no computador, sem roteador?**
Sim, com um cabo de rede comum, se o computador tiver uma entrada de rede livre. Ligue o cabo, espere cerca de um
minuto e abra a tela Conectar: o programa percebe o cabo e mostra o endereço que você deve digitar no PS3. Nada muda na
configuração do Windows. Enquanto estiver assim, o PS3 fica sem internet.

**Uso VPN ou máquina virtual e o programa não acha o PS3.**
O Windows pode estar procurando pelo caminho errado. Na tela Conectar, em "Placa de rede usada para falar com o PS3",
escolha a placa que está no mesmo roteador que o console. A opção só aparece quando há mais de uma placa ligada.

## Envio e instalação

**Posso instalar a partir de um pendrive ligado no PS3?**
Não use. O programa envia para o disco interno do PS3, que é muito mais rápido e confiável.

**Quanto espaço livre eu preciso?**
O dobro do tamanho do item, mais uma folga de 2 GB. O arquivo enviado e o jogo instalado existem juntos até o fim da instalação.
Ao terminar, o PS3 apaga sozinho o arquivo de um jogo grande; o de um pacote pequeno o programa apaga
quando consegue confirmar a instalação. O programa avisa quando o espaço não basta.

**Como envio ROMs?**
Arraste a pasta em que elas estão, com o nome do sistema: `SNES`, `NES`, `MEGADRIVE`, `GBA`, `MAME` e os outros que o
webMAN reconhece. Arquivo solto também serve quando a extensão não deixa dúvida (`.sfc`, `.nes`, `.gba`). Tudo vai para
`/dev_hdd0/ROMS/`, na pasta do sistema. Para aparecer no PS3, ele precisa da opção ROMS marcada na página de
configuração do webMAN, do ROMS/PKG Launcher (vem com o instalador do webMAN MOD) e do RetroArch.

**O que acontece com um jogo que foi pulado?**
Pulado é o jogo cuja instalação ficou parada no PS3 por muito tempo: o programa passa para o próximo e, no fim,
pergunta se quer tentar esse de novo. Falta de espaço é outra coisa: aparece como falha, com quanto há e quanto
precisa. Nesse caso, apague do PS3 o que você não usa mais e envie o item de novo.

**O PS3 não instalou sozinho (`install.ps3` falhou).**
Isso depende da versão do webMAN e pode falhar. Nesse caso o arquivo já está no PS3, e você instala à mão:
no menu do console, vá em Jogo > Package Manager > Install Package Files > Standard e escolha o arquivo.

**Marquei o modo rede instável e o arquivo foi por FTP mesmo assim. Por quê?**
Nesse modo é o PS3 que busca o arquivo no computador, e o baixador do PS3 só lida bem com pacotes (`.pkg`). Temas,
imagens de disco e pastas vão por FTP, que retoma do ponto em que parou se a rede cair.

**No modo rede instável o envio parou e não volta. O que faço?**
Olhe a TV: quando um download falha, o PS3 pode deixar um aviso aberto que segura os pedidos seguintes. Feche o
aviso e tente de novo. Se não resolver, reinicie o PS3 e ative o HEN outra vez.

**O programa mexe em arquivos que não são dele?**
Sozinho, não: no envio ele nunca troca um arquivo que não enviou (dá outro nome ao novo) e só limpa o que ele mesmo
mandou. Um tema ou uma capa que ele já tinha enviado é trocado pela versão nova. O resto só com o seu sim: na Biblioteca você pode remover um item que o programa não enviou, depois de um
aviso mais forte, e na tela Saves ele pergunta antes de devolver um save por cima de outro.

**Como fico sabendo que saiu versão nova do PS3 Kit?**
Ao abrir, o programa consulta a página dele no GitHub e mostra uma faixa no alto da janela quando há versão nova.
Ele não baixa nem troca nada sozinho: o botão da faixa abre a página Atualizar do site do PS3 Kit, com o que mudou e
como atualizar. Para desligar o aviso, use a janela Sobre.

## Códigos de erro que aparecem na TV

Os códigos são do próprio PS3, não do PS3 Kit. As causas abaixo são as mais comuns; o mesmo código pode ter outra.

**A TV mostrou o erro 80029563, 80029564 ou 80029567 ao instalar um pacote. O que é?**
Quase sempre o desbloqueio não está ativo nesta sessão: em console com HEN, ative o HEN de novo e repita a
instalação. Se continuar, o pacote chegou incompleto (envie de novo) ou não serve para o tipo de desbloqueio
do seu console.

**A TV mostrou o erro 80010006 ao instalar. O que é?**
O PS3 foi instalar um pacote que não está mais na pasta. Acontece quando um pedido de instalação fica esperando
atrás de um aviso aberto na TV e o arquivo é apagado nesse meio tempo. Feche o aviso e envie o pacote de novo.

**A TV mostrou o erro 80023324 no meio de um download. O que é?**
O download feito pelo PS3 parou. É comum com Wi-Fi fraco. Feche o aviso na TV e envie de novo; se repetir,
desmarque o modo rede instável, e o envio passa a ir por FTP.

**A TV mostrou o erro 8071053D ou 80710092 no modo rede instável. O que é?**
O PS3 não conseguiu chegar ao seu computador para buscar o arquivo. Confira se o firewall do Windows liberou o
PS3 Kit, se um antivírus não está bloqueando e se os dois aparelhos estão na mesma rede. Sem o modo rede
instável o envio vai por FTP e não depende disso.

## Segurança

**Como deixar o webMAN mais seguro?**
Ative o modo ADMIN do webMAN, ou limite o acesso ao endereço do seu computador, nas configurações do
webMAN. Assim, outros aparelhos da sua rede não mexem no console. Se você ligar isso e o programa deixar de achar o PS3, confira essa configuração.
