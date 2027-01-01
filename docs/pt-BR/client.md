# A versão do jogo

[English](../en/client.md) · **Português (Brasil)**

O Vulbis é feito para **uma** versão do jogo, a 3.8.4.9, e permanece nela. O jogo oficial muda a cada poucas semanas, e
cada mudança dá nomes novos às mensagens que o cliente troca com o servidor. Acompanhar isso tomaria o tempo que vai para
fazer o mundo funcionar.

O [`client.json`](../../client.json) diz qual é a versão e quais são os arquivos dela: 33 partes, cada uma com tamanho e
SHA-256. Ele não contém nenhum arquivo do jogo, só o necessário para reconhecer um.

## Guardar a versão

O atualizador oficial substitui o jogo quando sai uma versão nova. Por isso, guarde uma cópia enquanto você tem esta:

```bash
python tools/client.py keep "C:/pasta/do/cliente" "D:/jogos/cliente-3.8.4.9"
```

Ele copia 12,7 GB, deixa de fora mods, registros e os arquivos do próprio atualizador, e só termina se a cópia estiver
inteira e sem alterações. Guarde uma segunda em outro disco. Para conferir uma cópia quando quiser:

```bash
python tools/client.py check "D:/jogos/cliente-3.8.4.9"
```

O launcher faz o mesmo para cada jogador: ele joga em uma cópia própria, que o atualizador não alcança.

**Este projeto não fornece cliente.** O Vulbis é o servidor e o que funciona em volta dele. Ele não distribui o jogo nem diz
onde consegui-lo, e o launcher não o baixa: cada jogador indica ao launcher uma cópia que já tem. Nem o repositório nem as
versões publicadas podem conter arquivos do jogo.

## Um launcher que já conhece o seu servidor

Antes de entregar o launcher aos jogadores, coloque ao lado do `VulbisLauncher.exe` um arquivo chamado `vulbis.json`:

```json
{ "server": "play.example.org" }
```

O launcher se conecta a ele sozinho. O jogador ainda pode trocar o endereço nas configurações.

## Mudar para outra versão

É uma decisão do projeto, não algo que acontece no dia em que o jogo é atualizado. É preciso, nesta ordem: identificar as
mensagens da versão nova, que viram um perfil em `src/Vulbis.Protocol*`; importar os dados dela e conferir o `content/`; e
escrever o `client.json` de novo com `tools/client.py describe`. Um teste falha enquanto as mensagens e o `client.json`
não disserem a mesma versão.
