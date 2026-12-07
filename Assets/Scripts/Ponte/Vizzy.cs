namespace JunoControl2.Ponte
{
    using System.Collections.Generic;
    using System.Reflection;
    using Assets.Scripts.Craft.Parts.Modifiers;
    using ModApi.Craft;

    /// <summary>
    /// Stops the craft's Vizzy programs when the external controller takes over: flight control is ours.
    /// FlightProgramScript.FlightUpdate does nothing with _process null; the saved craft does not change.
    /// </summary>
    public static class Vizzy
    {
        private static readonly FieldInfo CampoProcesso =
            typeof(FlightProgramScript).GetField("_process", BindingFlags.Instance | BindingFlags.NonPublic);

        public static bool Disponivel => CampoProcesso != null;

        /// <summary>Returns how many running programs were stopped.</summary>
        public static int Desligar(ICraftScript craft)
        {
            if (CampoProcesso == null || craft == null) return 0;
            var programas = new List<FlightProgramScript>();
            craft.GetComponentsInCraft(programas);
            int parados = 0;
            foreach (var p in programas)
            {
                if (p == null || CampoProcesso.GetValue(p) == null) continue;
                CampoProcesso.SetValue(p, null);
                parados++;
            }
            return parados;
        }
    }
}
