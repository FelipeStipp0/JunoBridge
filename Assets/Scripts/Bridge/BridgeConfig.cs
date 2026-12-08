namespace JunoBridge
{
    using System;
    using System.IO;
    using ModApi.Common;
    using UnityEngine;

    /// <summary>
    /// (game data)/UserData/JunoBridge/config.json. Read once, when the mod loads.
    /// Missing file: the bridge uses the default and writes the file with it, as a template.
    /// Unreadable file: the bridge uses the default and shows the cause in the first flight scene.
    /// </summary>
    [Serializable]
    public class BridgeConfig
    {
        /// <summary>
        /// IPv4 networks ("a.b.c.d/n"), besides loopback and the Tailscale range (100.64.0.0/10), from which the
        /// bridge accepts packets. Empty by default: only the same computer and Tailscale.
        /// A file that still has the old key <c>redes</c> is read when <c>networks</c> is missing or empty.
        /// </summary>
        public string[] networks = new string[0];

        [Serializable]
        class ConfigAntiga
        {
            public string[] redes = new string[0];
        }

        public static string Pasta => Path.Combine(Application.persistentDataPath, "UserData", "JunoBridge");

        public static string Arquivo => Path.Combine(Pasta, "config.json");

        /// <summary>Config file written by releases up to 1.1, before the mod was renamed.</summary>
        private static string ArquivoAntigo => Path.Combine(Application.persistentDataPath, "UserData", "JunoControl2Ponte", "config.json");

        public static BridgeConfig Atual { get; private set; }

        /// <summary>Cause of the last read failure; empty if it read the file or used the default without error.</summary>
        public static string Erro { get; private set; } = "";

        private static string _pendente;

        public static BridgeConfig Garantir()
        {
            if (Atual != null) return Atual;
            var c = new BridgeConfig();
            try
            {
                if (!File.Exists(Arquivo) && File.Exists(ArquivoAntigo))
                {
                    Directory.CreateDirectory(Pasta);
                    File.Copy(ArquivoAntigo, Arquivo);
                }
                if (File.Exists(Arquivo))
                {
                    string texto = File.ReadAllText(Arquivo);
                    JsonUtility.FromJsonOverwrite(texto, c);
                    if (c.networks == null || c.networks.Length == 0)
                    {
                        var antiga = JsonUtility.FromJson<ConfigAntiga>(texto);
                        if (antiga != null && antiga.redes != null && antiga.redes.Length > 0) c.networks = antiga.redes;
                    }
                }
                else
                {
                    Directory.CreateDirectory(Pasta);
                    File.WriteAllText(Arquivo, JsonUtility.ToJson(c, true));
                }
            }
            catch (Exception ex)
            {
                c = new BridgeConfig();
                Erro = Arquivo + ": " + ex.GetType().Name + ": " + ex.Message;
                _pendente = "Juno Bridge: config.json was not read, using defaults. " + Erro;
                Debug.LogWarning(_pendente);
            }
            if (c.networks == null) c.networks = new string[0];
            Atual = c;
            return c;
        }

        /// <summary>Flight scene loaded: shows a config read failure that happened before it.</summary>
        public static void MostrarErroPendente()
        {
            if (_pendente == null) return;
            string t = _pendente;
            _pendente = null;
            Game.Instance?.FlightScene?.FlightSceneUI?.ShowMessage(t);
        }
    }
}
