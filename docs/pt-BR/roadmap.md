# Roteiro

[English](../en/roadmap.md) · **Português (Brasil)**

Este roteiro acompanha o que está disponível no repositório público e o que ainda precisa de validação. Os guias para começar estão na [Wiki do Vulbis](https://github.com/dbrkihel/Vulbis/wiki).

## 1. Base limpa
- [x] Escolher a licença.
- [x] Preparar a base pública com o servidor e o perfil de cliente mantido pelo projeto.
- [x] Tirar todo arquivo extraído e todo trecho de texto do jogo ou de guias citado em `content/`.
- [x] Uma verificação que recusa arquivos do jogo, gravações e segredos antes de entrarem no repositório.

**Pronto quando** o servidor compila a partir de uma cópia limpa e a verificação passa.

## 2. Servidor nativo no Linux
- [x] Servidor sem interface gráfica.
- [x] Endereço público na configuração, sem `127.0.0.1` fixo.
- [x] Script de instalação, serviço do systemd, atualização e backup.
- [x] Domínio, HTTPS e o certificado do chat com um comando, renovados sem desconectar ninguém.
- [ ] Um cliente em outro computador joga nele.

**Pronto quando** uma máquina com Linux recém-instalado o roda, ele volta depois de reiniciar e um cliente em outro
computador joga nele.

## 3. Cliente e launcher
- [x] Uma versão fixa do cliente, descrita em `client.json`, com uma ferramenta que guarda e confere uma cópia.
- [x] Launcher que prepara a própria cópia do jogo e a abre em um servidor, com as configurações fora do caminho.
- [x] Mensagens de erro claras, em inglês e português do Brasil.
- [ ] Instalador e assinatura, para o Windows não alertar sobre ele.
- [ ] Um modo de impedir os relatórios de erro que o cliente envia ao fabricante.

**Pronto quando** alguém que nunca viu o projeto conecta sem ajuda.

## 4. Importador
- [x] Importar uma versão nova do cliente sobre os dados de uma anterior.
- [x] Relatório das diferenças entre duas versões.
- [x] Conferência de `content/` com os dados importados.
- [x] Colocar dados novos em um servidor sem tocar nos jogadores.
- [x] Tudo o que um cliente tem é lido dele de novo a cada importação.
- [x] O que nenhum cliente diz, calculado por regras ou escrito em `content/`, para que baste um cliente.
- [ ] Jogar em um servidor criado assim e corrigir o que as regras erraram.

**Pronto quando** um servidor nasce de uma pasta de dados vazia e um cliente, sem nada copiado à mão.

## 5. MariaDB
O que o jogo é fica em um arquivo local, o `world.db`, que o servidor só lê. As contas e o que é dos jogadores ficam no
MariaDB.

- [x] Dados do jogo e jogadores em bancos separados.
- [x] Tabelas criadas e atualizadas pelo próprio servidor.
- [x] Contas, personagens e mercado migrados, com uma transação por operação.
- [x] Comando que leva um servidor SQLite existente e compara cada valor.

**Pronto quando** os testes passam no MariaDB e um servidor convertido não perde item, kama nem personagem.

## 6. Contas
- [x] Criar contas e atribuir cargos pela linha de comando do operador.
- [x] Cadastro opcional pelo launcher, fechado por padrão.
- [x] Limitar tentativas de login.
- [ ] Avaliar convites e melhorias na recuperação de contas.

**Pronto quando** os fluxos de contas forem validados em uma revisão de segurança externa.

## 7. Bots
- [x] Módulo separado, desligado por padrão.
- [x] Opções documentadas, no arquivo do próprio servidor.

**Pronto quando** o servidor se comporta igual com o módulo desligado ou ausente.

## 8. Validação com jogadores

- [ ] Repetir o roteiro de Incarnam em um personagem novo e em um já em andamento. Conferir o diário, as respostas e os marcadores ao examinar o zaap e os telescópios.
- [ ] Conferir a escolha de aceitar a missão do pintor e as ações da adversária na Lição de Humildade durante a luta.
- [ ] Repetir os convites a bots dentro e fora da faixa de nível. Conferir a reação dos bots quando um jogador chega ao mapa.
- [ ] Abrir a bolsa repetidamente com uma conta sem operações e testar a recuperação de saldo após uma operação real. Verificar os atalhos da interface e o saldo exibido pelo cliente.

## 9. Documentação e projeto público
- [x] Publicar o repositório e revisar o conteúdo e o histórico antes da abertura.
- [x] Publicar a [wiki em português](https://github.com/dbrkihel/Vulbis/wiki) e o [guia inicial em inglês](https://github.com/dbrkihel/Vulbis/wiki/English).
- [x] Publicar a identidade visual.
- [x] Rodar compilação e testes automáticos no Linux.
- [ ] Adicionar uma execução de CI no Windows.
- [ ] Ampliar os guias passo a passo da wiki em inglês.
