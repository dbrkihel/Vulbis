# Playing on a server

**English** · [Português (Brasil)](../pt-BR/playing.md)

You need three things: the address of a server, an account on it, and Dofus 3 installed on your computer, in the version
that server uses. The launcher runs on Windows.

1. Open `VulbisLauncher.exe`, type the server's address and press **Connect**.
2. The first time, choose the folder where Dofus is, the one that has `Dofus.exe`. The launcher makes its own copy of the
   game, about 12 GB. **Your installed game is only read**, and keeps working with its own launcher.
3. Type your user name and password and press **Play**. If the server takes new accounts, there is a box to create one.

You can close the window while you play: the launcher stays in the background until the last game closes, because the
game asks its questions through it.

## If something goes wrong

| The launcher says | What it means |
|---|---|
| The server did not answer | The address is wrong, the server is off, or its ports are closed |
| That game is version X, and this server needs Y | Your game is newer or older than the server. Ask whoever runs it |
| This connection is not encrypted | Whoever is on the way can read the password. Use one you use nowhere else |

There is no chat in the game when the server has no trusted certificate for it. The rest works.

## What leaves your computer

The game speaks to the server you chose. It also sends reports of its own errors to the service its maker uses for that,
as it does on an official server. The launcher does not change the game's code, so it does not stop them.

The launcher keeps the addresses, your user name and the folder you chose in `%LOCALAPPDATA%\Vulbis Launcher`. It never
stores the password.
