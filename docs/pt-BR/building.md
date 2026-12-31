# Compilar e testar

[English](../en/building.md) · **Português (Brasil)**

## O que é preciso

- [SDK do .NET 10](https://dotnet.microsoft.com/download/dotnet/10.0)
- Python 3, para a verificação do repositório
- 8 GB de memória

## Compilar

```bash
dotnet build Vulbis.slnx
```

Um único executável para um servidor Linux, que não precisa ter o .NET instalado:

```bash
dotnet publish src/Vulbis.Server -c Release -r linux-x64 --self-contained true
```

Ele fica em `artifacts/publish/Vulbis.Server/release_linux-x64/`. O launcher dos jogadores, a partir de qualquer sistema:

```bash
dotnet publish src/Vulbis.Launcher -c Release -r win-x64
```

## Testar

```bash
dotnet test Vulbis.slnx --filter "Needs!=ImportedData"
```

Os testes marcados com `Needs=ImportedData` leem os dados de um cliente. Com esses dados em `imported/`, rode-os também
tirando o filtro.

## Antes de um commit

```bash
python3 tools/check_repository.py
```

Ela recusa arquivos do jogo, gravações de rede, segredos e textos do jogo. Para rodar em todo commit:

```bash
git config core.hooksPath tools/hooks
```

## Pastas

| Pasta | O que contém |
|---|---|
| `src/Vulbis.Server` | O servidor: rede, tratamento de cada mensagem, regras |
| `src/Vulbis.Launcher` | O que o jogador abre para se conectar a um servidor |
| `src/Vulbis.LauncherProtocol` | O serviço que o cliente procura no próprio computador |
| `src/Vulbis.World` | Lê o `content/` e os dados do mundo |
| `src/Vulbis.Protocol*` | As mensagens do jogo, por nome, e o formato de cada versão do cliente |
| `src/Vulbis.ProtocolGenerator` | Escreve, durante a compilação, o código que converte entre os dois |
| `src/Vulbis.Contract` | O que um mod pode usar |
| `mods/` | Módulos opcionais |
| `content/` | Missões, diálogos, posições e correções, por ID numérico |
| `client.json` | A [única versão do cliente](client.md) para a qual o Vulbis é feito |
| `brand/` | A identidade visual |
| `deploy/` | O que é instalado em um servidor Linux |
| `tools/` | O importador e as conferências do cliente e deste repositório |
| `tests/` | Testes |

## Lacunas conhecidas

- As mensagens do cliente 3.8.4.9 têm poucos testes próprios. Os que o Vulbis herdou conferiam os nomes internos de
  clientes mais antigos e ficaram de fora.
