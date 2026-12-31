# Arquitetura

[English](../en/architecture.md) · **Português (Brasil)**

> Este é o desenho a que queremos chegar. O [roteiro](roadmap.md) mostra quais partes existem. Hoje os dados dos
> jogadores ficam em SQLite.

## Programas

| Programa | Roda em | O que faz |
|---|---|---|
| Servidor | Linux, Windows | O jogo: entrada, mundo, combate, missões, mercado |
| Site de contas | Linux, Windows | Cadastro, troca e recuperação de senha, por HTTPS |
| Importador | Linux, Windows | Lê um cliente e gera os dados daquela versão |
| Configurador do cliente | Windows | Aponta um cliente existente para um servidor |

O configurador é um programa separado. Ele nunca contém o jogo.

## Dados

| Dados | Onde ficam | No repositório? |
|---|---|---|
| Contas, personagens, itens, guildas, mercado | MariaDB | Só o esquema e suas migrações |
| Mapas, monstros, itens, feitiços, textos | Arquivos somente leitura gerados pelo importador | Não |
| Missões, conversas, posições e correções escritas por nós | `content/`, por ID numérico | Sim |

Com o mundo fora do MariaDB, uma atualização do cliente nunca toca nos dados dos jogadores, e o backup guarda só o que
não dá para refazer.

## Versões do cliente

Cada versão suportada é um *perfil*: as mensagens dela e os dados importados. As regras do jogo não sabem qual perfil
está em uso.

Quando o cliente é atualizado:

1. O importador lê o cliente novo e gera um perfil novo ao lado do antigo.
2. Ele mostra o que foi acrescentado, removido e alterado.
3. Ele confere `content/` com os dados novos e lista cada ID que não existe mais.
4. Os testes rodam no perfil novo. O servidor só troca quando eles passam.

A intenção é que os dados entrem sozinhos. Os nomes das mensagens podem mudar entre versões e exigir ajuste manual. Uma
mecânica nova do jogo sempre exige código novo. O servidor fica no perfil em que está, e os jogadores também, até o
dono trocar.

## Conexão com um servidor

O dono do servidor passa um único endereço. O configurador pergunta ao servidor o nome, a versão do cliente e as portas,
confere se o cliente do jogador combina e guarda tudo. O jogador pode ter vários servidores e escolher entre eles.

## Bots

Os bots são um módulo opcional. Desligado, nada dele é carregado. Um arquivo define quantos são, em que horário jogam,
que idiomas falam e se comerciam, entram em grupos e fazem masmorras.

## Hospedagem

- O servidor roda com um usuário próprio, como serviço do systemd, que reinicia se cair e desliga de forma limpa.
- Só as portas do jogo e o site HTTPS são públicos. O painel de controle e o MariaDB atendem apenas a própria máquina.
- As senhas são guardadas com um hash lento e com sal. Entrada e cadastro limitam tentativas repetidas.
- Nenhuma conta tem senha padrão, e nenhuma é administradora até o dono decidir.
