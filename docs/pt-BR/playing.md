# Jogar em um servidor

[English](../en/playing.md) · **Português (Brasil)**

Você precisa de três coisas: o endereço de um servidor, uma conta nele e o Dofus 3 instalado no computador, na versão que
esse servidor usa. O launcher roda no Windows.

1. Abra o `VulbisLauncher.exe`, digite o endereço do servidor e aperte **Conectar**.
2. Na primeira vez, escolha a pasta onde o Dofus está, a que tem o `Dofus.exe`. O launcher faz uma cópia do jogo só para
   ele, de cerca de 12 GB. **O seu jogo instalado é apenas lido** e continua funcionando com o launcher dele.
3. Digite usuário e senha e aperte **Jogar**. Se o servidor aceitar contas novas, aparece uma caixa para criar uma.

Você pode fechar a janela enquanto joga: o launcher continua em segundo plano até o último jogo fechar, porque é por ele
que o jogo faz suas perguntas ao servidor.

## Se algo der errado

| O launcher diz | O que significa |
|---|---|
| O servidor não respondeu | O endereço está errado, o servidor está desligado ou as portas dele estão fechadas |
| Esse jogo é da versão X, e este servidor precisa da Y | Seu jogo é mais novo ou mais antigo que o servidor. Fale com quem cuida dele |
| Esta conexão não é criptografada | Quem estiver no caminho pode ler a senha. Use uma que você não usa em mais nenhum lugar |

O jogo fica sem chat quando o servidor não tem um certificado confiável para ele. O resto funciona.

## O que sai do seu computador

O jogo fala com o servidor que você escolheu. Ele também envia relatórios dos próprios erros ao serviço que o fabricante
usa para isso, como faz num servidor oficial. O launcher não altera o código do jogo, então não impede esse envio.

O launcher guarda os endereços, o seu usuário e a pasta escolhida em `%LOCALAPPDATA%\Vulbis Launcher`. Ele nunca guarda a
senha.
