namespace JunoControl2.Ponte
{
    using UnityEngine;

    /// <summary>
    /// The game's planet frame (pole on Y, left-handed) to orbital coordinates (pole on Z, right-handed): swaps Y and Z.
    /// </summary>
    public static class Converter
    {
        public static void ParaOrbital(Vector3d jogo, double[] destino)
        {
            destino[0] = jogo.x;
            destino[1] = jogo.z;
            destino[2] = jogo.y;
        }

        public static void Copiar(Vector3 v, double[] destino)
        {
            destino[0] = v.x;
            destino[1] = v.y;
            destino[2] = v.z;
        }

        /// <summary>Direction from the Unity world (the frame) to orbital.</summary>
        public static void FrameParaOrbital(ModApi.Craft.ICraftScript craft, Vector3 direcao, double[] destino)
        {
            ParaOrbital(craft.ReferenceFrame.FrameToPlanetVector(direcao), destino);
        }
    }
}
