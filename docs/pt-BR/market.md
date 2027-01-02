# Mercado simulado

[English](../en/market.md) · **Português (Brasil)**

Pessoas simuladas vendem e compram nos mercados e trocam kamas por ogrinas na bolsa. Os preços seguem a oferta e a
procura, e os jogadores negociam com elas como com qualquer um. É um módulo opcional: vem com o servidor e fica
**desligado** até você ligar. Ele não precisa dos [bots](bots.md), nem eles dele.

## Bolsa no jogo

O Vulbis registra o saldo da bolsa por conta e por mundo. Abrir a janela não cria saldo. Um valor exibido pelo cliente só representa kamas a recuperar se houver uma operação registrada na bolsa do Vulbis. Os atalhos **Ver cotação** e **Meu banco** pertencem ao cliente e ainda podem abrir páginas externas. Consulte sua conta do Vulbis apenas nos endereços entregues pelo operador.

## Ligar

`sudo vulbis module simulated-market on` e, depois, `sudo systemctl restart vulbis`. Ou à mão:

Em `/var/lib/vulbis/config/server_settings.json`:

```json
"ServerMods": ["simulated-market"],
"simulated-market": {
  "Enabled": true,
  "Market": { "Enabled": true },
  "Exchange": { "Enabled": true }
}
```

Com os bots também: `"ServerMods": ["playerbots", "simulated-market"]`. Depois, `sudo systemctl restart vulbis`.

> **Ele usa a internet.** Na primeira vez, lê os preços de referência em `hdv.mizanbot.net`, um site da comunidade, o que
> leva uns dez minutos. Os mercados enchem quando termina. Depois, lê de novo uma vez por dia. Nada sobre o seu servidor é
> enviado.

Ele precisa de memória: no computador em que testamos, o servidor com o mercado usou 2,5 GB.

## Desligar

Cada parte tem sua chave, e `"Enabled"` desliga as duas:

| Opção | Desligada |
|---|---|
| `Market.Enabled` | Os lotes simulados saem dos mercados. Os dos jogadores ficam |
| `Exchange.Enabled` | As ofertas simuladas saem da bolsa. As dos jogadores ficam |

Desligue assim e reinicie **antes** de tirar `"simulated-market"` de `ServerMods`: fora da lista, o módulo não roda e não
consegue recolher os lotes.

## As barracas da vila

As [barracas](installation.md) da Vila de Amakna vendem equipamentos bem abaixo do que as pessoas simuladas pagam: daria para
comprar lá e vender no mercado sem parar. Num servidor novo elas vêm
desligadas: com o mercado ligado, deixe assim.

## Opções

O que você não escrever fica no padrão.

### Mercados

| Opção | Padrão | O que faz |
|---|---|---|
| `Living.Activity` | 1 | Quanta gente vende e compra, de 0,1 a 10 |
| `Living.Volatility` | 1 | Quanto as modas mudam, de 0 a 5 |
| `Living.BirthLevel` | 0.3 | Preços quando o mundo nasce, como parte dos de referência, de 0,05 a 2 |
| `Living.Inflation` | 1 | Quanto os preços seguem os kamas dos personagens, de 0 (nunca) a 3 |
| `Living.Enabled` | true | Com `false`, os preços são fixos, o estoque não acaba e o mercado recompra os lotes dos jogadores |

### Bolsa

| Opção | Padrão | O que faz |
|---|---|---|
| `Exchange.ReferenceRate` | 1300 | Kamas por ogrina, de 20 a 1.000.000. A cotação se move em torno dela, no nível de preços do mundo |
| `Exchange.Activity` | 1 | Quanta gente negocia, de 0,1 a 10 |
| `Exchange.Volatility` | 1 | Quanto a cotação oscila, de 0 a 5 |

### Preços de referência

| Opção | Padrão | O que faz |
|---|---|---|
| `PriceSync.UpdateEvery`, `PriceSync.UpdateUnit` | 1, `"day"` | De quanto em quanto tempo são lidos. A unidade é `hour`, `day` ou `month` |
| `PriceSync.Enabled` | true | Com `false`, não são mais lidos e ficam os últimos. Precisa de um arquivo em `PriceExports` |

Um exemplo com várias:

```json
"simulated-market": {
  "Enabled": true,
  "Living": { "Activity": 0.5, "BirthLevel": 0.5 },
  "Exchange": { "Enabled": true, "ReferenceRate": 900 }
}
```

Uma opção fora dos limites para o módulo, com o motivo em `journalctl -u vulbis`.

## No jogo

Um administrador tem `.economy status`, `.economy prices` (ler os preços agora) e `.economy help`.
