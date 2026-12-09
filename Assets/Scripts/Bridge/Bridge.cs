namespace JunoBridge
{
    using System;
    using System.Collections.Generic;
    using JunoBridge.Protocol;
    using ModApi.Common;
    using ModApi.Craft;
    using ModApi.Craft.Parts;
    using ModApi.GameLoop;
    using ModApi.GameLoop.Interfaces;
    using UnityEngine;

    /// <summary>
    /// Compatibility layer between the game and the external controller.
    /// On every physics step it publishes the player craft's state and applies the controller's latest command.
    /// It makes no flight decisions. If the controller stops answering, it releases attitude and limits and says so.
    /// </summary>
    public class Bridge : MonoBehaviour, IFlightFixedUpdate, IFlightUpdate
    {
        private const int PassosSemComandoMaximo = 8;        // ~160 ms at 50 Hz
        private const int IntervaloMotores = 25;             // steps

        private readonly LeitorDeMotores _leitor = new LeitorDeMotores();
        private readonly LeitorDeTanques _tanques = new LeitorDeTanques();
        private readonly BicosRcs _bicos = new BicosRcs();
        private ICraftNode _craftAtual;
        private readonly Estado _estado = new Estado();
        private Comando _comando;
        private uint _seq;
        private int _passosSemComando;
        private float _ultimoComandoReal;
        private bool _warpNosso;
        private float _ultimaPublicacaoPausa;
        private uint _seqLiberado;            // commands with SeqEstado up to this value arrived late: dropped
        private bool _throttleNosso;          // the current throttle was set by the controller
        private float _tempoUltimoComando;
        private const float TempoCorteSemControlador = 3f;   // s without a controller while throttle is ours: cut it
        private uint _ultimoEstagio;
        // Execute stage requests outside the physics step.
        private uint _estagioPendente;
        private ICraftScript _craftDoEstagio;
        private int _indiceEstagio;
        private bool _aplicando;
        private ICraftScript _craftSemVizzy;
        private ICraftScript _craftDestruido;
        private readonly FilaDeArquivos _arquivos = new FilaDeArquivos();
        private readonly MapaPlaneta _mapa = new MapaPlaneta();
        private ICraftScript _craftEnviado;
        private int _estagioEnviado = -1;
        private bool _pedidoCraft, _pedidoPlaneta;
        private float _proximoRcs;
        private bool _avisouRcs;
        private float _proximaMassa;
        private uint _ultimoLote;
        private List<int> _acionarPendente;
        private int _cameraPedida;                           // last camera requested by the controller (0 = none)
        private int _distanciaPedida;                        // requested physics distance (km; -1 = the player's value)
        private readonly DistanciaDeFisica Fisica = new DistanciaDeFisica();
        private readonly TremorDeCamera Tremor = new TremorDeCamera();
        private readonly BridgeCameras Cameras = new BridgeCameras();

        public static Bridge Atual { get; private set; }

        public bool StartMethodCalled { get; set; }

        public static void Garantir()
        {
            Canal.Abrir();
            var cena = Game.Instance.FlightScene;
            if (cena == null || Atual != null) return;
            Atual = cena.GameObject.AddComponent<Bridge>();
            Game.Loop.Register(Atual);
        }

        public static string Status()
        {
            if (!Canal.Aberto) return "Bridge closed: " + Canal.Erro;
            string cliente = Canal.Cliente == null
                ? "no controller connected"
                : string.Format("controller {0}, last packet {1:F1} s ago", Canal.Cliente, Time.realtimeSinceStartup - Canal.UltimoContato);
            string voo = Atual == null ? "not in flight" : (Atual._aplicando ? "external command active, lag " + Atual._estado.AtrasoComando + " step(s)" : "external command inactive");
            string erro = string.IsNullOrEmpty(Canal.Erro) ? "" : ", last error: " + Canal.Erro;
            var redes = BridgeConfig.Atual?.networks;
            string origens = "loopback, Tailscale" + (redes != null && redes.Length > 0 ? ", " + string.Join(", ", redes) : "");
            string config = string.IsNullOrEmpty(BridgeConfig.Erro) ? "" : "; config: " + BridgeConfig.Erro;
            return string.Format("Bridge port {0} ({1}): {2}; {3}{4}{5}.", Canal.Porta, origens, cliente, voo, erro, config);
        }

        /// <summary>
        /// Everything the bridge sends, under the names the code uses. A program must use these names.
        /// The English after the dash is only the meaning.
        /// </summary>
        public static string Catalogo()
        {
            return string.Join("\n", new[]
            {
                "Names below are what the C# code uses. jc2p.py accepts that name and an English alias for the same value.",
                "",
                "Packets the bridge sends",
                "2 Estado — vehicle state, every physics step",
                "3 Motores — engines, when the set changes and every 25 steps",
                "5 Mensagem — text. Resposta (2) is the bridge answering. Aviso (0) is not sent.",
                "6 Arquivo — one gzip chunk of a file",
                "7 Tanques — fuel sources, right after each Motores, version 10 or newer",
                "",
                "Estado",
                "Seq — counter, from 1 in each flight",
                "TempoJogo — game time, seconds",
                "Dt — physics step, seconds",
                "Flags — bits: Pausado 1 (paused), Acelerado 2 (time warp), NoSolo 4 (on the ground), ComandoExterno 8 (your command was applied)",
                "Posicao — meters from the planet center, orbital frame",
                "Velocidade — m/s, orbital, non-rotating planet",
                "VelocidadeSuperficie — m/s, orbital, relative to the surface",
                "Direita, Cima, Frente — body right, up and nose, as unit vectors in the orbital frame",
                "Omega — rad/s, body axes",
                "AltitudeMar — meters above sea level",
                "AltitudeSolo — meters above the terrain",
                "Apoastro — apoapsis altitude, meters",
                "Periastro — periapsis altitude, meters. Negative on a suborbital path",
                "TempoAteApoastro — seconds to apoapsis. NaN with no orbit",
                "Inclinacao — inclination, radians",
                "Massa — game-scaled kg. Real kg = Massa / 0.01",
                "EmpuxoAtual, EmpuxoMaximo — thrust, newtons, same scale as Massa",
                "DensidadeAr — air density, kg/m³",
                "Gravidade — m/s²",
                "Throttle — 0 to 1",
                "EstagioAtual, NumEstagios — stage of the active pod. 0 with no pod",
                "PlanetaMassa — kg. Use G times this",
                "PlanetaRaio — meters",
                "AtmosferaAltura — meters. 0 with no physical atmosphere",
                "PlanetaRotacao — rad/s",
                "AtrasoComando — steps the active command lags the latest state. -1 with no command",
                "UltimoEstagioAplicado — last PedidoEstagio that staged",
                "UltimoLoteAplicado — last LoteAtivacao that was accepted",
                "Latitude, Longitude — degrees, game convention",
                "RcsAtivos — 1 if an action group named RCS exists and is on, else 0",
                "RcsEmpuxo — summed RCS thrust, real newtons",
                "ArrastoAceleracao — drag acceleration, m/s²",
                "MultiplicadorTempo — time multiplier. 1 is real time. Version 8",
                "EmWarp — true when the vehicle is on rails. Version 8",
                "FalhaWarp — why the game refused the last warp. Empty if it accepted. Version 8",
                "RelogioUtcMs — game computer clock, ms since 1970 UTC. Version 14",
                "",
                "Motores, one entry per engine",
                "Id — part id",
                "Comando — owning pod id, -1 if none",
                "Ativo — engine is on",
                "Solido — solid motor",
                "EmpuxoAtual, EmpuxoMaximo — real newtons",
                "RespostaThrottle — throttle units per second",
                "VelocidadeGimbal — nozzle fraction per second",
                "GimbalMaximo — degrees",
                "ThrottleMinimo, LimiteThrottle — 0 to 1, and the current limit",
                "Posicao — meters from the center of mass, body axes",
                "VazaoMaxima — kg/s at full throttle",
                "CombustivelRestante — kg left in that engine's source",
                "Fonte — fuel source id, matched to Tanques. -1 if none. Version 10",
                "",
                "Tanques, one entry per fuel source",
                "Id — source id, only matches Motor.Fonte from the same send",
                "Tipo — fuel name, such as LOX/RP1",
                "Massa — kg left",
                "Capacidade — kg when full",
                "Pecas — tank part ids",
                "",
                "Arquivo",
                "Nome, Id, Total, Indice, Dados — file name, send id, chunk count, chunk index, gzip bytes",
                "Nome craft — craft XML. Also on request",
                "Nome motores — each engine's mesh bounds, meters",
                "Nome separadores — decoupler impulse",
                "Nome desempenho — thrust model per engine",
                "Nome massas — part id and mass, every 2 s",
                "Nome rcs — each nozzle, every 0.1 s",
                "Nome atmosfera — pressure and density table. Ask with planeta",
                "Nome planeta — height map. Ask with planeta",
                "",
                "Ask for a file with a Mensagem of type Pedido (1). Texto craft, planeta, or info.",
                "info is this list, answered as a Mensagem of type Resposta (2).",
            });
        }

        public static void Pedir(string linha)
        {
            Garantir();
            if (Canal.Cliente == null)
            {
                Mostrar("No controller connected on port " + Canal.Porta + ".");
                return;
            }
            Canal.Avisar(TipoMensagem.Pedido, linha);
        }

        /// <summary>After the game's Update: visual plume of nozzles driven by the bridge.</summary>
        private void LateUpdate()
        {
            try { _bicos.Visual(); }
            catch (Exception ex) { Debug.LogException(ex); }
        }

        public void FlightFixedUpdate(in FlightFrameData frame)
        {
            try
            {
                Receber();
                ICraftNode craft = frame.FlightScene.CraftNode;
                if (craft == null || craft.CraftScript == null) return;
                ArquivosPasso(craft);
                bool mudou = _leitor.Atualizar(craft.CraftScript);
                if (mudou || _seq % IntervaloMotores == 0)
                {
                    Canal.Enviar(Pacote.Codificar(_leitor.Motores));
                    if (Pacote.VersaoPar >= 10)
                    {
                        _tanques.Atualizar(craft.CraftScript);
                        Canal.Enviar(Pacote.Codificar(_tanques.Fontes));
                    }
                }
                Aplicar(craft);
                _craftAtual = craft;
                _bicos.Passo(craft.CraftScript, (float)frame.DeltaTime);
                Publicar(craft, frame);
            }
            catch (Exception ex)
            {
                Debug.LogException(ex);
                Soltar(craft: frame.FlightScene.CraftNode, motivo: "Bridge: " + ex.GetType().Name + ": " + ex.Message);
            }
        }

        private void Receber()
        {
            while (Canal.Receber(out Tipo tipo, out var leitor))
            {
                try
                {
                    switch (tipo)
                    {
                        case Tipo.Ola:
                            Canal.Avisar(TipoMensagem.Resposta, "Juno Bridge ready.");
                            break;
                        case Tipo.Comando:
                        {
                            var novo = Pacote.LerComando(leitor);
                            // Camera applies even outside controlled flight: during the countdown the controller sends
                            // only that, with SeqEstado 0, which does not get past here (it neither takes nor releases the controls).
                            if (novo.Camera != 0) _cameraPedida = novo.Camera;
                            if (novo.DistanciaFisicaKm != 0) _distanciaPedida = novo.DistanciaFisicaKm;
                            // A late UDP packet from before the release must not retake control (or relight the engine).
                            if (novo.SeqEstado <= _seqLiberado && (novo.Flags & FlagsComando.Destruir) == 0) break;
                            _comando = novo;
                            _passosSemComando = 0;
                            _ultimoComandoReal = Time.realtimeSinceStartup;
                            _tempoUltimoComando = Time.time;
                            break;
                        }
                        case Tipo.Mensagem:
                            var msg = Pacote.LerMensagem(leitor);
                            if (msg.Tipo != TipoMensagem.Pedido) Mostrar(msg.Texto);
                            else if (msg.Texto == "craft") _pedidoCraft = true;
                            else if (msg.Texto == "planeta" || msg.Texto == "planet") _pedidoPlaneta = true;
                            else if (msg.Texto == "info") Canal.Avisar(TipoMensagem.Resposta, Catalogo());
                            break;
                    }
                }
                catch (Exception ex) when (ex is System.IO.EndOfStreamException || ex is System.IO.InvalidDataException)
                {
                    Debug.LogWarning("Juno Bridge: invalid packet " + tipo + ": " + ex.Message);
                }
            }
        }

        /// <summary>Craft: at flight start, on every staging and on request. Planet: on request, sampled in batches.</summary>
        private void ArquivosPasso(ICraftNode craft)
        {
            // With no controller nobody receives the files: generate nothing (the craft XML froze the game ~200 ms
            // on a large rocket at every staging, liftoff included). When a controller connects, everything goes out again.
            if (Canal.Cliente == null)
            {
                _craftEnviado = null;
                return;
            }
            ICraftScript cs = craft.CraftScript;
            var pod = cs.ActiveCommandPod;
            int estagio = pod != null ? pod.CurrentStage : 0;
            if (_pedidoCraft || !ReferenceEquals(_craftEnviado, cs) || estagio != _estagioEnviado)
            {
                var relogio = System.Diagnostics.Stopwatch.StartNew();
                try
                {
                    // Before the craft file: the vehicle view is built when the craft arrives and uses the real engine size.
                    _arquivos.EnviarGeometriaMotores(cs);
                }
                catch (Exception ex)
                {
                    Debug.LogWarning("Juno Bridge: engine geometry failed: " + ex.GetType().Name + ": " + ex.Message);
                }
                try
                {
                    _arquivos.EnviarCraft(cs);
                }
                catch (Exception ex)
                {
                    Debug.LogWarning("Juno Bridge: craft XML failed: " + ex.GetType().Name + ": " + ex.Message);
                }
                try
                {
                    _arquivos.EnviarSeparadores(cs);
                    _arquivos.EnviarDesempenho(cs);
                }
                catch (Exception ex)
                {
                    Debug.LogWarning("Juno Bridge: decoupler impulse failed: " + ex.GetType().Name + ": " + ex.Message);
                }
                Debug.Log("Juno Bridge: stage " + estagio + " craft exported in " + relogio.Elapsed.TotalMilliseconds.ToString("F0") + " ms (" + cs.Data.Assembly.Parts.Count + " parts).");
                _craftEnviado = cs;
                _estagioEnviado = estagio;
                _pedidoCraft = false;
            }
            if (_pedidoPlaneta && !_mapa.EmAndamento)
            {
                try { _arquivos.EnviarAtmosfera(craft.Parent.PlanetData); }
                catch (Exception ex) { Debug.LogWarning("Juno Bridge: atmosphere table failed: " + ex.GetType().Name + ": " + ex.Message); }
                _mapa.Iniciar(craft.Parent);
                _pedidoPlaneta = false;
            }
            byte[] mapa = _mapa.Passo();
            if (mapa != null) _arquivos.Enfileirar("planeta", mapa);
            _arquivos.Passo();
        }

        private void Aplicar(ICraftNode craft)
        {
            if (_throttleNosso && Time.time - _tempoUltimoComando > TempoCorteSemControlador)
            {
                // Controller gone while it owned the throttle: engine cut. A short network gap only releases
                // attitude, below; this one waits 3 s.
                craft.Controls.Throttle = 0;
                _throttleNosso = false;
                Mostrar(string.Format("Bridge: no controller reply for {0:F0} s; engine cut.", Time.time - _tempoUltimoComando));
            }
            if (_comando == null) return;
            if (++_passosSemComando > PassosSemComandoMaximo)
            {
                Soltar(craft, string.Format("Bridge: no controller reply for {0} ms; attitude and engine limits released.",
                    Mathf.RoundToInt(_passosSemComando * Time.fixedDeltaTime * 1000)));
                return;
            }

            Comando c = _comando;
            if ((c.Flags & FlagsComando.Destruir) != 0)
            {
                Destruir(craft);
                return;
            }
            if (c.Flags == FlagsComando.Nenhuma && c.Limites.Count == 0 && c.PedidoEstagio <= _ultimoEstagio)
            {
                // Explicit release: the game gets the vehicle with the engine cut, always, and a late command does not come back.
                craft.Controls.Throttle = 0;
                _throttleNosso = false;
                _seqLiberado = c.SeqEstado;
                Soltar(craft, "Bridge: controls handed back to the game with the engine cut.");
                return;
            }

            if (!ReferenceEquals(_craftSemVizzy, craft.CraftScript))
            {
                // Controller took this craft: its Vizzy programs stop, or the two fight over throttle, attitude and staging.
                _craftSemVizzy = craft.CraftScript;
                int parados = Vizzy.Desligar(craft.CraftScript);
                if (parados > 0) Mostrar(string.Format("Vizzy stopped: {0} program(s).", parados));
                else if (!Vizzy.Disponivel) Mostrar("Vizzy could not be stopped: FlightProgramScript._process was not found in this game version.");
            }

            if (c.Warp > 0) AplicarWarp(c.Warp);

            CraftControls controles = craft.Controls;
            bool atitude = (c.Flags & FlagsComando.Atitude) != 0;
            if (atitude)
            {
                // The game's AutoPilot must not fight over the same controls.
                var nav = Game.Instance.FlightScene.FlightSceneUI?.NavSphere;
                if (nav != null && nav.HeadingLocked) nav.UnlockHeading();
                if (nav != null && nav.LockedIndicator.HasValue) nav.LockedIndicator = null;   // warp prograde lock
                controles.OffsetPitch = c.Pitch;
                controles.OffsetYaw = c.Yaw;
                controles.OffsetRoll = c.Roll;
                if (!controles.PitchInputReceived) controles.Pitch = c.Pitch;
                if (!controles.YawInputReceived) controles.Yaw = c.Yaw;
                if (!controles.RollInputReceived) controles.Roll = c.Roll;
            }
            else if (_aplicando)
            {
                ZerarOffsets(controles);
            }

            if ((c.Flags & FlagsComando.Throttle) != 0)
            {
                controles.Throttle = Mathf.Clamp01(c.Throttle);
                _throttleNosso = true;
            }

            // Craft ground procedure (for example the Ariane tower arms): turn on the requested action groups.
            foreach (int g in c.GruposLigar)
                if (g >= 1 && g <= 10 && !controles.GetActivationGroup(g)) controles.SetActivationGroup(g, true);

            if ((c.Flags & FlagsComando.Rcs) != 0)
            {
                // RCS: turn on the activation group named "RCS" and apply the requested translation (game axes).
                int grupo = GrupoRcs(controles);
                if (grupo > 0 && !controles.GetActivationGroup(grupo)) controles.SetActivationGroup(grupo, true);
                controles.OffsetTranslateRight = Mathf.Clamp(c.Translacao[0], -1f, 1f);
                controles.OffsetTranslateUp = Mathf.Clamp(c.Translacao[1], -1f, 1f);
                controles.OffsetTranslateForward = Mathf.Clamp(c.Translacao[2], -1f, 1f);
            }
            else if (_aplicando)
            {
                controles.OffsetTranslateRight = 0;
                controles.OffsetTranslateUp = 0;
                controles.OffsetTranslateForward = 0;
            }
            if ((c.Flags & FlagsComando.RcsDesligar) != 0 && (c.Flags & FlagsComando.Rcs) == 0 && (c.Flags & FlagsComando.RcsIndividual) == 0)
            {
                int grupo = GrupoRcs(controles);
                if (grupo > 0 && controles.GetActivationGroup(grupo)) controles.SetActivationGroup(grupo, false);
            }
            if ((c.Flags & FlagsComando.RcsIndividual) != 0)
            {
                // Each nozzle from the controller: group on (nozzles active, tank live), game translation zeroed.
                int grupo = GrupoRcs(controles);
                if (grupo > 0 && !controles.GetActivationGroup(grupo)) controles.SetActivationGroup(grupo, true);
                controles.OffsetTranslateRight = 0;
                controles.OffsetTranslateUp = 0;
                controles.OffsetTranslateForward = 0;
                _bicos.Definir(c.Bicos);
            }
            else _bicos.Soltar();

            if (c.PedidoEstagio > _ultimoEstagio && _estagioPendente == 0)
            {
                var pod = craft.CraftScript.ActiveCommandPod;
                if (pod != null)
                {
                    _estagioPendente = c.PedidoEstagio;
                    _craftDoEstagio = craft.CraftScript;
                    _indiceEstagio = pod.CurrentStage;
                }
            }

            // Per-part activation: left pending for FlightUpdate, outside the physics step (same as the game's stage key).
            if (c.LoteAtivacao > _ultimoLote)
            {
                _ultimoLote = c.LoteAtivacao;
                _acionarPendente = new List<int>(c.Ativar);
            }

            _leitor.AplicarLimites(c.Limites);
            _aplicando = atitude || (c.Flags & FlagsComando.Throttle) != 0;
            _estado.AtrasoComando = unchecked((int)(_seq - c.SeqEstado));
        }

        /// <summary>
        /// Masses and RCS files. They only read the game, so they run per rendered frame and not per physics step: at most
        /// one of each per frame, so physics warp does not multiply their cost (in the physics step, work that does not
        /// fit the step slows the whole simulation down). The schedule stays in game time. Paused or on rails: none.
        /// </summary>
        /// <summary>Next send on a fixed schedule (no per-frame drift); restarts from now after a long gap.</summary>
        private static float Proximo(float anterior, float intervalo) =>
            Time.time - anterior > intervalo ? Time.time + intervalo : anterior + intervalo;

        private void ArquivosPeriodicos(ICraftNode craft)
        {
            if (Canal.Cliente == null || craft == null || craft.CraftScript == null) return;
            var tempo = Game.Instance.FlightScene?.TimeManager;
            if (tempo == null || tempo.Paused || (tempo.CurrentMode != null && tempo.CurrentMode.WarpMode)) return;
            ICraftScript cs = craft.CraftScript;
            if (Time.time >= _proximaMassa)
            {
                _proximaMassa = Proximo(_proximaMassa, 2f);
                _arquivos.EnviarMassas(cs);
            }
            if (Time.time >= _proximoRcs)
            {
                _proximoRcs = Proximo(_proximoRcs, 0.1f);
                try { _arquivos.EnviarRcs(cs, _bicos.Aplicado); }
                catch (Exception ex) { if (!_avisouRcs) { _avisouRcs = true; Debug.LogWarning("Juno Bridge: RCS telemetry failed: " + ex.GetType().Name + ": " + ex.Message); } }
            }
        }

        /// <summary>Runs the pending batch outside the physics step. Same filter as CommandPodScript.ActivateStage.</summary>
        public void FlightUpdate(in FlightFrameData frame)
        {
            // In warp the physics step barely runs: state goes out per frame so the controller still sees game
            // time and the orbit, and the warp request stays in force. With no command for 1 real second the bridge
            // leaves warp on its own (a stopped or blind controller must not carry the vehicle past the point).
            try
            {
                var tempo = Game.Instance.FlightScene?.TimeManager;
                bool emWarp = tempo?.CurrentMode != null && tempo.CurrentMode.WarpMode;
                // While paused the physics step also stops: publish per frame (at most 2 per second) so the controller
                // and the panel can tell pause from a dead bridge.
                bool pausado = tempo != null && tempo.Paused;
                bool publicarPausa = pausado && Time.realtimeSinceStartup - _ultimaPublicacaoPausa >= 0.5f;
                if (publicarPausa) _ultimaPublicacaoPausa = Time.realtimeSinceStartup;
                if ((emWarp || publicarPausa) && frame.FlightScene.CraftNode != null && frame.FlightScene.CraftNode.CraftScript != null)
                {
                    Receber();
                    if (_comando != null && _comando.Warp > 0) AplicarWarp(_comando.Warp);
                    // Only warp the bridge itself turned on: a player's manual warp with no controller is left as it is.
                    if (_warpNosso && Time.realtimeSinceStartup - _ultimoComandoReal > 1f) { AplicarWarp(1); _falhaWarp = "no controller command for 1 s: back to real time"; }
                    Publicar(frame.FlightScene.CraftNode, frame);
                }
            }
            catch (Exception ex) { Debug.LogException(ex); }

            try { ArquivosPeriodicos(frame.FlightScene.CraftNode); }
            catch (Exception ex) { Debug.LogWarning("Juno Bridge: periodic files failed: " + ex.GetType().Name + ": " + ex.Message); }
            try { Fisica.Aplicar(_distanciaPedida); }
            catch (Exception ex) { Debug.LogException(ex); }
            try { Cameras.Aplicar(_cameraPedida); }
            catch (Exception ex) { Debug.LogException(ex); }
            try { Tremor.Aplicar(frame.FlightScene.CraftNode?.CraftScript?.FlightData); }
            catch (Exception ex) { Debug.LogException(ex); }

            // Run native staging outside the physics step, before per-part activation.
            if (_estagioPendente != 0)
            {
                var request = _estagioPendente;
                var expectedCraft = _craftDoEstagio;
                var expectedStage = _indiceEstagio;
                _estagioPendente = 0;
                _craftDoEstagio = null;
                var currentCraft = frame.FlightScene.CraftNode;
                try
                {
                    var pod = currentCraft?.CraftScript?.ActiveCommandPod;
                    if (_comando != null && ReferenceEquals(currentCraft?.CraftScript, expectedCraft) && pod != null)
                    {
                        if (pod.CurrentStage != expectedStage)
                        {
                            // The stage has already changed; consume the request to avoid staging twice.
                            _ultimoEstagio = request;
                            Debug.Log("Juno Bridge: staging request " + request + " already served; stage changed.");
                        }
                        else
                        {
                            pod.ActivateStage();
                            // Acknowledge after the native call returns.
                            _ultimoEstagio = request;
                        }
                    }
                }
                catch (Exception ex)
                {
                    // Native staging may have partially succeeded before throwing; never retry this request.
                    _ultimoEstagio = request;
                    Debug.LogException(ex);
                    Soltar(currentCraft, "Bridge: deferred staging failed: " + ex.Message);
                }
            }

            if (_acionarPendente == null) return;
            var ids = _acionarPendente;
            _acionarPendente = null;
            ICraftScript cs = frame.FlightScene.CraftNode?.CraftScript;
            if (cs == null) return;
            var alvo = new HashSet<int>(ids);
            int acionadas = 0;
            try
            {
                foreach (var parte in new List<PartData>(cs.Data.Assembly.Parts))
                {
                    if (parte == null || !alvo.Contains(parte.Id) || parte.Activated) continue;
                    if (!parte.Config.SupportsActivation || parte.Config.StageActivationType == StageActivationType.None) continue;
                    parte.PartScript?.Activate();
                    acionadas++;
                }
                cs.SetStructureChanged();
            }
            catch (Exception ex)
            {
                Debug.LogException(ex);
                Mostrar("Bridge: activation batch " + _ultimoLote + " failed: " + ex.GetType().Name + ": " + ex.Message);
            }
            Debug.Log("Juno Bridge: batch " + _ultimoLote + ", " + acionadas + " part(s) activated of " + ids.Count + " requested.");
        }

        /// <summary>FTS: cuts the engine, releases attitude and explodes every part still attached to the vehicle. Once per craft.</summary>
        private void Destruir(ICraftNode craft)
        {
            ICraftScript cs = craft.CraftScript;
            CraftControls controles = craft.Controls;
            controles.Throttle = 0;
            ZerarOffsets(controles);
            _leitor.RestaurarTodos();
            _estagioPendente = 0;
            _craftDoEstagio = null;
            _comando = null;
            _aplicando = false;
            _estado.AtrasoComando = -1;
            if (ReferenceEquals(_craftDestruido, cs)) return;
            _craftDestruido = cs;
            var partes = new List<PartData>(cs.Data.Assembly.Parts);
            int explodidas = 0;
            foreach (var parte in partes)
            {
                IPartScript ps = parte?.PartScript;
                if (ps == null || ps.Disconnected || ps.BodyScript == null) continue;
                ps.BodyScript.ExplodePart(ps, 1f);
                explodidas++;
            }
            Mostrar(string.Format("FTS: destruction commanded, {0} part(s).", explodidas));
        }

        private void Soltar(ICraftNode craft, string motivo)
        {
            _estagioPendente = 0;
            _craftDoEstagio = null;
            _distanciaPedida = -1;   // with no controller, physics distance returns to the player's value
            _bicos.Soltar();
            if (craft != null) ZerarOffsets(craft.Controls);
            _leitor.RestaurarTodos();
            _comando = null;
            _aplicando = false;
            _estado.AtrasoComando = -1;
            if (motivo != null) Mostrar(motivo);
        }

        private static void ZerarOffsets(CraftControls controles)
        {
            controles.OffsetPitch = 0;
            controles.OffsetYaw = 0;
            controles.OffsetRoll = 0;
            controles.OffsetTranslateRight = 0;
            controles.OffsetTranslateUp = 0;
            controles.OffsetTranslateForward = 0;
        }

        private string _falhaWarp = "";

        /// <summary>
        /// Warp requested by the controller: the game's highest time mode whose multiplier is at most the request
        /// (1 or less returns to real time). It switches only when the mode changes. The game may refuse with an
        /// engine burning, in the atmosphere or on an impact course, and the reason comes back in the state.
        /// </summary>
        private void AplicarWarp(double pedido)
        {
            var tempo = Game.Instance.FlightScene?.TimeManager;
            if (tempo == null || tempo.Paused) return;
            int alvo = -1, i = 0;
            double melhor = -1;
            foreach (var modo in tempo.Modes)
            {
                double k = modo.TimeMultiplier;
                bool serve = pedido <= 1 ? (k == 1 && !modo.WarpMode) : (k <= pedido && k >= 1);
                if (serve && k > melhor) { melhor = k; alvo = i; }
                i++;
            }
            if (alvo < 0 || alvo == tempo.ModeIndex) { _falhaWarp = ""; return; }
            if (tempo.CanSetTimeMultiplierMode(alvo, out string motivo))
            {
                // Entering warp: lock the nose to prograde through the game's navball, or the stage tumbles on rails.
                // Back in real time the controller sends attitude again and Aplicar unlocks it (UnlockHeading).
                bool vaiParaWarp = false;
                int j = 0;
                foreach (var modo in tempo.Modes) { if (j++ == alvo) { vaiParaWarp = modo.WarpMode; break; } }
                var nav = Game.Instance.FlightScene?.FlightSceneUI?.NavSphere;
                if (vaiParaWarp && nav != null && nav.LockedIndicator != ModApi.Flight.UI.NavSphereIndicatorType.VelocityPrograde)
                    nav.LockedIndicator = ModApi.Flight.UI.NavSphereIndicatorType.VelocityPrograde;
                tempo.SetMode(alvo);
                _falhaWarp = "";
                int k = 0;
                foreach (var modo in tempo.Modes) { if (k++ == alvo) { _warpNosso = modo.WarpMode; break; } }
            }
            else _falhaWarp = motivo ?? "";
        }

        /// <summary>Activation group named "RCS" (1 to 10); 0 when the craft has none.</summary>
        private static int GrupoRcs(CraftControls controles)
        {
            for (int g = 1; g <= 10; g++)
            {
                string nome = controles.GetActivationGroupName(g);
                if (nome != null && nome.Trim().Equals("RCS", System.StringComparison.OrdinalIgnoreCase)) return g;
            }
            return 0;
        }

        private void Publicar(ICraftNode craft, in FlightFrameData frame)
        {
            ICraftScript cs = craft.CraftScript;
            ICraftFlightData fd = cs.FlightData;
            var planeta = craft.Parent.PlanetData;
            var e = _estado;
            e.Seq = ++_seq;
            e.TempoJogo = frame.FlightScene.FlightState != null ? frame.FlightScene.FlightState.Time : 0;
            e.Dt = frame.DeltaTime;
            e.Flags = FlagsEstado.Nenhuma;
            if (frame.IsPaused) e.Flags |= FlagsEstado.Pausado;
            if (frame.IsWarping) e.Flags |= FlagsEstado.Acelerado;
            if (craft.InContactWithPlanet) e.Flags |= FlagsEstado.NoSolo;
            if (_aplicando) e.Flags |= FlagsEstado.ComandoExterno;

            Converter.ParaOrbital(craft.Position, e.Posicao);
            Converter.ParaOrbital(craft.Velocity, e.Velocidade);
            Converter.ParaOrbital(fd.SurfaceVelocity, e.VelocidadeSuperficie);
            Transform cg = cs.CenterOfMass;
            Converter.FrameParaOrbital(cs, cg.right, e.Direita);
            Converter.FrameParaOrbital(cs, cg.up, e.Cima);
            Converter.FrameParaOrbital(cs, cg.forward, e.Frente);
            Rigidbody corpo = cs.ActiveCommandPod?.Part?.PartScript?.BodyScript?.RigidBody;
            Converter.Copiar(corpo != null ? cg.InverseTransformDirection(corpo.angularVelocity) : Vector3.zero, e.Omega);

            e.AltitudeMar = craft.Altitude;
            e.AltitudeSolo = craft.AltitudeAgl;
            e.Apoastro = fd.Orbit.ApoapsisAltitude;
            e.Periastro = fd.Orbit.PeriapsisAltitude;
            e.TempoAteApoastro = craft.Orbit != null ? craft.Orbit.GetTimeToApoapsis() : double.NaN;
            e.Inclinacao = fd.Orbit.Inclination;
            e.Massa = fd.CurrentMass;
            e.EmpuxoAtual = fd.CurrentEngineThrust;
            e.EmpuxoMaximo = fd.MaxActiveEngineThrust;
            e.DensidadeAr = fd.AtmosphereSample.AirDensity;
            e.Gravidade = fd.GravityMagnitude;
            e.Throttle = craft.Controls.Throttle;
            int grupoRcs = GrupoRcs(craft.Controls);
            e.RcsAtivos = grupoRcs > 0 && craft.Controls.GetActivationGroup(grupoRcs) ? 1 : 0;
            e.RcsEmpuxo = fd.CurrentReactionControlNozzleThrust / ModApi.Constants.MassScale;
            e.ArrastoAceleracao = fd.DragAccelerationMagnitude;
            var tempo = Game.Instance.FlightScene?.TimeManager;
            e.MultiplicadorTempo = tempo?.CurrentMode != null ? tempo.CurrentMode.TimeMultiplier : 1;
            e.EmWarp = tempo?.CurrentMode != null && tempo.CurrentMode.WarpMode;
            e.FalhaWarp = _falhaWarp ?? "";
            e.RelogioUtcMs = (DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds;
            var pod = cs.ActiveCommandPod;
            e.EstagioAtual = pod != null ? pod.CurrentStage : 0;
            e.NumEstagios = pod != null ? pod.NumStages : 0;
            e.PlanetaMassa = planeta.Mass;
            e.PlanetaRaio = planeta.Radius;
            e.AtmosferaAltura = planeta.AtmosphereData != null && planeta.AtmosphereData.HasPhysicsAtmosphere ? planeta.AtmosphereData.Height : 0;
            e.PlanetaRotacao = planeta.AngularVelocity;
            if (_comando == null) e.AtrasoComando = -1;
            e.UltimoEstagioAplicado = _ultimoEstagio;
            e.UltimoLoteAplicado = _ultimoLote;
            var planetaNo = craft.Parent;
            planetaNo.GetSurfaceCoordinates(planetaNo.PlanetVectorToSurfaceVector(craft.Position), out double lat, out double lon);
            e.Latitude = lat * Mathf.Rad2Deg;
            e.Longitude = lon * Mathf.Rad2Deg;
            Canal.Enviar(Pacote.Codificar(e));
        }

        private static void Mostrar(string texto)
        {
            Debug.Log("Juno Bridge: " + texto);
            Game.Instance.FlightScene?.FlightSceneUI?.ShowMessage(texto);
        }

        private void OnDestroy()
        {
            var craft = Game.Instance.FlightScene?.CraftNode;
            if (_comando != null && craft != null) ZerarOffsets(craft.Controls);
            _leitor.RestaurarTodos();
            try { Tremor.Restaurar(); } catch (Exception ex) { Debug.LogException(ex); }
            Game.Loop?.Unregister(this);
            if (Atual == this) Atual = null;
        }
    }
}
