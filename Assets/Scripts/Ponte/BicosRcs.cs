namespace JunoControl2.Ponte
{
    using System;
    using System.Collections.Generic;
    using System.Reflection;
    using Assets.Scripts.Craft.Parts.Modifiers;
    using ModApi.Craft;
    using UnityEngine;

    /// <summary>
    /// Per-nozzle RCS, driven by the controller. Each simple nozzle's input (_inputAxis, the game's command filtered
    /// by the nozzle's position) is replaced by the requested throttle, and ReactionControlNozzleScript itself applies
    /// force, consumption and plume. On release the game recomputes the inputs.
    /// </summary>
    public class BicosRcs
    {
        private const BindingFlags Privado = BindingFlags.Instance | BindingFlags.NonPublic;
        private static readonly Type T = typeof(ReactionControlNozzleScript);
        private static readonly FieldInfo CampoEntrada = T.GetField("_inputAxis", Privado);
        private static readonly FieldInfo CampoRecalcular = T.GetField("_recalculateInputs", Privado);
        private static readonly FieldInfo CampoCentro = T.GetField("_centerOfThrust", Privado);
        private static readonly FieldInfo CampoParticulas = T.GetField("_particleSystem", Privado);
        private static readonly Func<float> Zero = () => 0f;

        private readonly List<ReactionControlNozzleScript> _scripts = new List<ReactionControlNozzleScript>();
        private readonly Dictionary<int, float> _pedido = new Dictionary<int, float>();
        private readonly Dictionary<int, float> _aplicado = new Dictionary<int, float>();
        private bool _ativo;

        public static bool Disponivel => CampoEntrada != null && CampoCentro != null;

        public bool Ativo => _ativo;

        /// <summary>Throttle the bridge applied on the last step (for telemetry).</summary>
        public float Aplicado(int id) => _aplicado.TryGetValue(id, out float u) ? u : 0f;

        public void Definir(List<KeyValuePair<int, float>> bicos)
        {
            _pedido.Clear();
            foreach (var b in bicos) _pedido[b.Key] = Mathf.Clamp01(b.Value);
            _ativo = true;
        }

        public void Soltar()
        {
            if (!_ativo) return;
            _ativo = false;
            _pedido.Clear();
            _aplicado.Clear();
            foreach (var s in _scripts) if (s != null) CampoRecalcular?.SetValue(s, true);   // the game rebuilds _inputAxis
        }

        /// <summary>
        /// On the physics step: each simple nozzle's input (_inputAxis) returns the throttle the controller asked for,
        /// and ReactionControlNozzleScript itself applies force, consumption and plume. The bridge used to zero the
        /// input and apply force and consumption from outside, and a plume lit in LateUpdate never showed: the game
        /// turned the emission off in Update, and the particle system starts simulating before LateUpdate (ullage
        /// at 100% with no plume).
        /// </summary>
        public void Passo(ICraftScript craft, float dt)
        {
            if (!_ativo || !Disponivel) return;
            _scripts.Clear();
            craft.GetComponentsInCraft(_scripts);
            _aplicado.Clear();
            foreach (var s in _scripts)
            {
                var ps = s?.PartScript;
                if (ps == null || ps.Disconnected || ps.BodyScript == null) continue;
                CampoRecalcular?.SetValue(s, false);
                if (s.Data.MultiDirection) { CampoEntrada.SetValue(s, Zero); continue; }   // multidirectional nozzles stay out of individual control
                int id = ps.Data.Id;
                if (!_entradas.TryGetValue(id, out var entrada))
                {
                    entrada = () => _ativo && _pedido.TryGetValue(id, out float x) ? x : 0f;
                    _entradas[id] = entrada;
                }
                CampoEntrada.SetValue(s, entrada);
                if (_pedido.TryGetValue(id, out float u) && u > 0f && ps.Data.Activated && s.FuelSource != null && !s.FuelSource.IsEmpty)
                    _aplicado[id] = u;
            }
        }

        private readonly Dictionary<int, Func<float>> _entradas = new Dictionary<int, Func<float>>();

        /// <summary>The plume is the game's now (the nozzle input); nothing to do after Update.</summary>
        public void Visual()
        {
        }
    }
}
