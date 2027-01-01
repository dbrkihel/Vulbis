# Playing on a server

**English** · [Português (Brasil)](../pt-BR/playing.md)

You need a Windows computer, your own intact copy of client version **3.8.4.9**, the Vulbis launcher and a server address. Ask the server operator for the launcher, the address and, if registration is closed, an account.

1. Open `VulbisLauncher.exe`. The first time it asks for the settings: type the server's address and press **Connect**.
   If whoever runs the server gave you a launcher that already knows it, there is nothing to type.
2. The launcher finds the game by itself; if it does not, select the folder containing the main game executable in the settings. Press
   **Prepare the game**: it makes its own copy, about 12 GB, and checks every file of it. **Your installed game is only
   read**, and keeps working with its own launcher.
3. Type your user name and password and press **Play**. If the server takes new accounts, there is a box to create one.

From then on the window only shows your account and the button to play. The server, the game's folder and the language are
in the settings, behind the gear.

You can close the window while you play: the launcher stays in the background until the last game closes, because the
game asks its questions through it.

## If something goes wrong

| The launcher says | What it means |
|---|---|
| The server did not answer | The address is wrong, the server is off, or its ports are closed |
| That game is version X, and this server needs Y | Your game is newer or older than the server. See [The version of the game](client.md) |
| Some files are not the original | A file of the game was changed or is damaged. Repair the game with its own launcher and prepare it again |
| This connection is not encrypted | Whoever is on the way can read the password. Use one you use nowhere else |

There is no chat in the game when the server has no trusted certificate for it. The rest works.

## What leaves your computer

The game speaks to the server you chose. It also sends reports of its own errors to the service its maker uses for that,
as it does on an official server. The launcher does not change the game's code, so it does not stop them.

The launcher keeps the addresses, your user name and the folder you chose in `%LOCALAPPDATA%\Vulbis Launcher`. It never
stores the password.
