# Instalação no Linux

[English](../en/installation.md) · **Português (Brasil)**

O Vulbis roda como um serviço do systemd, sem contêiner e sem precisar instalar o .NET. Ele é testado no Debian 13, em
máquinas Intel e AMD de 64 bits.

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
| 8888 | API HTTP | Sim, ou atrás de HTTPS, como abaixo |
| 15881 | Um launcher na mesma máquina | Não: ela nunca sai da máquina |

## HTTPS para a API

Os jogadores enviam a senha para a API, e a porta 8888 é HTTP sem proteção. Na internet, coloque na frente dela um
proxy reverso com certificado e informe o endereço dele:

```bash
sudo ./install.sh --address jogar.example.org --api-url https://jogar.example.org
```

Com um endereço `https://`, a porta 8888 fica fechada para a rede. O proxy precisa rodar na mesma máquina, encaminhar
para `127.0.0.1:8888` e preencher `X-Forwarded-For`. Num servidor já instalado, mude `PublicApiUrl` na configuração.

## Certificado do chat

O jogo só abre o chat com um certificado assinado por uma autoridade conhecida, para o nome usado em `--address`. Sem
ele, os jogadores têm tudo menos o chat. Com um do Let's Encrypt, copie-o para onde o serviço consegue ler, e repita a
cada renovação:

```bash
sudo install -o vulbis -g vulbis -m 0640 /etc/letsencrypt/live/jogar.example.org/{fullchain,privkey}.pem /var/lib/vulbis/config/
```

Depois acrescente à configuração e reinicie:

```json
"ChatCertificate": "/var/lib/vulbis/config/fullchain.pem",
"ChatCertificateKey": "/var/lib/vulbis/config/privkey.pem"
```

## Contas

O dono as cria, com o comando acima. Para deixar qualquer pessoa criar a sua pelo launcher, use `"OpenRegistration":
true`.

## Onde fica cada coisa

| Caminho | O que guarda |
|---|---|
| `/opt/vulbis/current` | A versão em uso |
| `/var/lib/vulbis/config/server_settings.json` | Configuração |
| `/var/lib/vulbis/data` | Contas, personagens e o mundo |
| `/var/lib/vulbis/imported` | Dados gerados a partir de um cliente |
| `/var/lib/vulbis/mods` | Módulos opcionais, como os [bots](bots.md) |
| `/var/backups/vulbis` | Backups |

Depois de mudar uma configuração: `sudo systemctl restart vulbis`.

## No dia a dia

```bash
systemctl status vulbis                          # está ligado?
journalctl -u vulbis -f                          # as mensagens dele
sudo vulbis account create amigo                 # conta de um jogador
sudo vulbis account role amigo moderator         # player, moderator, padawan, master ou admin
sudo vulbis help
```

## Atualizar

Descompacte o pacote novo e rode `sudo ./install.sh`, sem opções. Ele para o servidor, copia os bancos, troca a versão
e liga de novo. Se a versão nova não ligar, a anterior e os bancos dela voltam.

## Backups

Um é feito todo dia por volta das 5h, conferido, e os sete últimos ficam guardados. Para fazer um agora:

```bash
sudo systemctl start vulbis-backup.service
```

Eles ficam no mesmo disco do servidor: copie-os também para outra máquina. Para restaurar um:

```bash
sudo systemctl stop vulbis
sudo rm -f /var/lib/vulbis/data/{auth,world}.db-{wal,shm}
sudo install -o vulbis -g vulbis -m 0640 /var/backups/vulbis/DATA/{auth,world}.db /var/lib/vulbis/data/
sudo systemctl start vulbis
```
