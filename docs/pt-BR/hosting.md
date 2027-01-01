# Hospedagem

[English](../en/hosting.md) · **Português (Brasil)**

Do zero até um servidor que seus amigos alcançam pelo nome. A [Instalação](installation.md) explica cada comando com mais
detalhe.

## Ainda não alugou um servidor? Jogue de casa

A maioria das conexões de casa não consegue receber visitas, mas uma rede privada contorna isso sem abrir porta nenhuma.

**Dá para alcançar a sua casa?** Compare o endereço que o roteador mostra como *WAN* ou *Internet* com o que aparece em uma
página do tipo "qual é o meu IP". Se forem diferentes, ou se o do roteador começar com `100.64` até `100.127`, `10.` ou
`192.168.`, o seu provedor divide um endereço entre muitas casas (CGNAT). Abrir portas no roteador não vai adiantar.

**Rede privada.** Com um programa como o Tailscale ou o ZeroTier, os computadores dos amigos e o servidor se enxergam como
se estivessem na mesma casa, e tudo entre eles é criptografado:

1. Instale-o na máquina Linux e no computador de cada amigo, na mesma rede. Convide só quem você confia.
2. Instale o Vulbis com o endereço que essa rede deu ao servidor: `sudo ./install.sh --address 100.101.102.103`
3. Os amigos digitam esse endereço no launcher. Ele avisa que a conexão não é criptografada, porque não tem como ver que a
   rede em volta dela é.

**Com um domínio e o certificado dele, o chat também funciona.** Um certificado vale para um nome, não para um lugar. No DNS
do seu domínio, crie um registro `A` chamado `play` com esse endereço privado e rode
`sudo ./https.sh play.example.org --certificate fullchain.pem --key privkey.pem`. Quando alugar um servidor, troque o
registro para o endereço dele: ninguém precisa mudar nada no launcher.

Se a sua casa tiver um endereço só dela, você pode abrir as portas no roteador. O seu endereço fica conhecido por todos os
jogadores e muda de tempos em tempos.

## 1. O servidor

- Intel ou AMD de 64 bits, com Debian 13 ou outro Linux recente com systemd
- 4 GB de memória. O servidor usa cerca de 900 MB, ou 1,5 GB com 100 bots, e mais que isso enquanto inicia
- 20 GB de disco
- Perto dos seus jogadores: a distância é o que eles mais sentem em um combate

## 2. O domínio

Crie um registro `A`, como `play.example.org`, com o endereço do servidor. Crie um `AAAA` só se o servidor realmente
responder em IPv6. Se o seu DNS oferecer passar o tráfego pela rede dele, desligue isso para esse nome: ela só entende
páginas da web, não as portas do jogo.

## 3. Feche as portas

Antes de instalar, entre por SSH com uma chave e desligue o acesso por senha. Depois deixe aberto só o que é usado:

```bash
sudo apt install ufw unattended-upgrades
sudo ufw allow OpenSSH
sudo ufw allow 80,443,5555,5556,6337/tcp
sudo ufw enable
```

Alguns provedores têm um firewall próprio no site deles: abra as mesmas portas lá.

## 4. O Vulbis

```bash
tar -xzf vulbis-linux-x64.tar.gz && cd vulbis
sudo ./install.sh --address play.example.org
sudo cp -r /caminho/de/imported/. /var/lib/vulbis/imported/
sudo chown -R vulbis: /var/lib/vulbis/imported
sudo systemctl start vulbis
sudo ./https.sh play.example.org --email voce@example.org
sudo vulbis account create seunome --admin
```

**Está vindo de outra máquina?** Antes do primeiro início, coloque o último backup dela no lugar, como em
[Backups](installation.md#backups). Contas, personagens e mercado vêm junto.

## 5. Confira de fora

De outro computador, não do servidor:

```bash
curl --fail --silent --show-error -H 'Content-Type: application/json' \
  --data '{}' https://play.example.org/api/estado
curl -m 5 http://play.example.org:8888/                   # tem que falhar
```

Depois abra o launcher com o domínio e jogue.

## 6. Cuide bem dele

- Copie `/var/backups/vulbis` para outra máquina toda semana. Um backup no mesmo disco vai embora com ele.
- Olhe de vez em quando o `systemctl status vulbis` e o espaço livre no disco.
- Atualize quando houver correção de segurança. O instalador desfaz uma atualização que não inicia.
