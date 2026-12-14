using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace PhiloGames.Plataforma
{
    /// <summary>
    /// O teclado, o mouse e o controle de quem joga de longe (o Remote Play Together da Steam). Sem nada, a Steam <b>mistura</b> o
    /// teclado e o mouse do convidado aos da máquina do anfitrião: a Unity vê um <c>Keyboard</c> e um <c>Mouse</c> só, e o
    /// convidado de teclado disputa as teclas com o anfitrião. Com a entrada direta da <c>ISteamRemotePlay</c>, os eventos de
    /// cada convidado chegam por sessão, e cada convidado vira aqui um teclado e um mouse <b>virtuais</b> do Input System, à
    /// parte dos da máquina. Daí em diante, o jogo os trata como trata o teclado do jogador 2 no sofá: pelo pareamento de
    /// aparelhos dele.
    ///
    /// <b>O controle do convidado</b> a Steam já entrega como um controle Xbox à parte, mas <b>sem dizer de quem é</b>: para a
    /// Unity, ele é igual a um que o anfitrião acabou de ligar. Aqui ele só ganha uma marca (<see cref="MarcarControle"/>),
    /// que quem traduz põe, e o jogo lê pelo <see cref="EhRemoto"/>. A marca pode chegar um instante depois do aparelho, e
    /// pode mudar no mesmo aparelho: o controle que sai do anfitrião e é ligado no convidado volta na mesma vaga, e a Unity
    /// devolve o mesmo <c>Gamepad</c>. Daí o aviso <see cref="ControleMudou"/>, que o jogo precisa ouvir.
    ///
    /// <b>Nada aqui conhece a Steam</b>, no padrão da fachada <c>Loja</c>: quem traduz os eventos
    /// (<c>EntradaRemotaDaSteam</c>, noutro assembly) chama <see cref="Registrar"/> e os métodos do <see cref="Convidado"/>.
    /// Sem Steam, ninguém registra, a lista fica vazia, e o jogo fica como era. Um teste registra dois aparelhos simulados do
    /// mesmo jeito.
    ///
    /// <b>Vive num assembly só dela</b> (<c>PhiloGames.Plataforma.EntradaRemota</c>), que só compila com o Input System
    /// instalado: o jogo sem ele continua com o resto do pacote.
    ///
    /// Saiu do Diorama Theme Park em 14/12/2026.
    /// </summary>
    public static class EntradaRemota
    {
        /// <summary>
        /// Um convidado de longe: o teclado e o mouse dele, e o estado que a tradução mantém (a Steam manda eventos, um de
        /// cada vez; o Input System quer o estado inteiro do aparelho em cada evento).
        /// </summary>
        public sealed class Convidado
        {
            public Keyboard Teclado { get; }
            public Mouse Mouse { get; }
            /// <summary>Para o registro (o nome do aparelho do convidado, ou o do teste).</summary>
            public string Nome { get; }

            /// <summary>O teclado e o mouse, os que existem.</summary>
            public IEnumerable<InputDevice> Aparelhos
            {
                get
                {
                    if (Teclado != null) yield return Teclado;
                    if (Mouse != null) yield return Mouse;
                }
            }

            KeyboardState _teclas;
            MouseState _mouse;
            int _lote;
            // O APERTO E O SOLTAR NO MESMO LOTE: a Steam entrega numa chamada o que o convidado fez desde a anterior, e um toque
            // rápido (com o atraso da rede, comum) chega inteiro, o apertar e o soltar juntos. Postos no mesmo update, o Input
            // System processa os dois em seguida e o aparelho termina o quadro solto: o wasPressedThisFrame do primeiro aperto
            // (o caminho antigo do ButtonControl) não o veria, e um "aperte Enter para entrar" lido assim perderia o toque.
            // O soltar fica para o lote seguinte, um update depois.
            readonly Dictionary<Key, int> _teclaApertadaNoLote = new Dictionary<Key, int>();
            readonly Dictionary<MouseButton, int> _botaoApertadoNoLote = new Dictionary<MouseButton, int>();
            readonly List<Key> _soltarTecla = new List<Key>();
            readonly List<MouseButton> _soltarBotao = new List<MouseButton>();

            internal Convidado(Keyboard teclado, Mouse mouse, string nome)
            {
                Teclado = teclado;
                Mouse = mouse;
                Nome = nome;
                // o ponteiro do convidado nasce no meio da tela, até o primeiro movimento absoluto dele
                _mouse.position = new Vector2(Screen.width * 0.5f, Screen.height * 0.5f);
            }

            /// <summary>
            /// O começo de uma leva de eventos (quem traduz chama uma vez por update, antes dos eventos): os soltares adiados do
            /// lote anterior vão agora.
            /// </summary>
            public void ComecarLote()
            {
                _lote++;
                if (_soltarTecla.Count > 0 && Teclado != null)
                {
                    foreach (var k in _soltarTecla) _teclas.Set(k, false);
                    _soltarTecla.Clear();
                    InputSystem.QueueStateEvent(Teclado, _teclas);
                }
                if (_soltarBotao.Count > 0 && Mouse != null)
                {
                    foreach (var b in _soltarBotao) _mouse = _mouse.WithButton(b, false);
                    _soltarBotao.Clear();
                    EnviarOMouse();
                }
            }

            /// <summary>Uma tecla, pelo código USB (a página 0x07 do HID, o que a Steam manda); a que não conhecemos é ignorada.</summary>
            public void TeclaUsb(int codigo, bool apertada)
            {
                var k = DoUsb(codigo);
                if (k != Key.None) Tecla(k, apertada);
            }

            public void Tecla(Key k, bool apertada)
            {
                if (Teclado == null) return;
                if (apertada)
                {
                    _soltarTecla.Remove(k);
                    _teclaApertadaNoLote[k] = _lote;
                    _teclas.Set(k, true);
                }
                else if (_teclaApertadaNoLote.TryGetValue(k, out var l) && l == _lote)
                {
                    if (!_soltarTecla.Contains(k)) _soltarTecla.Add(k);
                    return;
                }
                else _teclas.Set(k, false);
                InputSystem.QueueStateEvent(Teclado, _teclas);
            }

            /// <summary>O caractere que a tecla gerou (o texto digitado: um campo de texto o lê pelo onTextInput).</summary>
            public void Texto(uint ucs4)
            {
                // só o plano básico, sem os de controle: o Input System recebe um char por evento
                if (Teclado == null || ucs4 < 32 || ucs4 == 127 || ucs4 > 0xFFFF) return;
                InputSystem.QueueTextEvent(Teclado, (char)ucs4);
            }

            /// <summary>
            /// O mouse andou. <paramref name="normalizado"/> é a posição absoluta, de 0 a 1, com a origem no canto de CIMA à
            /// esquerda (a da Steam), ou nulo quando o movimento é só relativo; <paramref name="delta"/> é o movimento em pixels,
            /// com o y para BAIXO (o da Steam). No Input System o y é para cima, e a posição é em pixels da janela.
            /// </summary>
            public void Mover(Vector2? normalizado, Vector2 delta)
            {
                if (Mouse == null) return;
                var antes = _mouse.position;
                var d = new Vector2(delta.x, -delta.y);
                if (normalizado.HasValue)
                    _mouse.position = new Vector2(normalizado.Value.x * Screen.width, (1f - normalizado.Value.y) * Screen.height);
                else
                    _mouse.position += d;
                _mouse.position = new Vector2(Mathf.Clamp(_mouse.position.x, 0, Mathf.Max(0, Screen.width - 1)),
                                              Mathf.Clamp(_mouse.position.y, 0, Mathf.Max(0, Screen.height - 1)));
                // o delta é o que a câmera a pé e o arrasto leem; sem o relativo, o da posição
                _mouse.delta = d != Vector2.zero ? d : _mouse.position - antes;
                EnviarOMouse();
            }

            public void Botao(MouseButton b, bool apertado)
            {
                if (Mouse == null) return;
                if (apertado)
                {
                    _soltarBotao.Remove(b);
                    _botaoApertadoNoLote[b] = _lote;
                    _mouse = _mouse.WithButton(b, true);
                }
                else if (_botaoApertadoNoLote.TryGetValue(b, out var l) && l == _lote)
                {
                    if (!_soltarBotao.Contains(b)) _soltarBotao.Add(b);
                    return;
                }
                else _mouse = _mouse.WithButton(b, false);
                EnviarOMouse();
            }

            /// <summary>
            /// A rodinha, em dentes (1 é um dente; y para cima é rolar para cima). O valor do Input System depende do
            /// <c>scrollDeltaBehavior</c>: no uniforme (o padrão), um dente vale 1; no da plataforma, 120 no Windows.
            /// </summary>
            public void Rodar(Vector2 dentes)
            {
                if (Mouse == null) return;
                float porDente = InputSystem.settings.scrollDeltaBehavior == InputSettings.ScrollDeltaBehavior.UniformAcrossAllPlatforms ? 1f : 120f;
                _mouse.scroll = dentes * porDente;
                EnviarOMouse();
            }

            /// <summary>Tudo solto (o convidado saiu da sessão com uma tecla apertada: ela não pode ficar presa).</summary>
            public void Soltar()
            {
                _soltarTecla.Clear();
                _soltarBotao.Clear();
                _teclaApertadaNoLote.Clear();
                _botaoApertadoNoLote.Clear();
                if (Teclado != null) { _teclas = new KeyboardState(); InputSystem.QueueStateEvent(Teclado, _teclas); }
                if (Mouse != null) { _mouse = new MouseState { position = _mouse.position }; EnviarOMouse(); }
            }

            void EnviarOMouse()
            {
                InputSystem.QueueStateEvent(Mouse, _mouse);
                // o delta e a rodinha se SOMAM a cada evento no quadro (o Mouse os acumula e zera no seguinte): o próximo evento
                // deste convidado não pode mandar os mesmos de novo
                _mouse.delta = Vector2.zero;
                _mouse.scroll = Vector2.zero;
            }
        }

        static readonly List<Convidado> _convidados = new List<Convidado>();

        /// <summary>Os convidados de longe com teclado e mouse próprios (vazio sem a Steam, e enquanto nenhum convidado mexeu neles).</summary>
        public static IReadOnlyList<Convidado> Convidados => _convidados;

        /// <summary>
        /// Quantas sessões do Remote Play Together estão abertas (quem traduz atualiza). Um convidado com o teclado liberado
        /// só ganha aparelhos no primeiro gesto; até lá, é por aqui que o jogo sabe que pode haver clique de longe.
        /// </summary>
        public static int SessoesAbertas { get; set; }

        /// <summary>Pode haver teclado e mouse de longe agora.</summary>
        public static bool ComConvidados => SessoesAbertas > 0 || _convidados.Count > 0;

        /// <summary>Chegou um convidado de longe com teclado e mouse (o coop do jogo o dá ao jogador 2, e não ao 1).</summary>
        public static event Action<Convidado> Chegou;

        /// <summary>
        /// Registra o teclado e o mouse de um convidado de longe (os aparelhos já criados por quem chama). O aviso
        /// <see cref="Chegou"/> sai depois do registro, porque o <c>onDeviceChange</c> do <c>AddDevice</c> chega antes dele, quando
        /// o aparelho ainda parece da máquina.
        /// </summary>
        public static Convidado Registrar(Keyboard teclado, Mouse mouse, string nome)
        {
            if (teclado == null && mouse == null) return null;
            var c = new Convidado(teclado, mouse, nome);
            _convidados.Add(c);
            Debug.Log("[Plataforma] o teclado e o mouse de longe de " + nome + ": " + string.Join(", ", NomesDe(c)));
            Chegou?.Invoke(c);
            return c;
        }

        static readonly List<Gamepad> _controles = new List<Gamepad>();

        /// <summary>Os controles que são de convidados de longe, agora.</summary>
        public static IReadOnlyList<Gamepad> Controles => _controles;

        /// <summary>
        /// O dono de um controle mudou: ele passou a ser de um convidado de longe (<c>true</c>), ou voltou a ser da máquina
        /// (<c>false</c>). O coop do jogo o troca de jogador.
        /// </summary>
        public static event Action<Gamepad, bool> ControleMudou;

        /// <summary>
        /// Diz se o controle é de um convidado de longe (quem traduz chama; um teste também). Só avisa quando muda. A marca
        /// fica no aparelho que cai: o controle do convidado que volta já chega como dele.
        /// </summary>
        public static void MarcarControle(Gamepad g, bool deLonge)
        {
            if (g == null || _controles.Contains(g) == deLonge) return;
            if (deLonge) _controles.Add(g); else _controles.Remove(g);
            Debug.Log("[Plataforma] o controle " + g.name + (deLonge ? " é de um convidado de longe" : " é da máquina"));
            ControleMudou?.Invoke(g, deLonge);
        }

        [Serializable]
        class CapacidadesDoXInput { public int userIndex = -1; }

        /// <summary>
        /// A vaga XInput (0 a 3) de um controle no Windows, ou -1 se ele não chegou pelo XInput. É a única ponte entre o
        /// <c>Gamepad</c> da Unity e o controle da Steam, que o conhece pela mesma vaga. A Unity a põe no <c>userIndex</c> das
        /// capacidades do aparelho.
        /// </summary>
        public static int VagaDoXInput(InputDevice d)
        {
            if (d == null || d.description.interfaceName != "XInput" || string.IsNullOrEmpty(d.description.capabilities)) return -1;
            try { return JsonUtility.FromJson<CapacidadesDoXInput>(d.description.capabilities)?.userIndex ?? -1; }
            catch (ArgumentException) { return -1; }
        }

        /// <summary>Tira o convidado da lista (os aparelhos ficam: quem os criou os remove).</summary>
        public static void Retirar(Convidado c)
        {
            if (c != null) _convidados.Remove(c);
        }

        /// <summary>O aparelho é de um convidado de longe: o teclado, o mouse ou o controle dele (nunca o da máquina do anfitrião).</summary>
        public static bool EhRemoto(InputDevice d) => De(d) != null || (d is Gamepad g && _controles.Contains(g));

        /// <summary>O convidado dono do teclado ou do mouse, ou nulo (o controle só tem a marca, e não o dono).</summary>
        public static Convidado De(InputDevice d)
        {
            if (d == null) return null;
            foreach (var c in _convidados) if (c.Teclado == d || c.Mouse == d) return c;
            return null;
        }

        /// <summary>
        /// A tecla do Input System de um código USB (a página Keyboard/Keypad, 0x07, do HID: o que a Steam manda no
        /// <c>m_eScancode</c>). Os dois são pela POSIÇÃO da tecla no teclado americano, então a conta é direta. Key.None no
        /// código que não mapeamos (o enum da Steam também é só "os mais comuns").
        /// </summary>
        public static Key DoUsb(int c)
        {
            if (c >= 4 && c <= 29) return (Key)((int)Key.A + (c - 4));             // a..z
            if (c >= 30 && c <= 39) return (Key)((int)Key.Digit1 + (c - 30));      // 1..9 e 0, na mesma ordem nos dois
            if (c >= 58 && c <= 69) return (Key)((int)Key.F1 + (c - 58));          // F1..F12
            if (c >= 89 && c <= 97) return (Key)((int)Key.Numpad1 + (c - 89));    // 1..9 do teclado numérico
            switch (c)
            {
                case 40: return Key.Enter;
                case 41: return Key.Escape;
                case 42: return Key.Backspace;
                case 43: return Key.Tab;
                case 44: return Key.Space;
                case 45: return Key.Minus;
                case 46: return Key.Equals;
                case 47: return Key.LeftBracket;
                case 48: return Key.RightBracket;
                case 49: return Key.Backslash;
                case 51: return Key.Semicolon;
                case 52: return Key.Quote;
                case 53: return Key.Backquote;
                case 54: return Key.Comma;
                case 55: return Key.Period;
                case 56: return Key.Slash;
                case 57: return Key.CapsLock;
                case 70: return Key.PrintScreen;
                case 71: return Key.ScrollLock;
                case 72: return Key.Pause;
                case 73: return Key.Insert;
                case 74: return Key.Home;
                case 75: return Key.PageUp;
                case 76: return Key.Delete;
                case 77: return Key.End;
                case 78: return Key.PageDown;
                case 79: return Key.RightArrow;
                case 80: return Key.LeftArrow;
                case 81: return Key.DownArrow;
                case 82: return Key.UpArrow;
                case 83: return Key.NumLock;
                case 84: return Key.NumpadDivide;
                case 85: return Key.NumpadMultiply;
                case 86: return Key.NumpadMinus;
                case 87: return Key.NumpadPlus;
                case 88: return Key.NumpadEnter;
                case 98: return Key.Numpad0;
                case 99: return Key.NumpadPeriod;
                case 101: return Key.ContextMenu;
                case 103: return Key.NumpadEquals;
                case 224: return Key.LeftCtrl;
                case 225: return Key.LeftShift;
                case 226: return Key.LeftAlt;
                case 227: return Key.LeftMeta;
                case 228: return Key.RightCtrl;
                case 229: return Key.RightShift;
                case 230: return Key.RightAlt;
                case 231: return Key.RightMeta;
            }
            return Key.None;
        }

        static IEnumerable<string> NomesDe(Convidado c)
        {
            foreach (var d in c.Aparelhos) yield return d.name;
        }

        // sem o recarregar do domínio ao entrar no Play, a lista de antes apontaria para aparelhos do Play anterior
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void Limpar()
        {
            _convidados.Clear();
            _controles.Clear();
            SessoesAbertas = 0;
            Chegou = null;
            ControleMudou = null;
        }
    }
}
