# Bots

[English](../en/bots.md) · **Português (Brasil)**

Bots são personagens que o próprio servidor joga: fazem missões, coletam, fabricam, lutam e entram nos grupos dos
jogadores. São um módulo opcional. Ele vem com o servidor e fica **desligado** até você ligar.

## Convites e pausas

Bots aceitam convites de personagens até quatro níveis abaixo deles. Se você estiver no nível 3, um bot de nível 7 pode aceitar e um de nível 8 já fica fora da faixa. Um bot também pode ficar parado entre atividades, enquanto espera a próxima ação ou durante uma luta. Ao relatar uma demora, anote o mapa e quanto tempo o personagem ficou parado.

## Ligar

`sudo vulbis module playerbots on` e, depois, `sudo systemctl restart vulbis`. Ou à mão:

Em `/var/lib/vulbis/config/server_settings.json`:

```json
"ServerMods": ["playerbots"],
"playerbots": {
  "Enabled": true,
  "Population": 100,
  "QuietPopulation": 30
}
```

Depois, `sudo systemctl restart vulbis`. O que você não escrever fica no padrão.

Comece com poucos. No computador em que testamos, o servidor usou cerca de 850 MB sem bots e 1,5 GB no primeiro minuto com
100. Quantos o seu aguenta, só medindo nele.

## Desligar

Coloque `"Enabled": false`, ou tire `"playerbots"` de `ServerMods`, e reinicie. Nenhum bot entra mais. Os personagens deles
continuam salvos com o que possuem, e voltam se você ligar de novo.

Para não ficar nenhum vestígio, faça um [backup](installation.md) antes de ligar pela primeira vez.

## Opções

### Quantos

| Opção | Padrão | O que faz |
|---|---|---|
| `Population` | 700 | O máximo de bots no mundo ao mesmo tempo, de 1 a 10.000 |
| `QuietPopulation` | 0 | Quantos na hora mais vazia. 0: a mesma quantidade a qualquer hora |
| `Roster` | 0 | Quantos personagens se revezam. 0: uma vez e meia `Population` quando a hora conta; senão, a mesma quantidade |
| `SpawnIntervalMilliseconds` | 500 | Tempo entre a entrada de um bot e a do próximo |

### Quem são

| Opção | Padrão | O que faz |
|---|---|---|
| `InitialMinimumLevel` | 1 | Menor nível com que um bot é criado |
| `InitialMaximumLevel` | 200 | Maior nível com que um bot é criado |
| `SpawnInAstrub` | true | Os criados acima do nível 1 começam em volta de Astrub. O nível 1 sempre começa em Incarnam |
| `EnableStarterEquipment` | true | Um conjunto de equipamentos por bot, que ele nunca vende |

### O que fazem

| Opção | Padrão | O que faz |
|---|---|---|
| `EnableQuests` | true | Missões |
| `EnableWorldTravel` | true | Exploração do mundo |
| `EnableGathering` | true | Coleta |
| `EnableCrafting` | true | Profissões e fabricação |
| `EnableSmithmagic` | true | Forjamagia |
| `EnableEconomy` | false | Compra e venda no mercado. Coloca kamas em circulação |
| `EnableExpeditions` | true | Grupos de bots para calabouços e chefes |
| `EnableAlmanax` | true | Oferendas diárias do Almanax |
| `EnableTreasureHunts` | true | Caças ao tesouro diárias |
| `EnableBreeding` | true | Criação de montarias |
| `EnableGuilds` | true | Guildas |
| `EnableDuels` | true | Duelos entre bots |
| `EnableKoliseum` | true | Coliseu |
| `EnableChat` | false | Conversa no chat |
| `SocialCooldownMinutes` | 15 | Minutos entre uma iniciativa social e a próxima |

### Jogando com pessoas

| Opção | Padrão | O que faz |
|---|---|---|
| `EnableDungeonReserve` | true | Manter alguns bots livres para entrar no grupo de um jogador que procura |
| `DungeonReservePercent` | 20 | Quantos deles, em % |
| `DungeonResponseSeconds` | 10 | Segundos em que tentam completar o grupo |
| `FollowChallenges` | true | Os companheiros jogam pelos desafios do combate |

### Mercado

| Opção | Padrão | O que faz |
|---|---|---|
| `MarketBudgetPercent` | 25 | Parte dos próprios kamas que um bot pode gastar em uma visita, em % |
| `MaxSalesPerVisit` | 3 | Lotes colocados à venda em uma visita |
| `MarketVisitMinutes` | 30 | Minutos entre visitas |
| `MarketActionsPerMinute` | 90 | Ações por minuto, de todos os bots juntos |

### Carga no computador

| Opção | Padrão | O que faz |
|---|---|---|
| `DecisionsPerSecond` | 24 | Decisões por segundo, de todos os bots juntos |
| `ConcurrentActivities` | 32 | Bots fazendo algo ao mesmo tempo |
| `AutonomousFights` | 16 | Bots em combate por conta própria ao mesmo tempo |
| `MinimumThinkMilliseconds` | 5000 | Pausa entre decisões perto de um jogador |
| `DistantThinkMilliseconds` | 30000 | Pausa entre decisões longe de todos os jogadores |
| `KeepDiary` | false | Escrever o que cada bot decide, e por quê, em `logs/playerbots_diary.log` |

### Só escritas à mão

`TimeZone` (padrão `"America/Sao_Paulo"`) é o fuso horário cuja noite é a hora mais cheia, quando `QuietPopulation` não é 0.

`LevelTiers` toma o lugar dos dois níveis iniciais. Cada parte tem uma fração dos bots, os níveis com que são criados e, se
você quiser, as economias do nível mais alto dela:

```json
"LevelTiers": [
  { "Share": 3, "Minimum": 1, "Maximum": 1 },
  { "Share": 1, "Minimum": 60, "Maximum": 130 },
  { "Share": 1, "Minimum": 170, "Maximum": 200, "Kamas": 1500000 }
]
```

Aqui, de cada 5 bots, 3 começam no nível 1, um entre 60 e 130 e um entre 170 e 200. O nível só vale na criação do
personagem: um bot que já existe mantém o dele.
