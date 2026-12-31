# Como contribuir

[English](CONTRIBUTING.md) · **Português (Brasil)**

Dá para ajudar sem escrever código: um problema bem descrito vale tanto quanto uma correção. Escreva em português do Brasil
ou em inglês. Ao participar, você concorda com o [Código de Conduta](CODE_OF_CONDUCT.md).

| Eu quero… | Vá para |
|---|---|
| Avisar que algo está quebrado | [Nova issue](https://github.com/dbrkihel/Vulbis/issues/new/choose) → **Relato de defeito** |
| Avisar que uma missão, feitiço ou combate não está como no jogo | [Nova issue](https://github.com/dbrkihel/Vulbis/issues/new/choose) → **Comportamento do jogo** |
| Sugerir algo | [Nova issue](https://github.com/dbrkihel/Vulbis/issues/new/choose) → **Sugestão** |
| Avisar sobre uma falha de **segurança** | [SECURITY.md](SECURITY.md). **Nunca uma issue** |
| Enviar uma mudança | [Abaixo](#enviar-uma-mudança) |

## Nunca envie
- O cliente do jogo, nem imagens, sons, textos e dados tirados dele.
- Gravações de rede, contas, senhas, chaves ou dados pessoais de alguém. Olhe também as suas capturas de tela.
- Código copiado de um projeto cuja licença não permita.

## Abrir uma issue
1. Procure nas abertas **e nas fechadas**. Se a sua já estiver lá, acrescente nela o que houver de novo.
2. Um problema por issue. Dois problemas, duas issues.
3. Conte o que você fez, o que aconteceu e o que esperava, passo a passo. "Não funciona" não dá para corrigir.
4. Informe os IDs numéricos, se souber: mapa, missão, personagem, item, feitiço.

A etiqueta mostra o que acontece depois:

| Etiqueta | Significa |
|---|---|
| `needs information` | Ninguém conseguiu repetir. Sem resposta em 30 dias ela é fechada, e pode ser reaberta |
| `confirmed` | Alguém conseguiu repetir. Já dá para trabalhar nela |
| `good first issue` | Pequena e bem descrita: boa para começar |

## Enviar uma mudança

**Uma correção pequena** pode vir direto. **Para algo grande, abra uma issue antes** e combine o caminho: ninguém gosta de
recusar um trabalho pronto.

1. Aperte **Fork** no alto da [página do projeto](https://github.com/dbrkihel/Vulbis) e baixe a sua cópia:
   ```bash
   git clone https://github.com/SEU-NOME/Vulbis.git
   cd Vulbis
   git config core.hooksPath tools/hooks
   ```
2. Crie um ramo com um nome que diga o que é: `git switch -c fix-bank-stack`
3. Faça a mudança, como dizem as [diretrizes](docs/pt-BR/guidelines.md). Os comandos estão em
   [Compilar e testar](docs/pt-BR/building.md).
4. Registre e envie:
   ```bash
   git commit -am "Bank: a full stack no longer loses items"
   git push -u origin fix-bank-stack
   ```
5. O GitHub mostra o botão **Compare & pull request**. Aperte e preencha o formulário. Escreva `Fixes #12` para fechar a issue
   12 junto. Ainda não terminou? Escolha **Create draft pull request**.

### O que é avaliado
1. **As conferências automáticas estão verdes.** Se uma falhar, abra-a: as últimas linhas dizem por quê.
2. **Trata de um assunto só**, pequeno o bastante para ser lido de uma vez.
3. **Segurança e dados dos jogadores.** O que mexe em contas, itens, kamas ou rede é lido com mais calma.
4. **Há prova.** Uma correção tem um teste que falhava antes dela. Uma otimização tem números de antes e depois.
5. **Diz de onde vem o comportamento do jogo.** Se você não sabe, diga isso.
6. **Os guias acompanham**, nos dois idiomas, se algo mudou para quem joga ou cuida de um servidor. Se você só escreve em um
   deles, avise e alguém ajuda.

Envie as correções como novos commits no mesmo ramo. Ao ser aceito, tudo vira um commit só, com o título do pull request.
Por isso, escreva o título e o código em inglês, dizendo o que mudou: `Area: what is different now`. A conversa pode ser em
português.

## Ferramentas de IA
São bem-vindas. O autor do que você envia é você: entenda, teste e diga quais ferramentas usou.

## Licença
O que você envia fica sob a licença do projeto, a [GPL-3.0](LICENSE).
