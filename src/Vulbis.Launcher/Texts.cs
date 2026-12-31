using System.Globalization;

namespace Vulbis.Launcher;

/// <summary>What the launcher says, in English and in Brazilian Portuguese.</summary>
public abstract class Texts
{
    public static Texts For(string language)
        => (language.Length > 0 ? language : CultureInfo.CurrentUICulture.TwoLetterISOLanguageName) == "pt" ? new Portuguese() : new English();

    /// <summary>The language the game opens in.</summary>
    public abstract string GameLanguage { get; }
    public abstract string Server { get; }
    public abstract string ServerHint { get; }
    public abstract string Connect { get; }
    public abstract string Searching { get; }
    public abstract string BadAddress { get; }
    public abstract string NoAnswer { get; }
    public abstract string Offline { get; }
    public abstract string Exposed { get; }
    public abstract string Game { get; }
    public abstract string ChooseClient { get; }
    public abstract string NotAClient { get; }
    public abstract string CopyExplained { get; }
    public abstract string Account { get; }
    public abstract string Login { get; }
    public abstract string Password { get; }
    public abstract string NewAccount { get; }
    public abstract string Play { get; }
    public abstract string Opening { get; }
    public abstract string Opened { get; }
    public abstract string GameNotOpened { get; }
    public abstract string SessionOver { get; }
    public abstract string Welcome { get; }
    public abstract string Settings { get; }
    public abstract string OpenSettings { get; }
    public abstract string Back { get; }
    public abstract string Language { get; }
    public abstract string NoServer { get; }
    public abstract string TryAgain { get; }
    public abstract string GameFound { get; }
    public abstract string Prepare { get; }

    public abstract string ServerFound(string name);
    /// <summary>The server is for another version of the game than this launcher.</summary>
    public abstract string OtherVersion(string server, string launcher);
    public abstract string NoGame(string version);
    public abstract string Damaged(string part);
    public abstract string ClientReady(string version);
    public abstract string WrongVersion(string found, string wanted);
    public abstract string CopyFailed(string why);

    /// <summary>The sentence for a refusal of the server, which sends either a code or a sentence in English.</summary>
    public abstract string Reason(string code);

    private sealed class English : Texts
    {
        public override string GameLanguage => "en";
        public override string Server => "Server";
        public override string ServerHint => "play.example.org";
        public override string Connect => "Connect";
        public override string Searching => "Looking for the server…";
        public override string BadAddress => "This is not a server address. Example: play.example.org";
        public override string NoAnswer => "The server did not answer. Check the address, or try again in a while.";
        public override string Offline => "The server answered, but it is not open yet.";
        public override string Exposed => "This connection is not encrypted: do not use a password you use elsewhere.";
        public override string Game => "Game";
        public override string ChooseClient => "Choose the Dofus folder…";
        public override string NotAClient => "There is no Dofus 3 in that folder. Choose the one that has Dofus.exe.";
        public override string CopyExplained => "The launcher makes its own copy of the game. Yours is not changed.";
        public override string Account => "Account";
        public override string Login => "User name";
        public override string Password => "Password";
        public override string NewAccount => "Create this account";
        public override string Play => "Play";
        public override string Opening => "Opening the game…";
        public override string Opened => "The game is open.";
        public override string GameNotOpened => "The game did not open.";
        public override string SessionOver => "Your session is over. Sign in again.";
        public override string Welcome => "Welcome";
        public override string Settings => "Settings";
        public override string OpenSettings => "Open settings";
        public override string Back => "Back";
        public override string Language => "Language";
        public override string NoServer => "Tell the launcher which server you play on.";
        public override string TryAgain => "Try again";
        public override string GameFound => "Dofus was found on this computer.";
        public override string Prepare => "Prepare the game";
        public override string ServerFound(string name) => $"{(name.Length > 0 ? name : "Server")} is online.";
        public override string OtherVersion(string server, string launcher) => $"That server uses version {server} of the game, and this launcher is for {launcher}. Ask whoever runs it for the right launcher.";
        public override string NoGame(string version) => $"Dofus {version} was not found on this computer. Choose where it is in the settings.";
        public override string Damaged(string part) => $"That copy of the game is incomplete or was changed: {part}. Repair it or use another one.";
        public override string ClientReady(string version) => $"Version {version}, ready.";
        public override string WrongVersion(string found, string wanted) => $"That game is version {found}, and Vulbis uses {wanted}.";
        public override string CopyFailed(string why) => $"The game could not be copied: {why}";
        public override string Reason(string code) => code switch
        {
            "sesion-caducada" => SessionOver,
            "cuenta-ya-abierta" => "This account already has a game open.",
            "tope-de-clientes" => "There are too many games open from here.",
            "registro-cerrado" => "This server does not take new accounts. Ask whoever runs it.",
            "" => "The server refused.",
            _ => code,
        };
    }

    private sealed class Portuguese : Texts
    {
        public override string GameLanguage => "pt";
        public override string Server => "Servidor";
        public override string ServerHint => "jogar.example.org";
        public override string Connect => "Conectar";
        public override string Searching => "Procurando o servidor…";
        public override string BadAddress => "Isto não é um endereço de servidor. Exemplo: jogar.example.org";
        public override string NoAnswer => "O servidor não respondeu. Confira o endereço ou tente de novo daqui a pouco.";
        public override string Offline => "O servidor respondeu, mas ainda não está aberto.";
        public override string Exposed => "Esta conexão não é criptografada: não use uma senha que você usa em outro lugar.";
        public override string Game => "Jogo";
        public override string ChooseClient => "Escolher a pasta do Dofus…";
        public override string NotAClient => "Não há um Dofus 3 nessa pasta. Escolha a que tem o Dofus.exe.";
        public override string CopyExplained => "O launcher faz uma cópia do jogo só para ele. O seu não é alterado.";
        public override string Account => "Conta";
        public override string Login => "Usuário";
        public override string Password => "Senha";
        public override string NewAccount => "Criar esta conta";
        public override string Play => "Jogar";
        public override string Opening => "Abrindo o jogo…";
        public override string Opened => "O jogo está aberto.";
        public override string GameNotOpened => "O jogo não abriu.";
        public override string SessionOver => "Sua sessão terminou. Entre de novo.";
        public override string Welcome => "Boas-vindas";
        public override string Settings => "Configurações";
        public override string OpenSettings => "Abrir as configurações";
        public override string Back => "Voltar";
        public override string Language => "Idioma";
        public override string NoServer => "Diga ao launcher em qual servidor você joga.";
        public override string TryAgain => "Tentar de novo";
        public override string GameFound => "O Dofus foi encontrado neste computador.";
        public override string Prepare => "Preparar o jogo";
        public override string ServerFound(string name) => $"{(name.Length > 0 ? name : "Servidor")} no ar.";
        public override string OtherVersion(string server, string launcher) => $"Esse servidor usa a versão {server} do jogo, e este launcher é para a {launcher}. Peça o launcher certo a quem cuida dele.";
        public override string NoGame(string version) => $"O Dofus {version} não foi encontrado neste computador. Escolha onde ele está nas configurações.";
        public override string Damaged(string part) => $"Essa cópia do jogo está incompleta ou foi alterada: {part}. Repare-a ou use outra.";
        public override string ClientReady(string version) => $"Versão {version}, pronta.";
        public override string WrongVersion(string found, string wanted) => $"Esse jogo é da versão {found}, e o Vulbis usa a {wanted}.";
        public override string CopyFailed(string why) => $"Não foi possível copiar o jogo: {why}";
        public override string Reason(string code) => code switch
        {
            "sesion-caducada" => SessionOver,
            "cuenta-ya-abierta" => "Esta conta já está com o jogo aberto.",
            "tope-de-clientes" => "Há jogos demais abertos a partir daqui.",
            "registro-cerrado" => "Este servidor não aceita contas novas. Fale com quem cuida dele.",
            "Wrong username or password." => "Usuário ou senha incorretos.",
            "Please enter a username and a password." => "Digite o usuário e a senha.",
            "That username is already registered." => "Esse usuário já existe.",
            "" => "O servidor recusou.",
            _ => code,
        };
    }
}
