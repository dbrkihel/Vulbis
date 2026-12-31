# Contributing

**English** · [Português (Brasil)](CONTRIBUTING.pt-BR.md)

You can help without writing code: a well-described problem is worth as much as a fix. Write in English or Brazilian
Portuguese. By taking part you agree to the [Code of Conduct](CODE_OF_CONDUCT.md).

| I want to… | Go to |
|---|---|
| Say that something is broken | [New issue](https://github.com/dbrkihel/Vulbis/issues/new/choose) → **Bug report** |
| Say that a quest, spell or fight is not as in the game | [New issue](https://github.com/dbrkihel/Vulbis/issues/new/choose) → **Game behaviour** |
| Suggest something | [New issue](https://github.com/dbrkihel/Vulbis/issues/new/choose) → **Suggestion** |
| Report a **security** flaw | [SECURITY.md](SECURITY.md). **Never an issue** |
| Send a change | [Below](#sending-a-change) |

## Never submit
- The game client, or images, sounds, texts and data taken from it.
- Network captures, accounts, passwords, keys or anyone's personal data. Look at your screenshots too.
- Code copied from a project whose licence does not allow it.

## Opening an issue
1. Search the open **and closed** ones. If yours is there, add what is new to it.
2. One problem per issue. Two problems, two issues.
3. Say what you did, what happened and what you expected, step by step. "It does not work" cannot be fixed.
4. Give the numeric IDs if you know them: map, quest, character, item, spell.

What happens next is on the label:

| Label | Means |
|---|---|
| `needs information` | Nobody could repeat it. Without an answer in 30 days it is closed, and can be opened again |
| `confirmed` | Somebody repeated it. It can be worked on |
| `good first issue` | Small and well described: good to start with |

## Sending a change

**A small fix** can come directly. **For anything large, open an issue first** and agree on the way: nobody likes to
refuse finished work.

1. Press **Fork** at the top of the [project's page](https://github.com/dbrkihel/Vulbis), and download your copy:
   ```bash
   git clone https://github.com/YOUR-NAME/Vulbis.git
   cd Vulbis
   git config core.hooksPath tools/hooks
   ```
2. Create a branch with a name that says what it is: `git switch -c fix-bank-stack`
3. Make the change, as the [guidelines](docs/en/guidelines.md) say. [Building and testing](docs/en/building.md) has the
   commands.
4. Record and send it:
   ```bash
   git commit -am "Bank: a full stack no longer loses items"
   git push -u origin fix-bank-stack
   ```
5. GitHub shows a **Compare & pull request** button. Press it and fill in the form. Write `Fixes #12` to close issue 12
   with it. Not finished? Choose **Create draft pull request**.

### What is looked at
1. **The automatic checks are green.** If one fails, open it: the last lines say why.
2. **It is about one subject**, small enough to be read in one sitting.
3. **Security and the players' data.** Anything on accounts, items, kamas or the network is read more slowly.
4. **There is proof.** A fix has a test that failed before it. An optimisation has numbers from before and after.
5. **It says where the game's behaviour comes from.** If you do not know, say so.
6. **The guides follow**, in both languages, if something changed for whoever plays or runs a server. If you only write one
   of the languages, say so and somebody will help.

Send corrections as new commits in the same branch. When accepted, it all becomes one commit with the pull request's title,
so make it say what changed: `Area: what is different now`.

## AI tools
They are welcome. You are the author of what you submit: understand it, test it, and name the tools you used.

## Licence
What you send is under the project's licence, [GPL-3.0](LICENSE).
