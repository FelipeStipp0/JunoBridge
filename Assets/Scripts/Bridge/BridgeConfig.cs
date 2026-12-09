namespace JunoBridge
{
    using System;
    using System.IO;
    using ModApi.Common;
    using UnityEngine;

    /// <summary>
    /// (game data)/UserData/JunoBridge/config.json. Read once, when the mod loads.
    /// Missing file: the bridge uses the default and writes the file with it, as a template.
    /// Existing file: missing settings are added and invalid intervals are corrected on load.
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

        // Periodic telemetry intervals. One step/frame sends at every update.
        public int stateUpdateIntervalSteps = 10;
        public int engineUpdateIntervalSteps = 10;
        public int massUpdateIntervalSteps = 10;
        public int rcsUpdateIntervalSteps = 10;
        public int warpStateUpdateIntervalFrames = 1;
        public float pausedStateUpdateIntervalSeconds = 0.5f;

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

        /// <summary>Cause of the last config read or migration failure; empty on success.</summary>
        public static string Erro { get; private set; } = "";

        private static string _pendente;

        public static BridgeConfig Garantir()
        {
            if (Atual != null) return Atual;
            var c = new BridgeConfig();
            bool migrate = false;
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

                    // A second read with invalid sentinel defaults detects absent or invalid settings
                    // without replacing the real defaults or changing valid user values.
                    var probe = new BridgeConfig
                    {
                        networks = null,
                        stateUpdateIntervalSteps = 0,
                        engineUpdateIntervalSteps = 0,
                        massUpdateIntervalSteps = 0,
                        rcsUpdateIntervalSteps = 0,
                        warpStateUpdateIntervalFrames = 0,
                        pausedStateUpdateIntervalSeconds = 0
                    };
                    JsonUtility.FromJsonOverwrite(texto, probe);
                    migrate = probe.networks == null ||
                        probe.stateUpdateIntervalSteps < 1 || probe.engineUpdateIntervalSteps < 1 ||
                        probe.massUpdateIntervalSteps < 1 || probe.rcsUpdateIntervalSteps < 1 ||
                        probe.warpStateUpdateIntervalFrames < 1 || InvalidPauseInterval(probe.pausedStateUpdateIntervalSeconds);
                    if (c.networks == null || c.networks.Length == 0)
                    {
                        var antiga = JsonUtility.FromJson<ConfigAntiga>(texto);
                        if (antiga != null && antiga.redes != null && antiga.redes.Length > 0)
                        {
                            c.networks = antiga.redes;
                            migrate = true;
                        }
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
                migrate = false;
                Erro = Arquivo + ": " + ex.GetType().Name + ": " + ex.Message;
                _pendente = "Juno Bridge: config.json was not read, using defaults. " + Erro;
                Debug.LogWarning(_pendente);
            }
            if (c.networks == null) c.networks = new string[0];
            c.stateUpdateIntervalSteps = Math.Max(1, c.stateUpdateIntervalSteps);
            c.engineUpdateIntervalSteps = Math.Max(1, c.engineUpdateIntervalSteps);
            c.massUpdateIntervalSteps = Math.Max(1, c.massUpdateIntervalSteps);
            c.rcsUpdateIntervalSteps = Math.Max(1, c.rcsUpdateIntervalSteps);
            c.warpStateUpdateIntervalFrames = Math.Max(1, c.warpStateUpdateIntervalFrames);
            if (InvalidPauseInterval(c.pausedStateUpdateIntervalSeconds))
                c.pausedStateUpdateIntervalSeconds = 0.5f;
            if (migrate) SaveMigratedConfig(c);
            Atual = c;
            return c;
        }

        private static bool InvalidPauseInterval(float value)
        {
            return float.IsNaN(value) || float.IsInfinity(value) || value <= 0;
        }

        private static void SaveMigratedConfig(BridgeConfig c)
        {
            string temp = Arquivo + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temp, JsonUtility.ToJson(c, true));
                // Replace only after the new file has been fully written. Keep the previous file as a backup.
                File.Replace(temp, Arquivo, Arquivo + ".bak");
            }
            catch (Exception ex)
            {
                Erro = Arquivo + ": " + ex.GetType().Name + ": " + ex.Message;
                _pendente = "Juno Bridge: config.json migration could not be saved; using the loaded settings. " + Erro;
                Debug.LogWarning(_pendente);
            }
            finally
            {
                try { if (File.Exists(temp)) File.Delete(temp); }
                catch (Exception ex) { Debug.LogWarning("Juno Bridge: temporary config cleanup failed: " + ex.Message); }
            }
        }

        /// <summary>Flight scene loaded: shows a config read or migration failure that happened before it.</summary>
        public static void MostrarErroPendente()
        {
            if (_pendente == null) return;
            string t = _pendente;
            _pendente = null;
            Game.Instance?.FlightScene?.FlightSceneUI?.ShowMessage(t);
        }
    }
}
