# Simulated market

**English** · [Português (Brasil)](../pt-BR/market.md)

People who are not there sell and buy in the marketplaces, and trade kamas for ogrines in the exchange. Prices follow
supply and demand, and players trade with them as with anybody. It is an optional module: it comes with the server and
is **off** until you turn it on. It does not need the [bots](bots.md), nor they it.

## Turn it on

`sudo vulbis module simulated-market on`, then `sudo systemctl restart vulbis`. Or by hand:

In `/var/lib/vulbis/config/server_settings.json`:

```json
"ServerMods": ["simulated-market"],
"simulated-market": {
  "Enabled": true,
  "Market": { "Enabled": true },
  "Exchange": { "Enabled": true }
}
```

With the bots too: `"ServerMods": ["playerbots", "simulated-market"]`. Then `sudo systemctl restart vulbis`.

> **It uses the internet.** The first time, it reads reference prices from `hdv.mizanbot.net`, a site of the community,
> which takes some ten minutes. The marketplaces fill when it ends. After that it reads them again once a day. Nothing
> about your server is sent.

It needs memory: on the computer we tested, a server with the market used 2.5 GB.

## Turn it off

Each part has its own switch, and `"Enabled"` turns off both:

| Setting | Off |
|---|---|
| `Market.Enabled` | The simulated lots leave the marketplaces. The players' stay |
| `Exchange.Enabled` | The simulated offers leave the exchange. The players' stay |

Turn it off this way and restart **before** taking `"simulated-market"` out of `ServerMods`: out of the list, the module
does not run and cannot take its lots away.

## The village stalls

The [stalls](installation.md) of Amakna Village sell equipment far below what the simulated people pay for it, so a player
could buy there and sell in the marketplace without end. They are off in a new server: with the
market on, leave them off.

## Settings

What you leave out keeps its default.

### Marketplaces

| Setting | Default | What it does |
|---|---|---|
| `Living.Activity` | 1 | How many people sell and buy, from 0.1 to 10 |
| `Living.Volatility` | 1 | How much fashions change, from 0 to 5 |
| `Living.BirthLevel` | 0.3 | Prices when the world is born, as a part of the reference ones, from 0.05 to 2 |
| `Living.Inflation` | 1 | How strongly prices follow the kamas the characters own, from 0 (never) to 3 |
| `Living.Enabled` | true | With `false`, prices are fixed, stock never ends and the market buys the players' lots back |

### Exchange

| Setting | Default | What it does |
|---|---|---|
| `Exchange.ReferenceRate` | 1300 | Kamas per ogrine, from 20 to 1,000,000. The rate moves around it, at the level of the world's prices |
| `Exchange.Activity` | 1 | How many people trade, from 0.1 to 10 |
| `Exchange.Volatility` | 1 | How much the rate moves, from 0 to 5 |

### Reference prices

| Setting | Default | What it does |
|---|---|---|
| `PriceSync.UpdateEvery`, `PriceSync.UpdateUnit` | 1, `"day"` | How often they are read. The unit is `hour`, `day` or `month` |
| `PriceSync.Enabled` | true | With `false` they are read no more, and the last ones stay. It needs a file in `PriceExports` |

An example with several:

```json
"simulated-market": {
  "Enabled": true,
  "Living": { "Activity": 0.5, "BirthLevel": 0.5 },
  "Exchange": { "Enabled": true, "ReferenceRate": 900 }
}
```

A setting out of its limits stops the module, with the reason in `journalctl -u vulbis`.

## In the game

An administrator has `.economy status`, `.economy prices` (read the prices now) and `.economy help`.
