# Arquitetura

[English](../en/architecture.md) · **Português (Brasil)**

> Este é o desenho a que queremos chegar. O [roteiro](roadmap.md) mostra quais partes existem.

## Programas

| Programa | Roda em | O que faz |
|---|---|---|
| Servidor | Linux, Windows | O jogo: entrada, mundo, combate, missões, mercado |
| Site de contas | Linux, Windows | Cadastro, troca e recuperação de senha, por HTTPS |
| Importador | Linux, Windows | Lê um cliente e gera os dados daquela versão |
| Launcher | Windows | Copia o jogo do jogador e o abre em um servidor |

O launcher é um programa separado. Ele nunca contém o jogo.

## Dados

| Dados | Onde ficam | No repositório? |
|---|---|---|
| Contas, personagens, itens, guildas, mercado | MariaDB | Só o esquema e suas migrações |
| Mapas, monstros, itens, feitiços, textos | Arquivos somente leitura gerados pelo importador | Não |
| Missões, conversas, posições e correções escritas por nós | `content/`, por ID numérico | Sim |

Com o mundo fora do MariaDB, uma atualização do cliente nunca toca nos dados dos jogadores, e o backup guarda só o que
não dá para refazer.

As consultas são escritas uma vez só, nas palavras do SQLite. O `Database/SqlConnection` as roda num arquivo SQLite como
estão, e o `MariaDbTranslator` as passa para as palavras do MariaDB; o que ele não consegue dizer igual, recusa. Nos dois,
quem escreve espera a sua vez, e o que uma transação leu continua valendo quando ela escreve. Os testes rodam nos dois.

## A versão do cliente

O Vulbis é feito para [uma versão do cliente](client.md) e permanece nela. Essa versão é um *perfil*: as mensagens, os
dados importados e a descrição dos arquivos em `client.json`. As regras do jogo só conhecem as mensagens pelo nome, nunca
qual perfil está em uso; assim, uma troca de versão, quando o projeto decidir por uma, não chega até elas.

## Conexão com um servidor

O dono do servidor passa um único endereço. O launcher pergunta ao servidor o nome, a versão do cliente e as portas,
confere se o cliente do jogador combina e guarda tudo. O endereço fica nas configurações, nunca na primeira tela.

## Bots

Os bots são um módulo opcional. Desligado, nada dele é carregado. Um arquivo define quantos são, em que horário jogam,
que idiomas falam e se comerciam, entram em grupos e fazem masmorras. O [mercado simulado](market.md) é outro.

## Hospedagem

- O servidor roda com um usuário próprio, como serviço do systemd, que reinicia se cair e desliga de forma limpa.
- Só as portas do jogo e o site HTTPS são públicos. O painel de controle e o MariaDB atendem apenas a própria máquina.
- As senhas são guardadas com um hash lento e com sal. Entrada e cadastro limitam tentativas repetidas.
- Nenhuma conta tem senha padrão, e nenhuma é administradora até o dono decidir.
