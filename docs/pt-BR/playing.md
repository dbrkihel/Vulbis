# Jogar em um servidor

[English](../en/playing.md) · **Português (Brasil)**

Você precisa de um computador Windows, uma cópia própria e íntegra do cliente **3.8.4.9**, do launcher Vulbis e do endereço do servidor. Peça o launcher, o endereço e, se o cadastro estiver fechado, uma conta ao operador do servidor.

1. Abra o `VulbisLauncher.exe`. Na primeira vez ele pede as configurações: digite o endereço do servidor e aperte
   **Conectar**. Se quem cuida do servidor lhe deu um launcher que já o conhece, não há nada para digitar.
2. O launcher encontra o jogo sozinho; se não encontrar, escolha nas configurações a pasta que contém o executável principal do jogo. Aperte
   **Preparar o jogo**: ele faz uma cópia só para ele, de cerca de 12 GB, e confere cada arquivo. **O seu jogo instalado
   é apenas lido** e continua funcionando com o launcher dele.
3. Digite usuário e senha e aperte **Jogar**. Se o servidor aceitar contas novas, aparece uma caixa para criar uma.

Dali em diante a janela mostra só a sua conta e o botão de jogar. O servidor, a pasta do jogo e o idioma ficam nas
configurações, na engrenagem.

Você pode fechar a janela enquanto joga: o launcher continua em segundo plano até o último jogo fechar, porque é por ele
que o jogo faz suas perguntas ao servidor.

## Se algo der errado

| O launcher diz | O que significa |
|---|---|
| O servidor não respondeu | O endereço está errado, o servidor está desligado ou as portas dele estão fechadas |
| Esse jogo é da versão X, e este servidor precisa da Y | Seu jogo é mais novo ou mais antigo que o servidor. Veja [A versão do jogo](client.md) |
| Há arquivos que não são os originais | Um arquivo do jogo foi alterado ou está danificado. Repare o jogo com o launcher dele e prepare de novo |
| Esta conexão não é criptografada | Quem estiver no caminho pode ler a senha. Use uma que você não usa em mais nenhum lugar |

O jogo fica sem chat quando o servidor não tem um certificado confiável para ele. O resto funciona.

## O que sai do seu computador

O jogo fala com o servidor que você escolheu. Ele também envia relatórios dos próprios erros ao serviço que o fabricante
usa para isso, como faz num servidor oficial. O launcher não altera o código do jogo, então não impede esse envio.

O launcher guarda os endereços, o seu usuário e a pasta escolhida em `%LOCALAPPDATA%\Vulbis Launcher`. Ele nunca guarda a
senha.
