namespace JunoBridge
{
    using System.Collections.Generic;
    using System.Globalization;
    using System.Linq;
    using System.Xml.Linq;
    using ModApi.Craft;
    using UnityEngine;

    /// <summary>
    /// Vehicle snapshot taken on the main thread: cheap reads only (pose of each part, activation, damage, connections, bodies).
    /// </summary>
    public class RetratoDoCraft
    {
        public struct Peca
        {
            public Vector3 Pos;
            public Quaternion Rot;
            public bool Ativada, JaAtivada;
            public float Dano;
            public int? Comando;
        }

        public readonly Dictionary<int, Peca> Pecas = new Dictionary<int, Peca>();
        public readonly HashSet<long> Conexoes = new HashSet<long>();
        public readonly List<int[]> Corpos = new List<int[]>();
        public Vector3 RefPos;
        public Quaternion RefRot;

        public static long Par(int a, int b) => ((long)a << 32) | (uint)b;

        /// <summary>Null when a part has no transform (then only GenerateXml will do).</summary>
        public static RetratoDoCraft Tirar(ICraftScript craft, Vector3 refPos, Quaternion refRot)
        {
            var r = new RetratoDoCraft { RefPos = refPos, RefRot = refRot };
            var assembly = craft.Data.Assembly;
            foreach (var p in assembly.Parts)
            {
                var t = p.PartScript?.Transform;
                if (t == null) return null;
                r.Pecas[p.Id] = new Peca { Pos = t.position, Rot = t.rotation, Ativada = p.Activated, JaAtivada = p.PreviouslyActivated, Dano = p.Damage, Comando = p.CommandPodId };
            }
            foreach (var c in assembly.PartConnections)
                if (c.PartA != null && c.PartB != null) r.Conexoes.Add(Par(c.PartA.Id, c.PartB.Id));
            foreach (var b in assembly.Bodies)
            {
                if (b == null || b.IsDestroyed || b.Parts == null || b.Parts.Count == 0) continue;
                var ids = new int[b.Parts.Count];
                for (int i = 0; i < ids.Length; i++) ids[i] = b.Parts[i].Id;
                r.Corpos.Add(ids);
            }
            return r;
        }
    }

    /// <summary>
    /// Current craft built from the full XML generated earlier, without reading the game: runs off the main thread.
    /// Each part keeps its XML pose in its own transform's space, so articulated parts (pad arms, rotors, pistons)
    /// come out in their current pose. The base XML is never modified.
    /// </summary>
    public class PodaDoCraft
    {
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        private readonly XElement _base;
        private readonly RetratoDoCraft _retratoBase;
        private readonly Dictionary<int, Vector3> _posLocal = new Dictionary<int, Vector3>();
        private readonly Dictionary<int, Quaternion> _rotLocal = new Dictionary<int, Quaternion>();
        private readonly HashSet<long> _conexoesBase = new HashSet<long>();
        private readonly Dictionary<int, int> _corpoDaPeca = new Dictionary<int, int>();

        /// <summary>Builds the base (background thread): XML pose of each part in its own transform's space.</summary>
        public PodaDoCraft(XElement baseXml, RetratoDoCraft retrato)
        {
            _base = baseXml;
            _retratoBase = retrato;
            var assembly = baseXml.Element("Assembly");
            foreach (var e in assembly.Element("Parts").Elements("Part"))
            {
                int id = Inteiro(e, "id");
                if (!retrato.Pecas.TryGetValue(id, out var p)) continue;
                if (LerVetor(e, "position", out var pos))
                    _posLocal[id] = Quaternion.Inverse(p.Rot) * (retrato.RefPos + retrato.RefRot * pos - p.Pos);
                if (LerVetor(e, "rotation", out var rot))
                    _rotLocal[id] = Quaternion.Inverse(p.Rot) * retrato.RefRot * Quaternion.Euler(rot);
            }
            foreach (var e in assembly.Element("Connections").Elements())
                _conexoesBase.Add(RetratoDoCraft.Par(Inteiro(e, "partA"), Inteiro(e, "partB")));
            int corpo = 0;
            foreach (var e in assembly.Element("Bodies").Elements())
            {
                foreach (var t in ((string)e.Attribute("partIds") ?? "").Split(','))
                    if (int.TryParse(t, NumberStyles.Integer, Inv, out int i)) _corpoDaPeca[i] = corpo;
                corpo++;
            }
        }

        /// <summary>
        /// The base covers the current vehicle (physics step, under 1 ms): no new part or connection (docking), every
        /// part keeps its command pod, and every current rigid body is a whole body of the base.
        /// Otherwise (docking, destroyed pod, broken structure) GenerateXml is used.
        /// </summary>
        public bool Cobre(RetratoDoCraft agora)
        {
            foreach (var kv in agora.Pecas)
                if (!_retratoBase.Pecas.TryGetValue(kv.Key, out var p) || p.Comando != kv.Value.Comando) return false;
            foreach (long c in agora.Conexoes) if (!_conexoesBase.Contains(c)) return false;
            var usados = new HashSet<int>();
            foreach (var ids in agora.Corpos)
            {
                if (!_corpoDaPeca.TryGetValue(ids[0], out int corpo) || !usados.Add(corpo)) return false;
                for (int i = 1; i < ids.Length; i++)
                    if (!_corpoDaPeca.TryGetValue(ids[i], out int c) || c != corpo) return false;
            }
            return true;
        }

        public XElement Gerar(RetratoDoCraft agora)
        {
            Quaternion refInv = Quaternion.Inverse(agora.RefRot);
            var raiz = new XElement(_base.Name, _base.Attributes());
            foreach (var filho in _base.Elements())
            {
                if (filho.Name != "Assembly") { raiz.Add(new XElement(filho)); continue; }
                var assembly = new XElement(filho.Name, filho.Attributes());
                foreach (var lista in filho.Elements())
                {
                    var nova = new XElement(lista.Name, lista.Attributes());
                    foreach (var e in lista.Elements())
                    {
                        XElement copia;
                        switch (lista.Name.LocalName)
                        {
                            case "Parts":
                            {
                                int id = Inteiro(e, "id");
                                if (!agora.Pecas.TryGetValue(id, out var p)) continue;
                                copia = new XElement(e);
                                if (_posLocal.TryGetValue(id, out var pl))
                                    copia.SetAttributeValue("position", Texto(refInv * (p.Pos + p.Rot * pl - agora.RefPos)));
                                if (_rotLocal.TryGetValue(id, out var rl))
                                    copia.SetAttributeValue("rotation", Euler(refInv * p.Rot * rl));
                                if (copia.Attribute("activated") != null) copia.SetAttributeValue("activated", p.Ativada ? "true" : "false");
                                if (copia.Attribute("damage") != null) copia.SetAttributeValue("damage", p.Dano.ToString("R", Inv));
                                if (copia.Attribute("previouslyActivated") != null) copia.SetAttributeValue("previouslyActivated", p.JaAtivada ? "true" : "false");
                                break;
                            }
                            case "Connections":
                                if (!agora.Conexoes.Contains(RetratoDoCraft.Par(Inteiro(e, "partA"), Inteiro(e, "partB")))) continue;
                                copia = new XElement(e);
                                break;
                            case "Collisions":
                                if (!agora.Pecas.ContainsKey(Inteiro(e, "partA")) || !agora.Pecas.ContainsKey(Inteiro(e, "partB"))) continue;
                                copia = new XElement(e);
                                break;
                            case "Bodies":
                                copia = Corpo(e, agora, refInv);
                                if (copia == null) continue;
                                break;
                            default:
                                copia = new XElement(e);
                                break;
                        }
                        nova.Add(copia);
                    }
                    assembly.Add(nova);
                }
                raiz.Add(assembly);
            }
            return raiz;
        }

        /// <summary>Body: only the remaining parts; its pose follows the first of them (a body is rigid).</summary>
        private XElement Corpo(XElement e, RetratoDoCraft agora, Quaternion refInv)
        {
            var ids = ((string)e.Attribute("partIds") ?? "").Split(',')
                .Select(t => int.TryParse(t, NumberStyles.Integer, Inv, out int i) ? i : int.MinValue)
                .Where(agora.Pecas.ContainsKey).ToList();
            if (ids.Count == 0) return null;
            var copia = new XElement(e);
            copia.SetAttributeValue("partIds", string.Join(",", ids));
            if (!_retratoBase.Pecas.TryGetValue(ids[0], out var p0)) return copia;
            var p1 = agora.Pecas[ids[0]];
            var b = _retratoBase;
            if (LerVetor(e, "position", out var pos))
            {
                Vector3 mundo0 = b.RefPos + b.RefRot * pos;
                Vector3 mundo1 = p1.Pos + p1.Rot * (Quaternion.Inverse(p0.Rot) * (mundo0 - p0.Pos));
                copia.SetAttributeValue("position", Texto(refInv * (mundo1 - agora.RefPos)));
            }
            if (LerVetor(e, "rotation", out var rot))
                copia.SetAttributeValue("rotation", Euler(refInv * p1.Rot * Quaternion.Inverse(p0.Rot) * b.RefRot * Quaternion.Euler(rot)));
            return copia;
        }

        private static int Inteiro(XElement e, string nome)
        {
            var a = (string)e.Attribute(nome);
            return a != null && int.TryParse(a, NumberStyles.Integer, Inv, out int v) ? v : int.MinValue;
        }

        private static string Euler(Quaternion q)
        {
            Vector3 g = q.eulerAngles;
            return Texto(new Vector3(Assinado(g.x), Assinado(g.y), Assinado(g.z)));
        }

        private static float Assinado(float graus) => graus > 180f ? graus - 360f : graus;

        private static bool LerVetor(XElement e, string nome, out Vector3 v)
        {
            v = default;
            var a = (string)e.Attribute(nome);
            if (a == null) return false;
            var p = a.Split(',');
            if (p.Length != 3) return false;
            if (!float.TryParse(p[0], NumberStyles.Float, Inv, out v.x)) return false;
            if (!float.TryParse(p[1], NumberStyles.Float, Inv, out v.y)) return false;
            return float.TryParse(p[2], NumberStyles.Float, Inv, out v.z);
        }

        private static string Texto(Vector3 v) =>
            v.x.ToString(Inv) + "," + v.y.ToString(Inv) + "," + v.z.ToString(Inv);
    }
}
