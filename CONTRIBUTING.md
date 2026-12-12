# Como contribuir

Obrigado pelo interesse. O PS3 Kit é um programa para Windows (C# / .NET 10 + WPF) que envia arquivos a um PS3
desbloqueado pela rede e manda instalar, conversando com o webMAN MOD.

## Antes de escrever código

- **Erro ou ideia:** abra uma issue. Falha de segurança: veja o [SECURITY.md](SECURITY.md).
- **Mudança grande:** abra uma issue antes, para combinar o caminho.

## Regras que não se negociam

1. **Só arquivos que a pessoa já tem.** Nenhum link, lista ou fonte de jogos, DLC, firmware, chaves ou licenças, nem em
   código, teste, amostra ou documento. Nada de decriptar, reassinar, instalar HEN ou firmware, trapaça ou troca de
   identificação do console.
2. **Programa de PS3 só da página de versões do autor no GitHub**, baixado na hora, conferido e nunca executado no
   computador. Nada disso entra no repositório nem no pacote.
3. **Nenhum teste automático toca rede ou console.** Os testes usam dublês e respostas guardadas, com nomes e
   endereços inventados; nada de `Thread.Sleep` como prova.
4. **Nada de dado de verdade no repositório:** nome de pessoa, caminho de máquina, endereço de rede de casa,
   identificador de console ou nome de jogo. Amostra tirada de um console é limpa antes de entrar.
5. **Biblioteca nova** só com motivo forte e licença compatível com a GPL versão 3. Diga na issue qual é e por quê.
6. **Textos na tela em português do Brasil, sem jargão, e todo erro diz o que fazer.** Texto cru de exceção nunca vai
   para a tela.

## Como compilar e testar

```
dotnet build
dotnet test
```

A compilação não pode ter avisos e a suíte inteira tem de passar. Correção de defeito vem com um teste que falhava
antes dela.

## Licença das contribuições

O PS3 Kit é distribuído sob a [GNU GPL versão 3](LICENSE). Ao mandar uma contribuição, você concorda que ela seja
distribuída sob a mesma licença.
