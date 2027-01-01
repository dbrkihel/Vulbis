# Instalação no Linux

[English](../en/installation.md) · **Português (Brasil)**

O Vulbis roda como um serviço do systemd, sem contêiner e sem precisar instalar o .NET. Ele é testado no Debian 13
e no Ubuntu 24.04, em máquinas Intel e AMD de 64 bits.

> Os dados do jogo não vêm no pacote. Você precisa de uma pasta `imported/`: veja [Dados do jogo](importing.md). Sem ela
> a instalação termina, mas o servidor não tem mundo para abrir.

## Requisitos

- Um Linux com systemd e uma conta com `sudo`
- 2 GB de memória: o servidor usa cerca de 900 MB, e mais enquanto liga
- 5 GB de disco, a maior parte para os backups

## Instalar

Monte o pacote em qualquer Linux com o [SDK do .NET 10](building.md):

```bash
tools/package.sh
```

Copie `artifacts/vulbis-linux-x64.tar.gz` para o servidor e, nele:

```bash
tar -xzf vulbis-linux-x64.tar.gz
cd vulbis
sudo ./install.sh --address jogar.example.org
```

Ele instala o [MariaDB](https://mariadb.org) se a máquina não tiver um, e cria dois bancos e um usuário para o servidor.
Não há senha para escolher nem guardar: dentro da própria máquina, o MariaDB reconhece o servidor pela conta do sistema.

`--address` é o nome ou o endereço IP que os jogadores usam. Sem ele, o servidor só responde à própria máquina.

Depois crie o primeiro administrador. Nenhuma conta existe antes desta:

```bash
sudo vulbis account create seunome --admin
```

## Portas

| Porta | Para quê | Abrir aos jogadores |
|---|---|---|
| 5555 | Entrada e lista de servidores | Sim |
| 5556 | O jogo | Sim |
| 6337 | Chat | Sim |
| 80, 443 | HTTPS da API, quando houver um domínio | Sim |
| 8888 | A API sem HTTPS | Só enquanto não houver domínio |
| 15881 | Um launcher na mesma máquina | Não: ela nunca sai da máquina |

## Domínio e HTTPS

Sem isto, as senhas atravessam a internet abertas e o jogo fica sem chat. Um comando resolve os dois, com o nginx na
frente da API e um certificado em que o jogo confia:

```bash
sudo ./https.sh play.example.org --email voce@example.org
```

O certificado vem da Let's Encrypt e se renova sozinho, sem desconectar ninguém. O domínio já precisa apontar para a
máquina, com a porta 80 aberta. Se você tem um certificado de outro lugar, use-o, e repita quando ele for renovado:

```bash
sudo ./https.sh play.example.org --certificate fullchain.pem --key privkey.pem
```

O guia de [Hospedagem](hosting.md) vai do domínio ao firewall e diz o que fazer enquanto não há um servidor alugado.

Em um sistema sem `apt`, configure o seu próprio proxy: HTTPS para o domínio, encaminhando para `127.0.0.1:8888`, com o
cabeçalho `Host: 127.0.0.1:8888` e o `X-Forwarded-For` **substituído** pelo endereço de quem chama. Depois,
`sudo vulbis domain play.example.org CERTIFICADO CHAVE`, com arquivos que o usuário `vulbis` consiga ler, e reinicie o
servidor.

## Contas

O dono as cria, com o comando acima. Para deixar qualquer pessoa criar a sua pelo launcher, use `"OpenRegistration":
true`.

## Como no jogo

Um servidor novo segue o jogo: nível 1, sem kamas, sem presente, no máximo 12 pontos de ação e 6 de movimento, cinco
personagens por conta, nenhum bônus. O que o jogo não tem fica desligado até alguém ligar:

| Opção | O que acrescenta |
|---|---|
| `VillageStalls` | Bancas ao lado do zaap da Vila de Amakna com quase todos os equipamentos, pelo preço que o client dá a cada um |
| `HavenBagLottery` | A máquina da mochila-refúgio sorteia equipamentos que nenhum item do jogo iguala |
| `StartingKamas`, `StartingScrollStats`, `StartingAdventurerSet` | Com o que um personagem novo começa |
| `ExperienceBonusPercent`, `JobExperienceBonusPercent`, `DropBonusPercent`, `KamasBonusPercent` | Mais de cada coisa |

## Onde fica cada coisa

| Caminho | O que guarda |
|---|---|
| `/opt/vulbis/current` | A versão em uso |
| `/var/lib/vulbis/config/server_settings.json` | Configuração |
| MariaDB: `vulbis_accounts`, `vulbis_players` | As contas, e tudo o que é dos jogadores |
| `/var/lib/vulbis/data` | `world.db`, o jogo em si, que o servidor só lê |
| `/var/lib/vulbis/imported` | Dados gerados a partir de um cliente |
| `/var/lib/vulbis/mods` | Módulos opcionais, como os [bots](bots.md) e o [mercado simulado](market.md) |
| `/var/backups/vulbis` | Backups |

Depois de mudar uma configuração: `sudo systemctl restart vulbis`. Depois do primeiro `vulbis module`, as opções de cada
módulo ficam em `/var/lib/vulbis/mods/config/<módulo>.json`.

O log fala a língua de `WindowLanguage`: `en` ou `pt`. Cada linha fica guardada em
`/var/lib/vulbis/logs/emulator_console.log`.

## No dia a dia

```bash
systemctl status vulbis                          # está ligado?
sudo vulbis log                                  # o que está acontecendo, ao vivo e colorido
sudo vulbis log --essential                      # só o que importa: quem entra, módulos, erros
sudo vulbis log --all                            # também os pacotes de rede e cada lote do mercado
sudo vulbis modules                              # quais módulos estão ligados
sudo vulbis module playerbots on                 # ou off; depois, sudo systemctl restart vulbis
sudo vulbis account create amigo                 # conta de um jogador
sudo vulbis account role amigo moderator         # player, moderator, padawan, master ou admin
sudo vulbis help
```

## Atualizar

Descompacte o pacote novo e rode `sudo ./install.sh`, sem opções. Ele para o servidor, copia os bancos, troca a versão
e liga de novo. Se a versão nova não ligar, a anterior e os bancos dela voltam.

Num servidor de antes do MariaDB, esse mesmo comando leva as contas e os jogadores para lá e compara cada valor. Os
arquivos antigos ficam em `/var/lib/vulbis/data/sqlite-before-mariadb`: apague-os depois de jogar na versão nova.

## Outro MariaDB

Para deixar os bancos em outra máquina, ou num MariaDB seu, crie nele dois bancos vazios, com
`CHARACTER SET utf8mb4 COLLATE utf8mb4_nopad_bin`, e um usuário que possa tudo nos dois. Depois escreva na configuração:

```json
"Database": {
  "Server": "10.0.0.5", "Port": 3306, "User": "vulbis", "Password": "...",
  "AccountsDatabase": "vulbis_accounts", "PlayersDatabase": "vulbis_players"
}
```

MariaDB 10.11 ou mais novo. Dois servidores nunca usam o mesmo banco de jogadores. Sem `Server`, os jogadores ficam em dois
arquivos SQLite em `data/`, o que basta para desenvolver ou experimentar o servidor.

## Backups

Um é feito todo dia por volta das 5h, conferido, e os sete últimos ficam guardados. Ele tem as contas e os jogadores. O mundo
fica de fora: se o `world.db` faltar, o servidor o faz de novo a partir de `imported/`. Para fazer um agora:

```bash
sudo systemctl start vulbis-backup.service
```

Eles ficam no mesmo disco do servidor: copie-os também para outra máquina. Para restaurar um:

```bash
sudo systemctl stop vulbis
sudo vulbis restore /var/backups/vulbis/DATA
sudo systemctl start vulbis
```
