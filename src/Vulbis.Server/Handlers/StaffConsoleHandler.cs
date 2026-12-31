using Vulbis.Launcher;
using Vulbis.Protocol.Game;
using Vulbis.Server.Network;

namespace Vulbis.Server.Handlers;

internal sealed class StaffConsoleHandler(Func<long, int> accountRole)
{
    internal static StaffConsoleHandler Live { get; } = new(DatabaseManager.GetAccountRole);

    internal async Task HandleAsync(GameSession owner, ConsoleCommand command, int uid)
    {
        string line = command.Content.Trim();
        string language = owner.State.Language;
        bool success = false;
        string text;
        if (!Roles.AlMenos(accountRole(owner.AccountId), Roles.Moderador))
            text = CommandTexts.Get(language, "console.denied");
        else if (line.Length == 0 || line.Equals("help", StringComparison.OrdinalIgnoreCase))
        {
            text = HelpText(language);
            success = true;
        }
        else
        {
            var result = await CommandHandler.ExecuteAsync(owner, "." + line);
            success = result == CommandHandler.CommandResult.Handled;
            text = result switch
            {
                CommandHandler.CommandResult.Unknown => CommandTexts.Get(language, "console.unknown", line),
                CommandHandler.CommandResult.Rejected => CommandTexts.Get(language, "console.denied"),
                _ => CommandTexts.Get(language, "console.done", line),
            };
        }

        // Only completion releases the pending command in the client's console.
        await owner.SendAsync(new ConsoleMessage(text));
        await owner.SendAsync(new ConsoleEnd(success), uid);
    }

    internal static string HelpText(string language)
        => CommandTexts.Get(language, "commands.console_header") + "\n"
           + string.Join("\n", CommandHandler.CommandGroups(language)
               .Select(group => CommandHandler.FormatCommandGroup(group, withDots: false)));
}
