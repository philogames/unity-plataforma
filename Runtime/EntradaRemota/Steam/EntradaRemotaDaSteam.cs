using System;
using System.Collections.Generic;
using Steamworks;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace PhiloGames.Plataforma.SteamIntegracao
{
    /// <summary>
    /// A entrada direta do Remote Play Together: liga a <c>ISteamRemotePlay::BEnableRemotePlayTogetherDirectInput</c>, para o
    /// teclado e o mouse de cada convidado <b>não</b> se misturarem mais aos da máquina, e traduz os eventos que a Steam passa
    /// a entregar (<c>GetInput</c>) para o teclado e o mouse virtuais daquele convidado, na <see cref="EntradaRemota"/>.
    ///
    /// <b>Vive num assembly só dela</b> (<c>PhiloGames.Plataforma.Steam.EntradaRemota</c>), com as condições do assembly da
    /// Steam e mais duas: o Input System instalado, e um Steamworks.NET que já tenha esta API. Faltando um dos dois, ela não
    /// compila, ninguém registra convidado, e o resto do pacote segue igual. Ninguém chama esta classe: ela sobe sozinha e
    /// espera a <see cref="LojaSteam"/>, que só se registra com o <c>SteamAPI.Init</c> feito.
    ///
    /// <b>Pede ao abrir, e de novo enquanto houver convidado sem ela.</b> A Steam pode recusar (a função devolve
    /// <c>false</c>, e a doc não diz por quê): no Diorama Theme Park, em 14/12/2026, recusou ao abrir o jogo, sem sessão
    /// nenhuma. Pedir uma vez só e desistir deixava o convidado que entra depois com o teclado misturado.
    ///
    /// <b>Quando:</b> no <c>InputSystem.onBeforeUpdate</c>, que roda antes de o Input System processar a fila: os eventos
    /// postos ali entram no MESMO update (a doc do onBeforeUpdate), e o convidado não ganha um quadro de atraso além do da
    /// rede.
    ///
    /// <b>Os aparelhos nascem no primeiro gesto</b> de teclado ou mouse do convidado, e não na conexão: o convidado só de
    /// controle (o caso comum) nunca ganha um teclado fantasma. E ficam por PESSOA (o SteamID), e não por sessão: o
    /// convidado que cai e volta ganha uma sessão nova, e com aparelhos novos o jogador 2 ficaria sem os dele (o mesmo
    /// que cai e volta tem o mesmo problema). Na queda, as teclas dele se soltam e os aparelhos ficam, parados.
    /// </summary>
    static class EntradaRemotaDaSteam
    {
        static bool _ouvindo, _ligada, _tentou, _avisou, _desistiu, _saindo;
        static float _proximaTentativa;
        const float EntreTentativas = 1f;
        static readonly RemotePlayInput_t[] _eventos = new RemotePlayInput_t[64];
        // a pessoa (o SteamID; sem ele, o convidado do link sem conta, a sessão) → o convidado, e a sessão → a pessoa
        static readonly Dictionary<ulong, EntradaRemota.Convidado> _daPessoa = new Dictionary<ulong, EntradaRemota.Convidado>();
        static readonly Dictionary<uint, ulong> _pessoaDaSessao = new Dictionary<uint, ulong>();
        static Callback<SteamRemotePlaySessionConnected_t> _conectou;
        static Callback<SteamRemotePlaySessionDisconnected_t> _desconectou;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Ligar()
        {
            InputSystem.onBeforeUpdate -= AntesDaEntrada;
            InputSystem.onBeforeUpdate += AntesDaEntrada;
            Application.quitting -= AoSair;
            Application.quitting += AoSair;
        }

        // o SteamRuntime do pacote desliga a Steam no Application.quitting; daí em diante, nenhuma chamada a ela
        static void AoSair()
        {
            _saindo = true;
            InputSystem.onBeforeUpdate -= AntesDaEntrada;
        }

        static void AntesDaEntrada()
        {
            if (_saindo || _desistiu) return;
            // o update do editor (fora do Play, e a janela do Input Debugger) não é do jogo
            if (InputState.currentUpdateType == InputUpdateType.Editor) return;
            if (!(Loja.Atual is LojaSteam)) return;
            try
            {
                if (!_ouvindo) Ouvir();
                if (!_ligada && !Ativar()) return;
                Drenar();
            }
            catch (Exception e)
            {
                // a entrada de longe nunca derruba o jogo: desiste nesta sessão, e o teclado do convidado volta a chegar
                // misturado (o desligar devolve a mistura)
                _desistiu = true;
                Debug.LogWarning("[Steam] a entrada direta do Remote Play parou: " + e.Message);
                try { SteamRemotePlay.DisableRemotePlayTogetherDirectInput(); } catch (Exception) { }
            }
        }

        // antes do primeiro pedido, e mesmo que a Steam o recuse: é a chegada do convidado que manda pedir de novo
        static void Ouvir()
        {
            _conectou = Callback<SteamRemotePlaySessionConnected_t>.Create(r =>
            {
                _avisou = false;
                _proximaTentativa = 0f;
                ContarAsSessoes();
            });
            _desconectou = Callback<SteamRemotePlaySessionDisconnected_t>.Create(AoDesconectar);
            ContarAsSessoes();
            _ouvindo = true;
        }

        static bool Ativar()
        {
            bool comConvidado = EntradaRemota.SessoesAbertas > 0;
            if (_tentou && (!comConvidado || Time.realtimeSinceStartup < _proximaTentativa)) return false;
            _tentou = true;
            _proximaTentativa = Time.realtimeSinceStartup + EntreTentativas;

            _ligada = SteamRemotePlay.BEnableRemotePlayTogetherDirectInput();
            if (_ligada)
            {
                Debug.Log("[Steam] a entrada direta do Remote Play ligada: o teclado e o mouse de cada convidado à parte.");
                return true;
            }
            if (!comConvidado)
                Debug.Log("[Steam] a entrada direta do Remote Play ainda não ligou. O pedido se repete quando um convidado entrar.");
            else if (!_avisou)
            {
                // um aviso por convidado, e não um por tentativa
                _avisou = true;
                Debug.LogWarning("[Steam] a Steam recusou a entrada direta do Remote Play com convidado na sessão: por ora, o " +
                                 "teclado e o mouse dele chegam misturados aos da máquina.");
            }
            return false;
        }

        /// <summary>As sessões do Remote Play TOGETHER (a do próprio dono jogando na TV pelo Remote Play não conta).</summary>
        static void ContarAsSessoes()
        {
            int n = 0;
            uint total = SteamRemotePlay.GetSessionCount();
            for (int i = 0; i < total; i++)
                if (SteamRemotePlay.BSessionRemotePlayTogether(SteamRemotePlay.GetSessionID(i))) n++;
            EntradaRemota.SessoesAbertas = n;
        }

        static void AoDesconectar(SteamRemotePlaySessionDisconnected_t r)
        {
            uint s = r.m_unSessionID.m_RemotePlaySessionID;
            if (_pessoaDaSessao.TryGetValue(s, out var pessoa) && _daPessoa.TryGetValue(pessoa, out var c))
            {
                c.Soltar();
                Debug.Log("[Steam] " + c.Nome + " saiu do Remote Play: as teclas dele soltas; o teclado e o mouse ficam para a volta");
            }
            _pessoaDaSessao.Remove(s);
            ContarAsSessoes();
        }

        static void Drenar()
        {
            foreach (var c in _daPessoa.Values) c.ComecarLote();
            while (true)
            {
                uint n = SteamRemotePlay.GetInput(_eventos, (uint)_eventos.Length);
                for (int i = 0; i < n; i++) Aplicar(_eventos[i]);
                if (n < _eventos.Length) break;
            }
        }

        static void Aplicar(RemotePlayInput_t e)
        {
            var c = DaSessao(e.m_unSessionID);
            if (c == null) return;
            switch (e.m_eType)
            {
                case ERemotePlayInputType.k_ERemotePlayInputMouseMotion:
                {
                    var m = e.m_val.m_MouseMotion;
                    c.Mover(m.m_bAbsolute ? new Vector2(m.m_flNormalizedX, m.m_flNormalizedY) : (Vector2?)null, new Vector2(m.m_nDeltaX, m.m_nDeltaY));
                    break;
                }
                case ERemotePlayInputType.k_ERemotePlayInputMouseButtonDown:
                case ERemotePlayInputType.k_ERemotePlayInputMouseButtonUp:
                {
                    bool apertado = e.m_eType == ERemotePlayInputType.k_ERemotePlayInputMouseButtonDown;
                    switch (e.m_val.m_eMouseButton)
                    {
                        case ERemotePlayMouseButton.k_ERemotePlayMouseButtonLeft: c.Botao(MouseButton.Left, apertado); break;
                        case ERemotePlayMouseButton.k_ERemotePlayMouseButtonRight: c.Botao(MouseButton.Right, apertado); break;
                        case ERemotePlayMouseButton.k_ERemotePlayMouseButtonMiddle: c.Botao(MouseButton.Middle, apertado); break;
                        // o X1 é o "voltar" do mouse, e o X2 o "avançar" (a convenção do Windows)
                        case ERemotePlayMouseButton.k_ERemotePlayMouseButtonX1: c.Botao(MouseButton.Back, apertado); break;
                        case ERemotePlayMouseButton.k_ERemotePlayMouseButtonX2: c.Botao(MouseButton.Forward, apertado); break;
                    }
                    break;
                }
                case ERemotePlayInputType.k_ERemotePlayInputMouseWheel:
                {
                    var w = e.m_val.m_MouseWheel;
                    switch (w.m_eDirection)
                    {
                        case ERemotePlayMouseWheelDirection.k_ERemotePlayMouseWheelUp: c.Rodar(new Vector2(0, w.m_flAmount)); break;
                        case ERemotePlayMouseWheelDirection.k_ERemotePlayMouseWheelDown: c.Rodar(new Vector2(0, -w.m_flAmount)); break;
                        case ERemotePlayMouseWheelDirection.k_ERemotePlayMouseWheelLeft: c.Rodar(new Vector2(-w.m_flAmount, 0)); break;
                        case ERemotePlayMouseWheelDirection.k_ERemotePlayMouseWheelRight: c.Rodar(new Vector2(w.m_flAmount, 0)); break;
                    }
                    break;
                }
                case ERemotePlayInputType.k_ERemotePlayInputKeyDown:
                    c.TeclaUsb(e.m_val.m_Key.m_eScancode, true);
                    c.Texto(e.m_val.m_Key.m_unKeycode);
                    break;
                case ERemotePlayInputType.k_ERemotePlayInputKeyUp:
                    c.TeclaUsb(e.m_val.m_Key.m_eScancode, false);
                    break;
            }
        }

        /// <summary>O convidado da sessão: o mesmo da pessoa, se ela já teve aparelhos; senão, um teclado e um mouse novos.</summary>
        static EntradaRemota.Convidado DaSessao(RemotePlaySessionID_t sessao)
        {
            uint s = sessao.m_RemotePlaySessionID;
            if (s == 0) return null;
            if (!_pessoaDaSessao.TryGetValue(s, out var pessoa))
            {
                var id = SteamRemotePlay.GetSessionSteamID(sessao);
                // o convidado do link entra sem conta Steam: aí a chave é a sessão,
                // com o bit de cima ligado para nunca bater com um SteamID
                pessoa = id.IsValid() ? id.m_SteamID : (0x8000000000000000UL | s);
                _pessoaDaSessao[s] = pessoa;
            }
            if (_daPessoa.TryGetValue(pessoa, out var c)) return c;

            string nome = SteamRemotePlay.GetSessionClientName(sessao);
            if (string.IsNullOrEmpty(nome)) nome = "o convidado " + s;
            var teclado = InputSystem.AddDevice<Keyboard>("TecladoDoConvidado");
            var mouse = InputSystem.AddDevice<Mouse>("MouseDoConvidado");
            c = EntradaRemota.Registrar(teclado, mouse, nome);
            _daPessoa[pessoa] = c;
            // o ponteiro do convidado: com a entrada direta, a API dá ao jogo o ponteiro de cada um (SetMouseVisibility,
            // SetMouseCursor), e o padrão dela não está escrito na doc. O jogo não desenha o ponteiro do convidado (o do
            // sistema é um só), então pedimos o da Steam visível, com a forma padrão dela. Só o Remote Play de verdade
            // mostra como ele fica (e se some sozinho a pé, com o mouse travado)
            SteamRemotePlay.SetMouseVisibility(sessao, true);
            return c;
        }

        // sem o recarregar do domínio ao entrar no Play, o estado do Play anterior ficaria (a Steam do pacote também zera o dela)
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void Zerar()
        {
            InputSystem.onBeforeUpdate -= AntesDaEntrada;
            _ouvindo = _ligada = _tentou = _avisou = _desistiu = _saindo = false;
            _proximaTentativa = 0f;
            _daPessoa.Clear();
            _pessoaDaSessao.Clear();
            _conectou = null;
            _desconectou = null;
        }
    }
}
