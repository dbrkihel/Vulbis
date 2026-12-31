# Vulbis

[English](README.md) · **Português (Brasil)**

O Vulbis é um emulador de servidor gratuito e de código aberto para Dofus 3 (Unity), escrito em C# com .NET 10.

> **Situação: em desenvolvimento.** O servidor compila, liga e desliga no Linux, mas ainda não há importador: sem os
> dados de um cliente não existe mundo para jogar. O [roteiro](docs/pt-BR/roadmap.md) mostra o que já está pronto.

## Objetivos

- **Nativo no Linux.** Um programa e um serviço do systemd, sem precisar de contêineres.
- **MariaDB** para contas, personagens e mercado.
- **Fácil de conectar.** A configuração do cliente pede o endereço do servidor e mais nada.
- **Bots opcionais.** Um mundo povoado que pode ser desligado, ou ajustado, em um único arquivo.
- **Pronto para as atualizações do cliente.** Os dados do jogo são importados do cliente que você já tem.

## O que não está aqui

Este repositório não contém cliente, imagens, textos, dados extraídos nem gravações de rede do jogo. Você precisa da
sua própria cópia do cliente, e o importador gera os dados no seu computador.

O Vulbis é um projeto independente da comunidade. Não é afiliado, apoiado nem mantido pela Ankama. Dofus é uma marca
do seu respectivo dono.

## Documentação

- [Jogar em um servidor](docs/pt-BR/playing.md)
- [Instalação no Linux](docs/pt-BR/installation.md)
- [Compilar e testar](docs/pt-BR/building.md)
- [Roteiro](docs/pt-BR/roadmap.md)
- [Arquitetura](docs/pt-BR/architecture.md)
- [Como contribuir](CONTRIBUTING.pt-BR.md)
- [Segurança](SECURITY.md)

## Licença

[GPL-3.0](LICENSE). Você pode usar, mudar e compartilhar o Vulbis. Quem distribuir, com ou sem mudanças, entrega também o
código-fonte, sob a mesma licença.

## Créditos

O Vulbis parte do trabalho listado em [NOTICE](NOTICE.md), a começar pelo JondoEmu (MIT).
