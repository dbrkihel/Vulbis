# Development guidelines

**English** · [Português (Brasil)](../pt-BR/guidelines.md)

What a change to Vulbis has to respect. When two rules pull in different directions, the order is: **security, then the
players' data, then correctness, then performance, then convenience.**

## 1. Security

**Nothing that comes from a client is true.** The game on the other side can be changed by whoever plays.

- The client says what it *wants*; the server decides whether it *can*. Position, range, cost, price, quantity, cooldown and
  ownership are always looked up on the server.
- The account and the character come from the session, never from a field of the message.
- Every query that touches an item, a character or a chest filters by its owner, even behind a check that already did.
- Values go into SQL as parameters. A table or column name written into it comes from a list in the code.
- Numbers from outside are checked for sign, limit and overflow (`checked`) before any arithmetic.

**Whoever has not signed in gets little.** A new port or message has a time limit, a size limit and a limit for each
address, as `ConnectionGuard` and `LoginThrottle` do. Nothing is reserved on the word of a length that has not arrived.

**Secrets stay out of sight.** Passwords are only stored through `Claves`, with a slow, salted hash. Passwords, tokens,
chat and message bodies never go to a log: use `TrafficRedaction` and `Censura`. No key, account or address goes into the
repository, not even as an example.

**Closed by default.** No account exists before the owner makes one, registration and bots start off, and the control panel
answers only its own machine. A new option that opens something starts closed, and its guide says what it exposes.

**Dependencies.** A new one needs a reason in the pull request, a licence that fits GPL-3.0 and active maintenance. The
build fails on a package with a known serious flaw.

Found a flaw? See [SECURITY.md](../../SECURITY.md). Never a public issue.

## 2. The players' data

- An operation on items or kamas is **one transaction**: everything happens or nothing does. The database is written first,
  and the memory and the messages to the players only change after it is confirmed. `TradeSettlement` is the example.
- Nothing is created or destroyed on the way: what leaves one side reaches the other, in the same transaction.
- A change to the schema only adds, runs again without harm and has a test that starts from the earlier schema.
- A failure is told, never swallowed. If the server can go on without something, use `HiddenFailures`.

## 3. Correctness

- **Say where a behaviour comes from**: the client's data, something seen in the game, a public guide. If it is a guess, write
  that it is.
- **Data before code.** If a table of the client already says it, read it. If it is a rule of ours, it goes in `content/`, by
  numeric ID.
- **The cause, not the case.** No special case for one ID when a general rule solves it.
- A fix has a test that fails without it. A test is never loosened to pass.

## 4. Performance

The reference is a small rented machine: 2 cores and 4 GB, with everybody playing at once.

- **Measure before and after**, and put both numbers in the pull request. Without a number it is not an optimisation.
- **Hot paths** are movement, combat, what is sent to everyone on a map, and what bots do on every tick. There: no database
  query inside a loop, no repeated reading of files, no needless allocation.
- The world is read once and shared. What is shared is never written to.
- A lock is held for memory only: never across a query, a send or a wait.
- One slow player delays nobody else. Nothing blocks a thread waiting for the network (`.Result`, `.Wait()`, `Thread.Sleep`).
- Everything that grows has a limit or something that removes the old: caches, queues, counters by address.
- Work that repeats on a timer costs nothing when there is nobody to do it for.

For reference, the server uses about 900 MB with the world open, and about 1.5 GB with 100 bots.

## 5. Organisation

| What | Where |
|---|---|
| A message of the game | A typed handler in `src/Vulbis.Server/Handlers`, with messages by name. Never a wire name such as `iuk` in a rule |
| A rule or calculation | A class of its own, without network or database, so that it can be tested alone |
| Reading and writing the database | `Managers` and `Database` |
| What a quest, character or place does | `content/`, by numeric ID |
| Something optional | A module in `mods/`, through `Vulbis.Contract` |

- New code and comments in English. Part of what was inherited is in Spanish: rename it when you are changing it anyway, in a
  commit of its own.
- A comment says **why**, not what. Do not leave commented code.
- The simplest thing that solves today's problem. No layer, option or interface for a use that does not exist yet.
- `FightHandler` and `EffectEngine` are too large. New rules of combat go in classes of their own beside them.

## 6. Before sending

```bash
dotnet build Vulbis.slnx
dotnet test Vulbis.slnx --filter "Needs!=ImportedData"     # without the filter, if you have the game data
python3 tools/check_repository.py
```

Some tests read the source code and refuse known mistakes, such as an item changed without its owner or a password in a
log. If one fails, read its explanation before changing anything: it tells what went wrong the last time.
