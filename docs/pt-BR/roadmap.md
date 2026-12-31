# Roteiro

[English](../en/roadmap.md) · **Português (Brasil)**

Cada etapa termina com algo que dá para usar e conferir. Uma etapa começa quando a anterior estiver pronta.

## 1. Base limpa
- [x] Escolher a licença.
- [x] Trazer só o servidor de Dofus 3: sem Wakfu, sem Dofus 2 e sem o histórico privado.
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
Das 162 tabelas do servidor, 30 são do jogo, que só o importador muda, e 132 são de contas e personagens. Nas consultas que
conseguimos classificar, só duas migrações usam as duas. O plano é separá-las primeiro: as do jogo ficam em um arquivo local, e só
as dos jogadores vão para o MariaDB.

- [ ] Dados do jogo e jogadores em bancos separados.
- [ ] Esquema e migrações com versão.
- [ ] Contas, personagens e mercado migrados, com uma transação por operação.
- [ ] Ferramenta que converte um servidor SQLite existente.

**Pronto quando** os testes passam no MariaDB e um servidor convertido não perde item, kama nem personagem.

## 6. Contas
- [ ] Site de cadastro, troca e recuperação de senha, em inglês e português do Brasil.
- [ ] Limite de tentativas, convites opcionais e registro das ações de administradores.

**Pronto quando** uma revisão de segurança externa não encontra nada grave em aberto.

## 7. Bots
- [x] Módulo separado, desligado por padrão.
- [x] Opções documentadas, no arquivo do próprio servidor.

**Pronto quando** o servidor se comporta igual com o módulo desligado ou ausente.

## 8. Abertura ao público
- [ ] Wiki em inglês e português do Brasil.
- [x] Identidade visual.
- [ ] Compilação e testes automáticos no Linux e no Windows.
- [ ] Revisão de tudo o que o repositório contém, inclusive o histórico.
