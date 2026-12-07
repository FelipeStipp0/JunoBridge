namespace JunoControl2.Ponte
{
    using System.Collections.Generic;
    using Assets.Scripts.Craft.Fuel;
    using Assets.Scripts.Craft.Parts.Modifiers;
    using JunoControl2.Protocolo;
    using ModApi.Craft;
    using ModApi.Craft.Parts;

    /// <summary>
    /// Reads the craft's fuel sources (ICraftScript.FuelSources): each CraftFuelSource joins the connected tanks
    /// of one fuel. Mass = TotalFuel · Density, the same formula as the engine's RemainingFuel.
    /// Batteries and sources without a density are left out.
    /// </summary>
    public class LeitorDeTanques
    {
        private readonly List<FonteCombustivel> _fontes = new List<FonteCombustivel>();

        public List<FonteCombustivel> Fontes => _fontes;

        /// <summary>Source id to match against the engine; −1 with no source.</summary>
        /// <remarks>
        /// A mixture liquid engine (LOX/RP1, LOX/LH2) draws through a MixtureFuelSource, which wraps the mixture-tank
        /// source and the separate fuel and oxidizer sources: the first CraftFuelSource inside is the one that counts.
        /// </remarks>
        public static int IdDe(IFuelSource fonte)
        {
            if (fonte is CraftFuelSource c) return c.Id;
            if (fonte is MixtureFuelSource mistura)
                foreach (var dentro in mistura.ConstituentSources)
                    if (dentro is CraftFuelSource cc) return cc.Id;
            return -1;
        }

        public void Atualizar(ICraftScript craft)
        {
            _fontes.Clear();
            var lista = craft?.FuelSources?.FuelSources;
            if (lista == null) return;
            foreach (var fonte in lista)
            {
                if (fonte == null || fonte.IsDestroyed || fonte.FuelType == null) continue;
                double densidade = fonte.FuelType.Density;
                if (densidade <= 0 || fonte.FuelType == ModApi.Craft.Propulsion.FuelType.Battery) continue;
                var f = new FonteCombustivel
                {
                    Id = IdDe(fonte),
                    Tipo = fonte.FuelType.Id ?? "",
                    Massa = fonte.TotalFuel * densidade,
                    Capacidade = fonte.TotalCapacity * densidade,
                };
                if (fonte is CraftFuelSource c)
                    foreach (var t in c.Sources)
                        if (t is FuelTankScript tanque && tanque.PartScript != null && !tanque.PartScript.Disconnected)
                            f.Pecas.Add(tanque.PartScript.Data.Id);
                _fontes.Add(f);
            }
        }
    }
}
