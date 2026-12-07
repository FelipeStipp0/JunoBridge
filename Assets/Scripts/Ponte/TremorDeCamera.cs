namespace JunoControl2.Ponte
{
    using ModApi.Common;
    using ModApi.Craft;
    using UnityEngine;

    /// <summary>
    /// The game's camera shake (Settings, Flight, Camera Shake) from the vehicle's acceleration: the game shakes the
    /// camera harder as g rises, and near the end of the core burn (4 g) the picture never stops shaking. Up to
    /// GInicio the player's value holds; by GFim it has fallen to zero; above that, no shake. Leaving the flight
    /// restores the player's value.
    /// </summary>
    public class TremorDeCamera
    {
        private const float GInicio = 2.5f, GFim = 3.5f, Passo = 0.1f;
        private float? _original;
        private float _aplicado = float.NaN;

        public void Aplicar(ICraftFlightData fd)
        {
            var ajuste = Game.Instance?.Settings?.Game?.Flight?.CameraShake;
            if (ajuste == null || fd == null) return;
            if (!_original.HasValue) _original = ajuste.Value;
            float massa = (float)fd.CurrentMass;
            float g = massa > 0 ? (float)((fd.CurrentEngineThrust / massa + fd.DragAccelerationMagnitude) / 9.80665) : 0f;
            float fator = Mathf.Clamp01((GFim - g) / (GFim - GInicio));
            float alvo = Mathf.Round(_original.Value * fator / Passo) * Passo;
            if (Mathf.Abs(alvo - _aplicado) < Passo / 2) return;
            ajuste.UpdateAndCommit(alvo);
            _aplicado = alvo;
        }

        /// <summary>Restores the player's value (end of the flight, scene change).</summary>
        public void Restaurar()
        {
            var ajuste = Game.Instance?.Settings?.Game?.Flight?.CameraShake;
            if (ajuste == null || !_original.HasValue) return;
            ajuste.UpdateAndCommit(_original.Value);
            Debug.Log("Juno Bridge: camera shake restored to " + _original.Value + ".");
            _original = null;
            _aplicado = float.NaN;
        }
    }
}
