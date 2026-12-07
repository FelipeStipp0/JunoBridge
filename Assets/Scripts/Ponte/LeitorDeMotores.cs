namespace JunoControl2.Ponte
{
    using System.Collections.Generic;
    using System.Reflection;
    using Assets.Scripts.Craft.Parts.Modifiers.Propulsion;
    using JunoControl2.Protocolo;
    using ModApi.Craft;
    using UnityEngine;

    /// <summary>
    /// Reads the craft's engines with the response parameters the game actually uses:
    ///   throttle: EngineCommon.UpdateEngineThrottle → StepTowards(current, dt·ThrottleResponse, target);
    ///   gimbal:   EngineNozzleScript.UpdateNozzle (physics step) → Lerp(current, target, GimbalSpeed·dt).
    /// And applies the per-engine throttle limit (_maxThrottle, private in the game), keeping the original.
    /// </summary>
    public class LeitorDeMotores
    {
        private static readonly FieldInfo CampoLimite =
            typeof(RocketEngineScript).GetField("_maxThrottle", BindingFlags.Instance | BindingFlags.NonPublic);

        private readonly List<RocketEngineScript> _scripts = new List<RocketEngineScript>();
        private readonly Dictionary<int, RocketEngineScript> _porId = new Dictionary<int, RocketEngineScript>();
        private readonly Dictionary<int, float> _originais = new Dictionary<int, float>();
        private readonly List<Motor> _motores = new List<Motor>();
        private int _assinatura;

        public static bool LimiteDisponivel => CampoLimite != null;

        /// <summary>Rereads the engine list. Returns true when the set changed (separation, ignition, shutdown).</summary>
        public bool Atualizar(ICraftScript craft)
        {
            _scripts.Clear();
            craft.GetComponentsInCraft(_scripts);
            _porId.Clear();
            _motores.Clear();
            Transform cg = craft.CenterOfMass;
            int assinatura = 17;
            foreach (var m in _scripts)
            {
                if (m == null || m.PartScript == null || m.PartScript.Disconnected) continue;
                var dados = m.Data;
                var reacao = (ModApi.Craft.Parts.Modifiers.Propulsion.IReactionEngine)m;
                var tipo = dados.EngineType;
                int id = m.PartScript.Data.Id;
                _porId[id] = m;
                var motor = new Motor
                {
                    Id = id,
                    Comando = m.PartScript.Data.CommandPod != null ? m.PartScript.Data.CommandPod.Id : -1,
                    Ativo = reacao.IsActive,
                    Solido = dados.ThrustCurve != null,
                    // The game reports thrust in scaled N (mass and force multiplied by Constants.MassScale) and mass
                    // flow in real kg/s: the protocol carries real N so that thrust/flow is the exhaust velocity.
                    EmpuxoAtual = reacao.CurrentThrust / ModApi.Constants.MassScale,
                    EmpuxoMaximo = reacao.MaximumThrust / ModApi.Constants.MassScale,
                    RespostaThrottle = reacao.ThrottleResponse,
                    VelocidadeGimbal = tipo.GimbalSpeed,
                    GimbalMaximo = dados.GimbalRange * tipo.GimbalRange,
                    ThrottleMinimo = dados.MinThrottleOverride < 0f ? tipo.MinThrottle : dados.MinThrottleOverride,
                    LimiteThrottle = LerLimite(m),
                    VazaoMaxima = reacao.MaximumMassFlowRate,
                    CombustivelRestante = reacao.RemainingFuel,
                    Fonte = LeitorDeTanques.IdDe(m.FuelSource),
                };
                Vector3 p = cg.InverseTransformPoint(m.PartScript.Transform.position);
                motor.Posicao[0] = p.x;
                motor.Posicao[1] = p.y;
                motor.Posicao[2] = p.z;
                _motores.Add(motor);
                assinatura = assinatura * 31 + id * 2 + (motor.Ativo ? 1 : 0);
            }
            bool mudou = assinatura != _assinatura;
            _assinatura = assinatura;
            return mudou;
        }

        public List<Motor> Motores => _motores;

        /// <summary>Applies the requested limits; engines that leave the list get their original value back.</summary>
        public void AplicarLimites(List<KeyValuePair<int, float>> limites)
        {
            if (CampoLimite == null) return;
            var pedidos = new HashSet<int>();
            foreach (var l in limites)
            {
                if (!_porId.TryGetValue(l.Key, out var m)) continue;
                if (!_originais.ContainsKey(l.Key)) _originais[l.Key] = LerLimite(m);
                CampoLimite.SetValue(m, Mathf.Clamp(l.Value, 0f, 1.2f));
                pedidos.Add(l.Key);
            }
            if (_originais.Count == pedidos.Count) return;
            var devolver = new List<int>();
            foreach (var par in _originais) if (!pedidos.Contains(par.Key)) devolver.Add(par.Key);
            foreach (int id in devolver) Restaurar(id);
        }

        public void RestaurarTodos()
        {
            foreach (int id in new List<int>(_originais.Keys)) Restaurar(id);
        }

        private void Restaurar(int id)
        {
            if (_porId.TryGetValue(id, out var m) && m != null && CampoLimite != null) CampoLimite.SetValue(m, _originais[id]);
            _originais.Remove(id);
        }

        private static float LerLimite(RocketEngineScript m) => CampoLimite != null ? (float)CampoLimite.GetValue(m) : 1f;
    }
}
