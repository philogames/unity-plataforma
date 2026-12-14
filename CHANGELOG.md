---
tipo: nota
---

# Changelog

## 0.3.0 — 2026-12-14

- **Novo:** a `EntradaRemota` diz de quem é cada **controle**. A Steam entrega o controle do convidado como um Xbox comum,
  sem marca nenhuma, e um controle ligado na máquina dele ia para o jogador 1 (visto no Diorama Theme Park, numa sessão
  de verdade). Agora a `EhRemoto` vale para o controle também, com a lista `Controles` e o aviso `ControleMudou`: o mesmo
  `Gamepad` pode trocar de dono no meio do jogo.
- A pergunta é a `ISteamInput::GetRemotePlaySessionID`, pela vaga XInput do controle, e só corre com convidado na
  sessão. A doc da Valve não diz se ela responde num jogo que não usa o Steam Input. **Falta ver numa sessão de
  verdade:** o log mostra `[Steam] o controle ...: vaga N, ..., sessão S`.

## 0.2.1 — 2026-12-14

- **Corrigido:** a build IL2CPP podia sair **sem a Steam, e sem erro nenhum**. O linker da Unity remove o assembly de
  pacote que nenhum código do jogo referencia, e os dois da Steam se registram sozinhos. Os dois levam agora o
  `AlwaysLinkAssembly`. A 0.1.0 tem o mesmo defeito; a build Mono da demo do HuniKuin não foi afetada.

## 0.2.0 — 2026-12-14

- **Novo:** a `EntradaRemota`, que dá a cada convidado do Remote Play Together um teclado e um mouse virtuais do Input
  System, separados dos do anfitrião. Veio do Diorama Theme Park, em dois assemblies próprios: só compilam com o Input
  System 1.14 ou mais novo e, na parte da Steam, com o Steamworks.NET 2025.164.1 ou mais novo. O jogo sem eles continua
  com o resto do pacote.
- **Mudou em relação ao Diorama Theme Park:** a entrada direta era pedida uma vez só, ao abrir, e a recusa da Steam valia
  até fechar o jogo. Agora o pedido se repete, a cada segundo, enquanto houver convidado na sessão. **Falta ver numa
  sessão de Remote Play de verdade.**

## 0.1.0 — 2026-10-06

Primeira versão, extraída da camada de plataforma do Stone Cutter (`Assets/_Plataforma/`).

- A fachada `Loja`, o contrato `ILoja`, a `LojaNenhuma` e o `EspelhoDeConquistas` (o mesmo
  `conquistas.json`, versão 1, do Stone Cutter).
- A `LojaSteam` sobre o Steamworks.NET: `RestartAppIfNecessary` fora do editor, `InitEx`, callbacks por
  quadro num objeto que atravessa as cenas, `Shutdown` ao sair; conquistas e ícones como no Stone Cutter.
- **Novo:** `Loja.AbrirPagina` (overlay da Steam na página de um app, com endereço reserva), para a demo
  levar ao jogo completo.
- **Mudou em relação ao Stone Cutter:** o App ID sai do código para a `ConfiguracaoDaLoja` do jogo; a Steam
  sobe antes da primeira cena (era depois); o `RequestCurrentStats` saiu (a API o removeu no SDK 1.61, e as
  estatísticas chegam sozinhas depois do `Init`); o define `PHILOGAMES_SEM_STEAM` tira a Steam de uma
  variante de build.
- A conferência da build de PC (`ConferenciaDaBuild`) e o `subir.ps1` genérico (`Tools~/steam-deploy`).
