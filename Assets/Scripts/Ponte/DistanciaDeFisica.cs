namespace JunoControl2.Ponte
{
    using ModApi.Common;
    using UnityEngine;

    /// <summary>
    /// The game's physics distance (Settings, Physics Distance, 1 to 10 km on screen) requested by the controller:
    /// during ascent the tracking cameras stay on the pad, which leaves physics a few km from the rocket. The 10 km
    /// cap is only the screen's; the game applies the value immediately (physics load and unload by distance). −1
    /// restores the value the player had, stored on the first request.
    /// </summary>
    public class DistanciaDeFisica
    {
        private int? _original;
        private int _aplicada;

        public void Aplicar(int pedida)
        {
            if (pedida == 0 || pedida == _aplicada) return;
            var ajuste = Game.Instance?.QualitySettings?.Physics?.PhysicsDistance;
            if (ajuste == null) return;
            if (pedida < 0)
            {
                if (_original.HasValue) ajuste.UpdateAndCommit(_original.Value);
                Debug.Log("Juno Bridge: physics distance restored to " + ajuste.Value + " km.");
                _original = null;
                _aplicada = pedida;
                return;
            }
            if (!_original.HasValue) _original = ajuste.Value;
            ajuste.UpdateAndCommit(pedida);
            _aplicada = pedida;
            Debug.Log("Juno Bridge: physics distance " + ajuste.Value + " km (was " + _original + " km).");
        }
    }
}
