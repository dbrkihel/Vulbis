# Dados do jogo

[English](../en/importing.md) · **Português (Brasil)**

O servidor precisa dos dados do próprio jogo: mapas, itens, monstros, feitiços, missões. Este repositório não os tem e
nunca terá. O importador os lê do cliente que você instalou, no seu computador.

## De onde vem cada coisa

| O quê | De onde vem | Quem muda |
|---|---|---|
| Itens, monstros, feitiços, missões, mapas e mais de 40 catálogos | Do cliente, lidos de novo a cada importação | O importador |
| Que personagem diz o quê, onde ele fica, o que um passo de missão pede, correções | De `content/`, as **regras escritas à mão** | Qualquer pessoa, em um pull request |
| Onde estão alguns personagens, lojas e recursos, e a aparência de alguns equipamentos | De anotações feitas com o jogo aberto. Nenhum arquivo do cliente as tem | Ainda dentro de `imported/`, veja abaixo |

As regras de `content/` usam só números: "na missão 1915, passo 3, fale com o personagem 4100". Elas nunca citam o jogo e
por isso podem ser públicas. A importação não as escreve; só confere se o que elas citam ainda existe.

> **O que falta.** O importador ainda parte de uma pasta `imported/` anterior, por causa da terceira linha: cerca de 25
> arquivos que não estão em cliente nenhum. Todo o resto ele lê de novo, e esses ele copia como estão. Ainda não dá para
> criar a primeira pasta do zero.

## Importar

É preciso ter Python 3.11 ou mais novo e cerca de 2 GB livres. O cliente é apenas lido.

```bash
cd tools/importer
python -m venv .venv
.venv/bin/pip install -r requirements.txt        # no Windows: .venv\Scripts\pip
.venv/bin/python importer.py --client /caminho/do/cliente --from /caminho/de/imported --output /caminho/novo
```

Leva alguns minutos. O arquivo `changes.md`, na pasta nova, diz quantos itens, monstros, mapas e outros são novos, mudaram
ou não estão mais no cliente. Ele só aceita a [versão para a qual o Vulbis é feito](client.md). Se faltar no cliente novo muito do que havia no anterior, a importação para: o jogo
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

Nada muda no servidor: ele fica [na versão dele](client.md), e os jogadores também.
