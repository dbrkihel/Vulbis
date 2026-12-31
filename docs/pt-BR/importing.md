# Dados do jogo e atualizações

[English](../en/importing.md) · **Português (Brasil)**

O servidor precisa dos dados do próprio jogo: mapas, itens, monstros, feitiços, missões. Este repositório não os tem e
nunca terá. O importador os lê do cliente que você instalou, no seu computador.

> **O que falta.** O importador ainda parte dos dados de uma versão anterior. Ele não cria a primeira pasta `imported/` do
> zero: parte desses dados não está nas tabelas do cliente, ou ainda não é lida.

## Importar uma versão nova do cliente

É preciso ter Python 3.11 ou mais novo e cerca de 2 GB livres. O cliente é apenas lido.

```bash
cd tools/importer
python -m venv .venv
.venv/bin/pip install -r requirements.txt        # no Windows: .venv\Scripts\pip
.venv/bin/python importer.py --client /caminho/do/cliente --from /caminho/de/imported --output /caminho/novo
```

Leva alguns minutos. O arquivo `changes.md`, na pasta nova, diz quantos itens, monstros, mapas e outros são novos, mudaram
ou não estão mais no cliente. Se faltar no cliente novo muito do que havia no anterior, a importação para: o jogo
provavelmente mudou a forma de uma tabela, e o importador precisa aprender a nova.

## Conferir as regras escritas à mão

```bash
.venv/bin/python check_content.py --imported /caminho/novo
```

Ele lista o que os arquivos de `content/` citam e o cliente não tem: uma missão, um personagem, um mapa.

## Colocar no servidor

Copie a pasta nova para o servidor. Depois:

```bash
sudo systemctl start vulbis-backup.service
sudo systemctl stop vulbis
sudo vulbis data /caminho/novo
sudo systemctl start vulbis
```

Contas, personagens e mercado não são tocados, e um item que o cliente deixou de ter continua com quem o possui. Se algo
nos dados novos não for entendido, nada muda. A pasta anterior fica ao lado da nova, como `imported.previous`.

## Quando o jogo é atualizado

Não atualize os dados do servidor no dia em que o jogo mudar. Cada versão do cliente também dá nomes novos a todas as
mensagens que troca com o servidor, e um cliente de uma versão que o servidor não fala não consegue entrar. A ordem é:

1. Os jogadores continuam com a versão que têm: o launcher usa a cópia dele, que o atualizador oficial não alcança.
2. As mensagens da versão nova são identificadas e viram um perfil em `src/Vulbis.Protocol*`. Isso é trabalho de
   desenvolvedor.
3. Os dados são importados, o `content/` é conferido, e o servidor e os dados são atualizados juntos.
