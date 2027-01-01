<picture>
  <source media="(prefers-color-scheme: dark)" srcset="brand/banner/vulbis-header.png">
  <img alt="Vulbis" src="brand/banner/vulbis-header-claro.png">
</picture>

# Vulbis

[English](README.md) · **Português (Brasil)**

O Vulbis é um emulador de servidor de jogo de código aberto, escrito em C# com .NET 10. Entre em um servidor da comunidade pelo launcher no Windows ou hospede seu próprio mundo no Linux. A versão compatível do cliente é a **3.8.4.9**.

O projeto está em desenvolvimento. O [roteiro](docs/pt-BR/roadmap.md) mostra o que já funciona e o que ainda precisa de validação.

## Por onde começar

- **Jogar.** Peça o launcher e o endereço a quem mantém o servidor. [Primeiro acesso no Windows](https://github.com/dbrkihel/Vulbis/wiki/Como-jogar)
- **Hospedar.** Monte um servidor Linux com MariaDB e importe o mundo a partir da sua cópia do cliente. [Instalação e hospedagem](https://github.com/dbrkihel/Vulbis/wiki/Instalacao-e-hospedagem)
- **Contribuir.** Relate problemas, melhore os guias ou compile o projeto para trabalhar no código. [Como contribuir](CONTRIBUTING.pt-BR.md)

[Veja todos os guias na Wiki](https://github.com/dbrkihel/Vulbis/wiki) · [English wiki](https://github.com/dbrkihel/Vulbis/wiki/English)

## Objetivos

- **Nativo no Linux.** Um programa e um serviço do systemd, sem precisar de contêineres.
- **MariaDB** para contas, personagens e mercado.
- **Fácil de conectar.** O launcher prepara o jogo sozinho. O jogador digita a conta e aperta Jogar.
- **Bots opcionais.** Um mundo povoado que pode ser desligado, ou ajustado, em um único arquivo.
- **Uma única versão do jogo.** O Vulbis permanece no cliente 3.8.4.9: o trabalho vai para o mundo, não para correr atrás de
  atualizações.

## Cliente e dados do jogo

Use sua própria cópia do cliente compatível. O launcher prepara uma cópia separada, e o importador gera os dados do mundo no seu computador. O Vulbis distribui o código e o conteúdo escrito para o projeto.

O Vulbis é um projeto independente da comunidade. O cliente original e os recursos do jogo pertencem aos respectivos titulares.

## Documentação

- [Jogar em um servidor](docs/pt-BR/playing.md)
- [Instalação no Linux](docs/pt-BR/installation.md)
- [Hospedagem: domínio, HTTPS e jogar de casa](docs/pt-BR/hosting.md)
- [A versão do jogo](docs/pt-BR/client.md)
- [Dados do jogo](docs/pt-BR/importing.md)
- [Bots](docs/pt-BR/bots.md)
- [Mercado simulado](docs/pt-BR/market.md)
- [Compilar e testar](docs/pt-BR/building.md)
- [Roteiro](docs/pt-BR/roadmap.md)
- [Arquitetura](docs/pt-BR/architecture.md)
- [Como contribuir](CONTRIBUTING.pt-BR.md): issues e pull requests, passo a passo
- [Diretrizes de desenvolvimento](docs/pt-BR/guidelines.md)
- [Segurança](SECURITY.md)

## Licença

[GPL-3.0](LICENSE). Você pode usar, mudar e compartilhar o Vulbis. Quem distribuir, com ou sem mudanças, entrega também o
código-fonte, sob a mesma licença.

A licença cobre o código, não a identidade visual: o nome, a marca, os ícones e os banners do Vulbis são
[reservados](brand/LICENSE.md). Um servidor ou uma versão sua precisa de nome e marca próprios.

## Créditos

O Vulbis parte do trabalho listado em [NOTICE](NOTICE.md), a começar pelo JondoEmu (MIT).
