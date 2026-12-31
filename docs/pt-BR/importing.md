# Dados do jogo

[English](../en/importing.md) · **Português (Brasil)**

O servidor precisa dos dados do próprio jogo: mapas, itens, monstros, feitiços, missões. Este repositório não os tem e
nunca terá. O importador os lê do cliente que você instalou, no seu computador.

## De onde vem cada coisa

| O quê | De onde vem | Quem muda |
|---|---|---|
| Itens, monstros, feitiços, missões, mapas e mais de 40 catálogos | Do cliente, lidos de novo a cada importação | O importador |
| Que personagem diz o quê, o que um passo de missão pede, o que algumas lojas vendem, correções | De `content/`, as **regras escritas à mão** | Qualquer pessoa, em um pull request |
| Onde fica a maioria dos personagens, dos recursos e das lutas de masmorra, e a aparência dos equipamentos | De regras que partem dos mapas, dos desenhos e das missões do cliente | As regras do importador |

As regras de `content/` usam só números: "na missão 1915, passo 3, fale com o personagem 4100". Elas nunca citam o jogo e
por isso podem ser públicas. A importação não as escreve; só confere se o que elas citam ainda existe.

Basta um cliente: nada é copiado de uma pasta anterior. O que as regras calculam fica perto do jogo original, mas não é
idêntico. Faltam alguns personagens que só enfeitam um mapa, e uma passagem pode deixar você a alguns passos da porta. Para
corrigir um caso, escreva-o em `content/`, que tem prioridade sobre as regras.

## Importar

É preciso ter Python 3.11 ou mais novo e cerca de 2 GB livres. O cliente é apenas lido.

```bash
cd tools/importer
python -m venv .venv
.venv/bin/pip install -r requirements.txt        # no Windows: .venv\Scripts\pip
.venv/bin/python importer.py --client /caminho/do/cliente --output /caminho/novo
```

Leva alguns minutos e só aceita a [versão para a qual o Vulbis é feito](client.md). Para importar de novo, acrescente
`--from /caminho/de/imported` com a pasta em uso: o arquivo `changes.md`, na pasta nova, diz então quantos itens, monstros,
mapas e outros são novos, mudaram ou sumiram. Se faltar muito do que havia na pasta, a importação para: o jogo provavelmente
mudou a forma de uma tabela, e o importador precisa aprender a nova.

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
