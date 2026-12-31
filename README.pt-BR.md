<picture>
  <source media="(prefers-color-scheme: dark)" srcset="brand/banner/vulbis-header.png">
  <img alt="Vulbis" src="brand/banner/vulbis-header-claro.png">
</picture>

# Vulbis

[English](README.md) · **Português (Brasil)**

O Vulbis é um emulador de servidor gratuito e de código aberto para Dofus 3 (Unity), escrito em C# com .NET 10.

> **Situação: em desenvolvimento.** O servidor roda no Linux, cria seus dados a partir de um cliente apenas, e o jogo se
> conecta a ele. O [roteiro](docs/pt-BR/roadmap.md) mostra o que já está pronto.

## Objetivos

- **Nativo no Linux.** Um programa e um serviço do systemd, sem precisar de contêineres.
- **MariaDB** para contas, personagens e mercado.
- **Fácil de conectar.** O launcher prepara o jogo sozinho. O jogador digita a conta e aperta Jogar.
- **Bots opcionais.** Um mundo povoado que pode ser desligado, ou ajustado, em um único arquivo.
- **Uma única versão do jogo.** O Vulbis permanece no cliente 3.8.4.9: o trabalho vai para o mundo, não para correr atrás de
  atualizações.

## O que não está aqui

Este projeto é o servidor. Ele não fornece o cliente do jogo nem um meio de consegui-lo, e este repositório não contém
imagens, textos, dados extraídos nem gravações de rede do jogo. Você precisa da sua própria cópia do cliente, e o
importador gera os dados no seu computador.

O Vulbis é um projeto independente da comunidade. Não é afiliado, apoiado nem mantido pela Ankama. Dofus é uma marca
do seu respectivo dono.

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
