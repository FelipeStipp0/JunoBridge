namespace JunoBridge
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.IO.Compression;
    using System.Text;
    using JunoBridge.Protocol;
    using ModApi.Craft;
    using ModApi.Flight.Sim;
    using UnityEngine;

    /// <summary>File queue for the controller: gzip, chunked, a few packets per physics step.</summary>
    public class FilaDeArquivos
    {
        private const int PacotesPorPasso = 10;   // ~500 packets/s: a larger burst loses packets on the network
        // Concurrent: the craft XML is queued from a background thread (EnviarCraft).
        private readonly System.Collections.Concurrent.ConcurrentQueue<byte[]> _fila = new System.Collections.Concurrent.ConcurrentQueue<byte[]>();
        private uint _proximoId = (uint)Environment.TickCount;

        public void Enfileirar(string nome, byte[] bruto) => Enfileirar(nome, _proximoId++, bruto);

        private void Enfileirar(string nome, uint id, byte[] bruto)
        {
            byte[] gz;
            using (var m = new MemoryStream())
            {
                using (var z = new GZipStream(m, CompressionMode.Compress, true)) z.Write(bruto, 0, bruto.Length);
                gz = m.ToArray();
            }
            foreach (var p in Pacote.Fatiar(nome, id, gz)) _fila.Enqueue(p);
        }

        // Gzip and chunking of the periodic files run off the physics step, one at a time and in send order.
        private System.Threading.Tasks.Task _fundo = System.Threading.Tasks.Task.CompletedTask;

        /// <summary>The bytes were already read from the game on the main thread; the gzip goes to the background thread.</summary>
        private void EnfileirarEmFundo(string nome, byte[] bruto)
        {
            uint id = _proximoId++;
            _fundo = _fundo.ContinueWith(_ =>
            {
                try { Enfileirar(nome, id, bruto); }
                catch (Exception ex) { Debug.LogWarning("Juno Bridge: file " + nome + " failed: " + ex.GetType().Name + ": " + ex.Message); }
            }, System.Threading.Tasks.TaskScheduler.Default);
        }

        public void Passo()
        {
            for (int i = 0; i < PacotesPorPasso && _fila.TryDequeue(out var p); i++) Canal.Enviar(p);
        }

        /// <summary>Mass of each craft part (id i32, mass f32), so guidance can estimate stage mass.</summary>
        public void EnviarMassas(ICraftScript craft)
        {
            var partes = craft.Data.Assembly.Parts;
            using (var m = new MemoryStream(8 * partes.Count + 4))
            using (var w = new BinaryWriter(m))
            {
                w.Write(partes.Count);
                foreach (var p in partes) { w.Write(p.Id); w.Write(p.Mass); }
                w.Flush();
                EnfileirarEmFundo("massas", m.ToArray());
            }
        }

        private static readonly System.Reflection.FieldInfo CampoParams = typeof(Assets.Scripts.Craft.Parts.Modifiers.Propulsion.RocketEngineScript)
            .GetField("_params", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);

        /// <summary>
        /// Each engine's performance by the game's formula (RocketEngineMath.CalculateDynamicPerformance): real thrust
        /// T(Pa) = ThrustOverride · max(ṁ·Ve + (Pe − Pa)·Ae, 0.05·ṁ·Ve). Per engine: id, solid, altitude compensating,
        /// ThrustOverride, ṁ·Ve (N), Pe (Pa), Ae (m²), max mass flow (kg/s, with override), fuel (kg).
        /// </summary>
        public void EnviarDesempenho(ICraftScript craft)
        {
            var motores = new List<Assets.Scripts.Craft.Parts.Modifiers.Propulsion.RocketEngineScript>();
            craft.GetComponentsInCraft(motores);
            using (var m = new MemoryStream(64 * motores.Count + 8))
            using (var w = new BinaryWriter(m))
            {
                w.Write(CampoParams != null);
                w.Write(motores.Count);
                foreach (var mo in motores)
                {
                    var ps = mo.PartScript;
                    var p = CampoParams?.GetValue(mo) as Assets.Scripts.Craft.Parts.Modifiers.Propulsion.RocketEngineMath.Params;
                    var reacao = (ModApi.Craft.Parts.Modifiers.Propulsion.IReactionEngine)mo;
                    w.Write(ps != null && !ps.Disconnected ? ps.Data.Id : -1);
                    w.Write(mo.Data.ThrustCurve != null);
                    w.Write(p != null && p.Inputs.AltitudeCompensation > 0f);
                    w.Write(mo.Data.ThrustOverride);
                    w.Write(p != null ? p.Static.MassFlow * p.Dynamic.ExhaustVelocity : 0.0);
                    w.Write(p != null ? p.Dynamic.ExitPressure : 0.0);
                    w.Write(p != null ? p.Dynamic.ExitArea : 0.0);
                    w.Write(reacao.MaximumMassFlowRate);
                    w.Write(reacao.RemainingFuel);
                    // Solid: the game uses throttle = ThrustCurve(burned fraction) for thrust and flow. 41 samples from 0 to 1.
                    var curva = mo.Data.ThrustCurve;
                    w.Write(curva != null ? 41 : 0);
                    if (curva != null) for (int k = 0; k <= 40; k++) w.Write(curva.GetValueAtTime(k / 40f));
                }
                w.Flush();
                Enfileirar("desempenho", m.ToArray());
            }
        }

        /// <summary>Planet atmosphere table (SampleAltitude): step (m), n, then pressure (Pa) and density (kg/m³) per altitude.</summary>
        public void EnviarAtmosfera(ModApi.Planet.IPlanetData planeta)
        {
            var atm = planeta.AtmosphereData;
            double topo = atm != null && atm.HasPhysicsAtmosphere ? atm.Height : 0;
            const double passo = 500;
            int n = topo > 0 ? (int)Math.Ceiling(topo / passo) + 1 : 0;
            using (var m = new MemoryStream(16 * n + 16))
            using (var w = new BinaryWriter(m))
            {
                w.Write(passo);
                w.Write(n);
                for (int i = 0; i < n; i++)
                {
                    var a = atm.SampleAltitude(i * passo);
                    w.Write((double)a.AirPressure);
                    w.Write((double)a.AirDensity);
                }
                w.Flush();
                Enfileirar("atmosfera", m.ToArray());
            }
        }

        /// <summary>
        /// Each engine's real size as the game draws it: the part mesh bounds (MeshFilter), without plume, smoke and
        /// flame, in the part's own axes and in meters (part rotation, no scale). id, xmin, xmax, ymin, ymax, zmin, zmax.
        /// The vehicle view used to estimate the bell from the tinker parameters and the engines came out small.
        /// </summary>
        public void EnviarGeometriaMotores(ICraftScript craft)
        {
            var motores = new List<Assets.Scripts.Craft.Parts.Modifiers.Propulsion.RocketEngineScript>();
            craft.GetComponentsInCraft(motores);
            var linhas = new List<KeyValuePair<int, float[]>>();
            foreach (var mo in motores)
            {
                var ps = mo.PartScript;
                if (ps == null || ps.Disconnected) continue;
                Transform pt = ps.Transform;
                Quaternion inv = Quaternion.Inverse(pt.rotation);
                var min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
                var max = new Vector3(float.MinValue, float.MinValue, float.MinValue);
                foreach (var mf in pt.GetComponentsInChildren<MeshFilter>(false))
                {
                    if (mf.sharedMesh == null) continue;
                    if (EhJato(mf.transform, pt)) continue;
                    var r = mf.GetComponent<Renderer>();
                    if (r == null || !r.enabled) continue;
                    Bounds b = mf.sharedMesh.bounds;
                    for (int i = 0; i < 8; i++)
                    {
                        var c = new Vector3((i & 1) == 0 ? b.min.x : b.max.x, (i & 2) == 0 ? b.min.y : b.max.y, (i & 4) == 0 ? b.min.z : b.max.z);
                        Vector3 local = inv * (mf.transform.TransformPoint(c) - pt.position);
                        min = Vector3.Min(min, local);
                        max = Vector3.Max(max, local);
                    }
                }
                if (min.x > max.x) continue;
                linhas.Add(new KeyValuePair<int, float[]>(ps.Data.Id, new[] { min.x, max.x, min.y, max.y, min.z, max.z }));
            }
            using (var m = new MemoryStream(32 * linhas.Count + 4))
            using (var w = new BinaryWriter(m))
            {
                w.Write(linhas.Count);
                foreach (var l in linhas) { w.Write(l.Key); foreach (float f in l.Value) w.Write(f); }
                w.Flush();
                Enfileirar("motores", m.ToArray());
            }
        }

        /// <summary>Plume, flame or smoke mesh (the name of some parent up to the part says so).</summary>
        private static bool EhJato(Transform t, Transform parada)
        {
            for (var x = t; x != null && x != parada; x = x.parent)
            {
                string n = x.name.ToLowerInvariant();
                if (n.Contains("exhaust") || n.Contains("flame") || n.Contains("smoke") || n.Contains("plume") || n.Contains("shock")) return true;
            }
            return false;
        }

        private readonly List<Assets.Scripts.Craft.Parts.Modifiers.ReactionControlNozzleScript> _bicosRcs = new List<Assets.Scripts.Craft.Parts.Modifiers.ReactionControlNozzleScript>();
        private ICraftScript _bicosDe;
        private int _bicosPecas = -1;

        /// <summary>
        /// Telemetry of each RCS nozzle (the game's ReactionControlNozzleScript): id, multidirectional, active, Power
        /// and current thrust in real N (the game uses scaled N), nozzle throttle (what the game computed from the
        /// inputs), position and the part's "up" axis in center-of-mass axes (a simple jet leaves along −up).
        /// </summary>
        public void EnviarRcs(ICraftScript craft, Func<int, float> aplicadoPorNos = null)
        {
            // The component search walks the whole vehicle: redo it only when the vehicle changes.
            int pecas = craft.Data.Assembly.Parts.Count;
            if (!ReferenceEquals(_bicosDe, craft) || pecas != _bicosPecas || _bicosRcs.Exists(b => b == null))
            {
                _bicosRcs.Clear();
                craft.GetComponentsInCraft(_bicosRcs);
                _bicosDe = craft;
                _bicosPecas = pecas;
            }
            var bicos = _bicosRcs;
            Transform cg = craft.CenterOfMass;
            using (var m = new MemoryStream(64 * bicos.Count + 4))
            using (var w = new BinaryWriter(m))
            {
                w.Write(bicos.Count);
                foreach (var b in bicos)
                {
                    var ps = b.PartScript;
                    bool ok = ps != null && !ps.Disconnected;
                    w.Write(ok ? ps.Data.Id : -1);
                    w.Write(b.Data.MultiDirection);
                    w.Write(b.IsActive);
                    float nosso = ok && aplicadoPorNos != null ? aplicadoPorNos(ps.Data.Id) : 0f;
                    w.Write(b.Data.Power / ModApi.Constants.MassScale);
                    w.Write(Math.Max(b.CurrentThrust, nosso * b.Data.Power) / ModApi.Constants.MassScale);
                    w.Write(Math.Max(b.RcnThrottle, nosso));
                    Vector3 pos = ok ? cg.InverseTransformPoint(ps.Transform.position) : Vector3.zero;
                    Vector3 up = ok ? cg.InverseTransformDirection(ps.Transform.up) : Vector3.zero;
                    w.Write(pos.x); w.Write(pos.y); w.Write(pos.z);
                    w.Write(up.x); w.Write(up.y); w.Write(up.z);
                }
                w.Flush();
                EnfileirarEmFundo("rcs", m.ToArray());
            }
        }

        /// <summary>
        /// Impulse of each decoupler, by the same formula as the game's DetacherScript.Detach: at each target attach
        /// point with a physical joint, J = 5000 · part mass (scaled kg; 1 in version 1) · Force · 0.01, along the
        /// point's axis. The decoupler body gets +J and the other side −J. The vector sum goes out in center-of-mass
        /// axes, in scaled N·s (the same scale as the part masses), per part id: id, joints, Jx, Jy, Jz.
        /// </summary>
        public void EnviarSeparadores(ICraftScript craft)
        {
            var scripts = new List<Assets.Scripts.Craft.Parts.Modifiers.DetacherScript>();
            craft.GetComponentsInCraft(scripts);
            Transform cg = craft.CenterOfMass;
            using (var m = new MemoryStream(64 * scripts.Count + 4))
            using (var w = new BinaryWriter(m))
            {
                w.Write(scripts.Count);
                foreach (var d in scripts)
                {
                    var ps = d.PartScript;
                    int juntas = 0;
                    Vector3 total = Vector3.zero;
                    if (ps != null && !ps.Disconnected)
                    {
                        float j = 5000f * (d.Data.Version == 1 ? 1f : ps.Data.Mass) * d.Data.Force * 0.01f;
                        foreach (var ponto in ps.Data.AttachPoints)
                        {
                            if (!d.Data.TargetAttachPointNames.Contains(ponto.Name)) continue;
                            foreach (var conexao in ponto.PartConnections)
                            {
                                if (!conexao.IsPhysicsJoint) continue;
                                juntas++;
                                total += j * ps.Transform.TransformDirection(Quaternion.Euler(ponto.Rotation) * -Vector3.forward);
                            }
                        }
                    }
                    Vector3 local = cg.InverseTransformDirection(total);
                    w.Write(ps != null ? ps.Data.Id : -1);
                    w.Write(juntas);
                    w.Write(local.x); w.Write(local.y); w.Write(local.z);
                }
                w.Flush();
                Enfileirar("separadores", m.ToArray());
            }
        }

        // Full XML of the vehicle, generated once: every stage change is derived from it on a background thread.
        private volatile PodaDoCraft _poda;
        private ICraftScript _craftBase;

        /// <summary>
        /// XML of the flying craft. Positions are relative to a frame with +Y toward the nose (the editor convention),
        /// or a rocket in flight lies on its side in the XML.
        /// CraftData.GenerateXml costs 170 to 270 ms in the physics step on a 2000 to 2800 part rocket, so it runs once
        /// per vehicle. On stage changes the physics step only takes a snapshot (pose of each part, activation,
        /// damage, connections, bodies; under 2 ms) and a background thread builds the current XML from the base one:
        /// parts and connections that no longer exist are dropped, and every remaining part gets its current pose,
        /// articulated or not. New parts or connections (docking), a changed command pod, a broken rigid body or
        /// another vehicle: GenerateXml again.
        /// </summary>
        public void EnviarCraft(ICraftScript craft)
        {
            Transform cg = craft.CenterOfMass;
            Vector3 refPos = craft.Transform.position;
            Quaternion refRot = Quaternion.LookRotation(-cg.up, cg.forward);
            var retrato = RetratoDoCraft.Tirar(craft, refPos, refRot);
            uint id = _proximoId++;

            var poda = _poda;
            if (poda != null && retrato != null && ReferenceEquals(_craftBase, craft) && poda.Cobre(retrato))
            {
                System.Threading.Tasks.Task.Run(() =>
                {
                    try { Enfileirar("craft", id, Encoding.UTF8.GetBytes(poda.Gerar(retrato).ToString())); }
                    catch (Exception ex) { Debug.LogWarning("Juno Bridge: craft XML (from base) failed: " + ex.GetType().Name + ": " + ex.Message); }
                });
                return;
            }

            var referencia = new GameObject("JunoBridge_ReferenciaCraft");
            try
            {
                referencia.transform.SetPositionAndRotation(refPos, refRot);
                var xml = craft.Data.GenerateXml(referencia.transform, false, false);
                _poda = null;
                _craftBase = craft;
                System.Threading.Tasks.Task.Run(() =>
                {
                    try { Enfileirar("craft", id, Encoding.UTF8.GetBytes(xml.ToString())); }
                    catch (Exception ex) { Debug.LogWarning("Juno Bridge: craft XML failed: " + ex.GetType().Name + ": " + ex.Message); }
                    try { if (retrato != null && ReferenceEquals(_craftBase, craft)) _poda = new PodaDoCraft(xml, retrato); }
                    catch (Exception ex) { Debug.LogWarning("Juno Bridge: craft base failed: " + ex.GetType().Name + ": " + ex.Message); }
                });
            }
            finally
            {
                UnityEngine.Object.Destroy(referencia);
            }
        }
    }

    /// <summary>
    /// Planet height map on a 1° grid (360 × 180), sampled in batches with the game's terrain generator.
    /// Format (before gzip): width u16, height u16, sea level f32, has water u8, radius f64,
    /// then one int16 per cell (meters above sea level, clamped), rows from +90° to −90°, columns from −180° to +180°.
    /// </summary>
    public class MapaPlaneta
    {
        private const int Largura = 360, Altura = 180, AmostrasPorPasso = 2400;
        private IPlanetNode _planeta;
        private short[] _alturas;
        private int _indice;

        public string Planeta { get; private set; } = "";

        public bool EmAndamento => _alturas != null;

        public void Iniciar(IPlanetNode planeta)
        {
            if (planeta?.TerrainGenerator == null) return;
            _planeta = planeta;
            _alturas = new short[Largura * Altura];
            _indice = 0;
            Planeta = planeta.PlanetData.Name;
        }

        /// <summary>Samples one batch; returns the finished file when it is done.</summary>
        public byte[] Passo()
        {
            if (_alturas == null) return null;
            var gerador = _planeta.TerrainGenerator;
            float mar = _planeta.PlanetData.SeaLevel;
            int fim = Math.Min(_indice + AmostrasPorPasso, _alturas.Length);
            for (; _indice < fim; _indice++)
            {
                int linha = _indice / Largura, coluna = _indice % Largura;
                double lat = (89.5 - linha) * Math.PI / 180;
                double lon = (-179.5 + coluna) * Math.PI / 180;
                // Same surface vector as PlanetNode.GetSurfacePosition.
                var v = new Vector3d(Math.Cos(lat) * Math.Sin(-lon), Math.Sin(lat), Math.Cos(lat) * Math.Cos(-lon));
                double h = gerador.GetHeight(v) - mar;
                _alturas[_indice] = (short)Math.Max(short.MinValue, Math.Min(short.MaxValue, Math.Round(h)));
            }
            if (_indice < _alturas.Length) return null;

            using (var m = new MemoryStream(_alturas.Length * 2 + 32))
            using (var w = new BinaryWriter(m))
            {
                w.Write((ushort)Largura); w.Write((ushort)Altura); w.Write(mar);
                w.Write((byte)(_planeta.PlanetData.HasWater ? 1 : 0)); w.Write(_planeta.PlanetData.Radius);
                foreach (short a in _alturas) w.Write(a);
                _alturas = null;
                return m.ToArray();
            }
        }
    }
}
