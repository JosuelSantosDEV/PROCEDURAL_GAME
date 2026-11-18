using UnityEngine;

namespace PROCEDURAL_GAME.World
{
    /// <summary>
    /// Quanto está de noite agora: 0 = dia (sol na intensidade do bioma) … 1 = noite (sol apagado). Escuridão = quanto o sol está abaixo do
    /// sol de dia do bioma; o NOITE (TESTE) do DEV e o futuro ciclo de dia e noite mexem no sol, então funciona com os dois.
    /// Calculado no máximo uma vez por frame (vários inimigos consultam). Antes vivia no NightVignette, que foi removido.
    /// </summary>
    public static class NightLevel
    {
        private static Light sun;
        private static WorldGenerator world;
        private static int computedFrame = -1;
        private static float amount;

        public static float Amount
        {
            get
            {
                if (computedFrame == Time.frameCount) return amount;
                computedFrame = Time.frameCount;

                if (sun == null) sun = FindSun();
                if (world == null) world = Object.FindObjectOfType<WorldGenerator>();

                float day = world != null && world.Biome != null ? Mathf.Max(0.0001f, world.Biome.lightIntensity) : 1f;
                amount = sun != null ? 1f - Mathf.Clamp01(sun.intensity / day) : 0f;
                return amount;
            }
        }

        private static Light FindSun()
        {
            if (RenderSettings.sun != null) return RenderSettings.sun;

            foreach (Light light in Object.FindObjectsOfType<Light>())
            {
                if (light.type == LightType.Directional) return light;
            }

            return null;
        }
    }
}
