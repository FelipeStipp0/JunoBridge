namespace JunoControl2.Ponte
{
    using System.Collections.Generic;
    using System.Text;
    using Assets.Scripts.Craft.Parts.Modifiers;
    using Assets.Scripts.Flight.GameView.Cameras;
    using UnityEngine;

    /// <summary>
    /// Camera requested by the controller: a camera part id (CameraVantage) or a game camera
    /// (−1 chase, −2 cinematic fly-by, −3 planet-aligned orbit). It switches only when the request changes; between
    /// two requests the player can change it freely.
    ///
    /// The game only registers a camera on a part of the active vehicle. Pad tracking cameras drop off the list
    /// after the pad becomes another vehicle at liftoff: a requested camera that is not on the list is searched on
    /// every vehicle in the scene and registered here. A part that no longer exists (a destroyed stage): it tries
    /// for 2 s and gives up. Each failed search writes every camera in the scene to Player.log (id, vehicle, registered).
    /// </summary>
    public class CamerasDaPonte
    {
        private int _aplicada;
        private int _pendente;
        private float _desde;
        private readonly HashSet<CameraVantageScript> _registradasAqui = new HashSet<CameraVantageScript>();

        public void Aplicar(int pedida)
        {
            if (pedida == 0 || pedida == _aplicada) return;
            if (pedida != _pendente) { _pendente = pedida; _desde = Time.realtimeSinceStartup; }
            var gerente = CameraManagerScript.Instance;
            if (gerente == null) return;
            CameraMode modo = pedida == -1 ? gerente.DefaultModes.ModeOrbitChaseView
                : pedida == -2 ? gerente.DefaultModes.ModeFlyByCinematic
                : pedida == -3 ? gerente.DefaultModes.ModeOrbitPlanetAligned
                : pedida < 0 ? gerente.DefaultModes.ModeOrbitChaseView
                : PorXml(gerente, pedida) ?? PorPosicao(gerente, pedida) ?? Procurar(gerente, pedida);
            if (modo == null && pedida > 0) modo = RegistrarDeOutroVeiculo(gerente, pedida);
            if (modo != null)
            {
                gerente.SelectCameraMode(modo, false, false);
                _aplicada = pedida;
                Debug.Log("Juno Bridge: camera " + pedida + " -> mode '" + modo.DisplayPrefix + " " + modo.Name + "', selected: " + modo.IsSelected + ".");
            }
            else if (Time.realtimeSinceStartup - _desde > 2f)
            {
                _aplicada = pedida;   // give up: do not keep asking for a camera that is gone
                Debug.Log("Juno Bridge: camera " + pedida + " not found. " + Listar(gerente));
            }
        }

        /// <summary>
        /// By XML order, the same as the C key and Vizzy ("Camera N of M"): the game registers the camera of each
        /// craft part in XML order, including ones sitting on the ground (tracking cameras, which become their own
        /// vehicles on the pad) and the pad's, and the list does not change when the pad separates at liftoff. The
        /// Nth part with a CameraVantage in the XML is the Nth custom mode on the list. Counting only parts of the
        /// active vehicle shifted the count (flight 76: 1950 went to camera 5, which is 1949).
        /// </summary>
        private static CameraMode PorXml(CameraManagerScript gerente, int id)
        {
            var ordem = OrdemDoXml();
            if (ordem == null) return null;
            int alvo = ordem.IndexOf(id);
            if (alvo < 0) return null;
            var proprios = new List<CameraMode>();
            foreach (var m in gerente.CameraModes)
                if (m?.CameraController != null && m.CameraController.IsCustom) proprios.Add(m);
            if (proprios.Count != ordem.Count)
            {
                Debug.Log("Juno Bridge: " + proprios.Count + " custom cameras in the game and " + ordem.Count + " in the XML; selection by order is not safe.");
                return null;
            }
            return proprios[alvo];
        }

        /// <summary>
        /// By position: the camera's offset from the active pod in the craft XML is compared with each camera in the
        /// scene, taken into the craft frame by the pod's rotation (the game's, undone by the XML's). It still works
        /// for a loose camera that becomes another vehicle, an id renumbered on the pad and a count that no longer
        /// matches the XML (a ground camera that fell, a part that exploded: selection by order rejected all of them,
        /// 5 Dec). A loose camera falls a few meters: the closest one wins, up to ToleranciaPosicao.
        /// </summary>
        private static CameraMode PorPosicao(CameraManagerScript gerente, int id)
        {
            var craft = ModApi.Common.Game.Instance?.FlightScene?.CraftNode?.CraftScript;
            var pod = craft?.ActiveCommandPod?.Part;
            Transform tp = pod?.PartScript?.Transform;
            string nome = craft?.CraftNode?.Name;
            if (tp == null || string.IsNullOrEmpty(nome)) return null;
            string arquivo = System.IO.Path.Combine(Application.persistentDataPath, "UserData", "CraftDesigns", nome + ".xml");
            if (!System.IO.File.Exists(arquivo)) return null;
            Vector3? camXml = null, podXml = null;
            Vector3 podRot = Vector3.zero;
            foreach (var parte in System.Xml.Linq.XDocument.Load(arquivo).Descendants("Part"))
            {
                int pid;
                if (!int.TryParse((string)parte.Attribute("id"), out pid)) continue;
                if (pid == id && parte.Element("CameraVantage") != null) camXml = Vetor((string)parte.Attribute("position"));
                if (pid == pod.Id) { podXml = Vetor((string)parte.Attribute("position")); podRot = Vetor((string)parte.Attribute("rotation")) ?? Vector3.zero; }
            }
            if (camXml == null || podXml == null) return null;
            // Craft rotation in the world: the pod's rotation in the game, undone by its rotation in the XML.
            Quaternion craftRot = tp.rotation * Quaternion.Inverse(Quaternion.Euler(podRot));
            Vector3 esperado = camXml.Value - podXml.Value;
            CameraVantageScript melhor = null;
            float menor = float.MaxValue;
            Vector3 achado = Vector3.zero;
            foreach (var v in Object.FindObjectsOfType<CameraVantageScript>())
            {
                if (v?.PartScript?.Transform == null) continue;
                Vector3 d = Quaternion.Inverse(craftRot) * (v.PartScript.Transform.position - tp.position);
                // A loose camera falls to the terrain (the pad sits on a berm: at 200 m it ends ~30 m below, at 1 km ~49 m)
                // but barely moves sideways: height is weighted one fifth.
                Vector3 dif = d - esperado;
                float erro = new Vector3(dif.x, dif.y * 0.2f, dif.z).magnitude;
                if (erro < menor) { menor = erro; melhor = v; achado = d; }
            }
            // Measured position against the XML (in the craft frame, from the pod): shows how far the loose camera
            // moved when it fell to the terrain.
            Debug.Log("Juno Bridge: camera " + id + " by position: expected " + esperado.ToString("F1") + ", closest "
                + achado.ToString("F1") + " (" + (melhor?.PartScript?.CraftScript?.CraftNode?.Name ?? "?") + "), difference "
                + menor.ToString("F1") + " m.");
            if (melhor == null || menor > ToleranciaPosicao)
            {
                Debug.Log("Juno Bridge: camera " + id + " has no position match (closest is " + menor.ToString("F1") + " m).");
                return null;
            }
            foreach (var m in gerente.CameraModes)
                if (m != null && melhor.CameraController != null && ReferenceEquals(m.CameraController, melhor.CameraController)) return m;
            // A loose camera (another vehicle on the pad) has a controller but is not on the mode list: register it here.
            var controle = gerente.RegisterCustomCameraVantage(melhor);
            foreach (var m in gerente.CameraModes)
                if (m != null && controle != null && ReferenceEquals(m.CameraController, controle)) return m;
            Debug.Log("Juno Bridge: camera " + id + " found by position (" + menor.ToString("F1") + " m) but not registered as a mode.");
            return null;
        }

        private const float ToleranciaPosicao = 30f;   // m

        private static Vector3? Vetor(string texto)
        {
            if (string.IsNullOrEmpty(texto)) return null;
            var p = texto.Split(',');
            if (p.Length != 3) return null;
            float x, y, z;
            var ci = System.Globalization.CultureInfo.InvariantCulture;
            var st = System.Globalization.NumberStyles.Float;
            if (!float.TryParse(p[0], st, ci, out x) || !float.TryParse(p[1], st, ci, out y) || !float.TryParse(p[2], st, ci, out z)) return null;
            return new Vector3(x, y, z);
        }

        private static string _xmlLido;
        private static List<int> _ordem;

        /// <summary>Ids of parts with a CameraVantage, in the active craft's XML order (CraftDesigns/NAME.xml).</summary>
        private static List<int> OrdemDoXml()
        {
            string nome = ModApi.Common.Game.Instance?.FlightScene?.CraftNode?.Name;
            if (string.IsNullOrEmpty(nome)) return null;
            string arquivo = System.IO.Path.Combine(Application.persistentDataPath, "UserData", "CraftDesigns", nome + ".xml");
            if (!System.IO.File.Exists(arquivo)) return null;
            string chave = arquivo + "|" + System.IO.File.GetLastWriteTimeUtc(arquivo).Ticks;
            if (chave == _xmlLido) return _ordem;
            var ordem = new List<int>();
            foreach (var parte in System.Xml.Linq.XDocument.Load(arquivo).Descendants("Part"))
            {
                int pid;
                if (parte.Element("CameraVantage") != null && int.TryParse((string)parte.Attribute("id"), out pid)) ordem.Add(pid);
            }
            _xmlLido = chave;
            _ordem = ordem;
            return ordem;
        }

        /// <summary>
        /// Camera on a part sitting on the ground (tracking around the pad): on the way to the pad the game splits
        /// each one into its own vehicle ("NAME-1417", "NAME-1418"...) and the part loses the XML id (it becomes 2).
        /// Craft XML cameras that are not on the active vehicle, in XML order, match those vehicles in number order.
        /// </summary>
        private static CameraMode Separada(CameraManagerScript gerente, int id)
        {
            var craft = ModApi.Common.Game.Instance?.FlightScene?.CraftNode?.CraftScript;
            string nome = craft?.CraftNode?.Name;
            if (string.IsNullOrEmpty(nome) || craft.Data?.Assembly == null) return null;
            string arquivo = System.IO.Path.Combine(Application.persistentDataPath, "UserData", "CraftDesigns", nome + ".xml");
            if (!System.IO.File.Exists(arquivo)) return null;
            var noVeiculo = new HashSet<int>();
            foreach (var p in craft.Data.Assembly.Parts) noVeiculo.Add(p.Id);
            var foraDoVeiculo = new List<int>();
            foreach (var parte in System.Xml.Linq.XDocument.Load(arquivo).Descendants("Part"))
            {
                if (parte.Element("CameraVantage") == null) continue;
                int pid;
                if (int.TryParse((string)parte.Attribute("id"), out pid) && !noVeiculo.Contains(pid)) foraDoVeiculo.Add(pid);
            }
            int k = foraDoVeiculo.IndexOf(id);
            if (k < 0) return null;
            var soltas = new List<KeyValuePair<int, CameraVantageScript>>();
            foreach (var v in Object.FindObjectsOfType<CameraVantageScript>())
            {
                string n = v?.PartScript?.CraftScript?.CraftNode?.Name;
                if (n == null || !n.StartsWith(nome + "-")) continue;
                int sufixo;
                if (int.TryParse(n.Substring(nome.Length + 1), out sufixo)) soltas.Add(new KeyValuePair<int, CameraVantageScript>(sufixo, v));
            }
            soltas.Sort((a, b) => a.Key.CompareTo(b.Key));
            // Leftovers from earlier launches come first: the newest set counts (the higher numbers).
            int inicio = soltas.Count - foraDoVeiculo.Count;
            if (inicio < 0 || inicio + k >= soltas.Count) return null;
            var alvo = soltas[inicio + k].Value;
            if (alvo.CameraController == null) gerente.RegisterCustomCameraVantage(alvo);
            foreach (var m in gerente.CameraModes)
                if (m != null && ReferenceEquals(m.CameraController, alvo.CameraController)) return m;
            return null;
        }

        private static CameraMode Procurar(CameraManagerScript gerente, int id)
        {
            // By the part itself: a camera aimed at the pod (pad tracking) replaces the controller's StaticTarget
            // with the target, and a search by StaticTarget did not find it.
            foreach (var v in Object.FindObjectsOfType<CameraVantageScript>())
            {
                if (v?.PartScript == null || v.PartScript.Data.Id != id || v.CameraController == null) continue;
                foreach (var m in gerente.CameraModes)
                    if (m != null && ReferenceEquals(m.CameraController, v.CameraController)) return m;
            }
            foreach (var m in gerente.CameraModes)
            {
                var v = m?.CameraController?.StaticTarget as CameraVantageScript;
                if (v != null && v.PartScript != null && v.PartScript.Data.Id == id) return m;
            }
            return null;
        }

        private CameraMode RegistrarDeOutroVeiculo(CameraManagerScript gerente, int id)
        {
            foreach (var v in Object.FindObjectsOfType<CameraVantageScript>())
            {
                if (v == null || v.PartScript == null || v.PartScript.Data.Id != id || _registradasAqui.Contains(v)) continue;
                var controle = gerente.RegisterCustomCameraVantage(v);
                if (controle == null) continue;
                _registradasAqui.Add(v);
                Debug.Log("Juno Bridge: camera " + id + " registered from another vehicle (" + v.PartScript.CraftScript?.CraftNode?.Name + ").");
                return Procurar(gerente, id);
            }
            return null;
        }

        private static string Listar(CameraManagerScript gerente)
        {
            var registradas = new HashSet<int>();
            foreach (var m in gerente.CameraModes)
            {
                var v = m?.CameraController?.StaticTarget as CameraVantageScript;
                if (v?.PartScript != null) registradas.Add(v.PartScript.Data.Id);
            }
            var sb = new StringBuilder("Cameras in the scene:");
            foreach (var v in Object.FindObjectsOfType<CameraVantageScript>())
            {
                if (v?.PartScript == null) continue;
                int id = v.PartScript.Data.Id;
                sb.Append(' ').Append(id).Append(" (").Append(v.PartScript.CraftScript?.CraftNode?.Name ?? "?")
                  .Append(registradas.Contains(id) ? ", registered)" : ", not on the list)");
            }
            return sb.ToString();
        }
    }
}
