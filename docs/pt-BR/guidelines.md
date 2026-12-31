# Diretrizes de desenvolvimento

[English](../en/guidelines.md) · **Português (Brasil)**

O que toda mudança no Vulbis precisa respeitar. Quando duas regras puxam para lados diferentes, a ordem é: **segurança,
depois os dados dos jogadores, depois estar certo, depois desempenho, depois comodidade.**

## 1. Segurança

**Nada do que vem de um cliente é verdade.** O jogo do outro lado pode ser alterado por quem joga.

- O cliente diz o que *quer*; o servidor decide se ele *pode*. Posição, alcance, custo, preço, quantidade, tempo de espera e
  dono são sempre consultados no servidor.
- A conta e o personagem vêm da sessão, nunca de um campo da mensagem.
- Toda consulta que mexe em item, personagem ou baú filtra pelo dono, mesmo depois de uma conferência que já fez isso.
- Valores entram no SQL como parâmetros. Um nome de tabela ou coluna escrito nele vem de uma lista no código.
- Números de fora passam por conferência de sinal, limite e estouro (`checked`) antes de qualquer conta.

**Quem ainda não entrou recebe pouco.** Uma porta ou mensagem nova tem limite de tempo, de tamanho e por endereço, como fazem
o `ConnectionGuard` e o `LoginThrottle`. Nada é reservado com base em um tamanho que só foi anunciado.

**Segredos ficam fora de vista.** Senhas só são guardadas pelo `Claves`, com um hash lento e com sal. Senhas, tokens, chat e
corpos de mensagens nunca vão para um registro: use `TrafficRedaction` e `Censura`. Nenhuma chave, conta ou endereço entra no
repositório, nem como exemplo.

**Fechado por padrão.** Nenhuma conta existe antes de o dono criar uma, o cadastro e os bots começam desligados e o painel de
controle só responde à própria máquina. Uma opção nova que abre algo começa fechada, e o guia dela diz o que ela expõe.

**Dependências.** Uma nova precisa de motivo no pull request, licença compatível com a GPL-3.0 e manutenção ativa. A
compilação falha com um pacote que tenha falha grave conhecida.

Encontrou uma falha? Veja o [SECURITY.md](../../SECURITY.md). Nunca em uma issue pública.

## 2. Os dados dos jogadores

- Uma operação com itens ou kamas é **uma transação**: ou acontece tudo, ou nada. O banco é gravado primeiro, e a memória e as
  mensagens aos jogadores só mudam depois da confirmação. O `TradeSettlement` é o exemplo.
- Nada é criado nem destruído no caminho: o que sai de um lado chega ao outro, na mesma transação.
- Uma mudança no esquema só acrescenta, pode rodar de novo sem estrago e tem um teste que parte do esquema anterior.
- Uma falha é contada, nunca engolida. Se o servidor consegue seguir sem algo, use o `HiddenFailures`.

## 3. Estar certo

- **Diga de onde vem um comportamento**: dos dados do cliente, de algo visto no jogo, de um guia público. Se for um palpite,
  escreva que é.
- **Dados antes de código.** Se uma tabela do cliente já diz, leia a tabela. Se é uma regra nossa, vai para `content/`, por ID
  numérico.
- **A causa, não o caso.** Nada de caso especial para um ID quando uma regra geral resolve.
- Uma correção tem um teste que falha sem ela. Um teste nunca é afrouxado para passar.

## 4. Desempenho

A referência é uma máquina alugada pequena: 2 núcleos e 4 GB, com todos jogando ao mesmo tempo.

- **Meça antes e depois** e ponha os dois números no pull request. Sem número, não é otimização.
- **Os caminhos quentes** são movimento, combate, o que é enviado a todos de um mapa e o que os bots fazem a cada ciclo. Neles:
  nenhuma consulta ao banco dentro de um laço, nenhum arquivo lido de novo, nenhuma alocação desnecessária.
- O mundo é lido uma vez e compartilhado. No que é compartilhado não se escreve.
- Uma trava protege só memória: nunca fica presa durante uma consulta, um envio ou uma espera.
- Um jogador lento não atrasa mais ninguém. Nada segura uma thread esperando a rede (`.Result`, `.Wait()`, `Thread.Sleep`).
- Tudo o que cresce tem um limite ou algo que remova o que é velho: caches, filas, contadores por endereço.
- Trabalho que se repete por relógio não custa nada quando não há ninguém para recebê-lo.

Como referência, o servidor usa cerca de 900 MB com o mundo aberto e cerca de 1,5 GB com 100 bots.

## 5. Organização

| O quê | Onde |
|---|---|
| Uma mensagem do jogo | Um tratador tipado em `src/Vulbis.Server/Handlers`, com mensagens pelo nome. Nunca um nome interno como `iuk` em uma regra |
| Uma regra ou cálculo | Uma classe própria, sem rede nem banco, para poder ser testada sozinha |
| Leitura e escrita no banco | `Managers` e `Database` |
| O que uma missão, personagem ou lugar faz | `content/`, por ID numérico |
| Algo opcional | Um módulo em `mods/`, através do `Vulbis.Contract` |

- Código e comentários novos em inglês. Parte do que foi herdado está em espanhol: renomeie quando já for mexer ali, em um
  commit separado.
- Um comentário diz **por quê**, não o quê. Não deixe código comentado.
- O mais simples que resolva o problema de hoje. Nada de camada, opção ou interface para um uso que ainda não existe.
- `FightHandler` e `EffectEngine` estão grandes demais. Regras novas de combate vão em classes próprias ao lado deles.

## 6. Antes de enviar

```bash
dotnet build Vulbis.slnx
dotnet test Vulbis.slnx --filter "Needs!=ImportedData"     # sem o filtro, se você tiver os dados do jogo
python3 tools/check_repository.py
```

Alguns testes leem o código-fonte e recusam erros conhecidos, como um item alterado sem conferir o dono ou uma senha em um
registro. Se um deles falhar, leia a explicação antes de mudar algo: ela conta o que deu errado da última vez.
