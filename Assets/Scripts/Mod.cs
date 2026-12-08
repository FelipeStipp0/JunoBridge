namespace Assets.Scripts
{
    using System.Globalization;
    using JunoBridge;
    using UnityEngine;
    using JogoApi = ModApi.Common.Game;

    /// <summary>
    /// Entry point of the JunoBridge mod. The game creates this instance when the mod loads.
    /// The mod is only the UDP bridge: it publishes the flight state and applies an external controller's commands.
    /// </summary>
    public class Mod : ModApi.Mods.GameMod
    {
        private Mod() : base()
        {
        }

        public static Mod Instance { get; } = GetModInstance<Mod>();

        protected override void OnModInitialized()
        {
            base.OnModInitialized();
            BridgeConfig.Garantir();
            Canal.Abrir();
            JogoApi.Instance.SceneManager.SceneLoaded += (s, e) =>
            {
                if (JogoApi.InFlightScene) { Bridge.Garantir(); BridgeConfig.MostrarErroPendente(); }
            };

            // Game console: bridge status, and text requests forwarded to the controller (Mensagem of type Pedido).
            // The Portuguese commands stay, and they still send the old words, so an existing controller keeps working.
            var console = JogoApi.Instance.DevConsole;
            console.RegisterCommand<string>("jc_bridge", Bridge.Status);
            console.RegisterCommand<string>("jc_info", Bridge.Catalogo);
            console.RegisterCommand<float, float>("jc_orbit", (km, inclinacao) => Bridge.Pedir(Linha("orbit", km, inclinacao)));
            console.RegisterCommand<float, float>("jc_orbita", (km, inclinacao) => Bridge.Pedir(Linha("orbita", km, inclinacao)));
            console.RegisterCommand<float, float>("jc_orbit_south", (km, inclinacao) => Bridge.Pedir(Linha("orbit_south", km, inclinacao)));
            console.RegisterCommand<float, float>("jc_orbita_sul", (km, inclinacao) => Bridge.Pedir(Linha("orbita_sul", km, inclinacao)));
            console.RegisterCommand("jc_abort", () => Bridge.Pedir("abort"));
            console.RegisterCommand("jc_abortar", () => Bridge.Pedir("abortar"));
            console.RegisterCommand("jc_diag", () => Bridge.Pedir("diag"));
            console.RegisterCommand<float>("jc_maxq", kpa => Bridge.Pedir(Linha("maxq", kpa)));
            console.RegisterCommand<float>("jc_maxg", g => Bridge.Pedir(Linha("maxg", g)));
            console.RegisterCommand<float>("jc_rate", grausPorSegundo => Bridge.Pedir(Linha("rate", grausPorSegundo)));
            console.RegisterCommand<float>("jc_taxa", grausPorSegundo => Bridge.Pedir(Linha("taxa", grausPorSegundo)));
            Debug.Log("Juno Bridge loaded. " + Bridge.Status());
        }

        private static string Linha(string comando, params float[] valores)
        {
            var partes = new string[valores.Length + 1];
            partes[0] = comando;
            for (int i = 0; i < valores.Length; i++) partes[i + 1] = valores[i].ToString(CultureInfo.InvariantCulture);
            return string.Join(" ", partes);
        }
    }
}
