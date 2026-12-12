# Segurança

O PS3 Kit fala com um console pela rede de casa, apaga arquivos no PS3 a pedido da pessoa e baixa programas de PS3 da
internet para mandar instalar. Uma falha nessas partes é coisa séria, e queremos saber dela antes de todo mundo.

## O que conta como falha de segurança

- O programa apagar ou sobrescrever no PS3 algo que a pessoa não escolheu.
- O programa apagar, criar ou alterar arquivo no computador fora das pastas dele e da pasta que a pessoa escolheu.
- Um arquivo baixado ser posto na fila sem a conferência de tamanho e de soma, ou vir de um endereço que não é a página
  de versões do autor.
- O programa executar no computador algo que baixou.
- Outro aparelho da rede conseguir fazer o PS3 Kit enviar, instalar ou apagar sem a pessoa pedir, ou ler arquivos do
  computador pelo modo rede instável além do arquivo que está sendo enviado.
- A senha do FTP ser gravada ou mostrada onde não devia.

## Como avisar

**Não abra uma issue pública.** Use o aviso particular do GitHub: na página do repositório, aba **Security**, botão
**Report a vulnerability**. Conte a versão do programa, o Windows, o que você fez e o que aconteceu. Se tiver, junte o
texto de "Copiar detalhes".

## O que esperar

- Só a versão mais nova recebe correção.
- O projeto é mantido por uma pessoa, no tempo livre: a resposta pode levar alguns dias.
- Quem avisou é citado nas novidades da versão que corrige, se quiser.
