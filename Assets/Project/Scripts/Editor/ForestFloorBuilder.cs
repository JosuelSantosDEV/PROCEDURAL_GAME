using System.IO;
using PROCEDURAL_GAME.World;
using UnityEditor;
using UnityEngine;

namespace PROCEDURAL_GAME.EditorTools
{
    /// <summary>
    /// Menu PROCEDURAL_GAME > Ground > Set Up Forest Floor (também chamado pelo Create Procedural World): traz a textura forest_floor do
    /// PolyHaven para a pasta de chão (o GroundTexturePostprocessor a importa: repetição, 512 px + ASTC 6x6 no celular), gera o mapa de
    /// normal dela (Qualidade do solo) e a liga como textura ALTERNADA da camada de chão leaves_forest_ground da Floresta_01: na zona de
    /// outono o chão alterna em manchas grandes entre folhas e chão de floresta (BiomeProfile.groundAlternate*). Idempotente: campos já
    /// preenchidos ficam como estão. Rugosidade e deslocamento do PolyHaven não são usados (o shader não tem especular; deslocamento é caro).
    /// </summary>
    public static class ForestFloorBuilder
    {
        private const string Source = "Assets/PolyHaven/forest_floor_1k/textures/forest_floor_diff_1k.jpg";
        private const string Target = "Assets/Project/Textures/Ground/forest_floor.jpg";
        private const string BiomePath = "Assets/Project/Biomes/Floresta_01.asset";
        private const string BaseTextureName = "leaves_forest_ground";

        [MenuItem("PROCEDURAL_GAME/Ground/Set Up Forest Floor (Floresta_01)")]
        public static void Run()
        {
            BiomeProfile biome = AssetDatabase.LoadAssetAtPath<BiomeProfile>(BiomePath);
            if (biome == null)
            {
                Debug.LogWarning($"Bioma '{BiomePath}' não encontrado.");
                return;
            }

            EnsureForestFloor(biome);
        }

        public static void EnsureForestFloor(BiomeProfile biome)
        {
            if (biome == null || biome.groundLayers == null) return;

            int index = -1;
            for (int i = 0; i < biome.groundLayers.Length; i++)
            {
                if (biome.groundLayers[i].albedo != null && biome.groundLayers[i].albedo.name == BaseTextureName) index = i;
            }

            if (index < 0)
            {
                Debug.LogWarning($"Chão de floresta: '{biome.name}' não tem camada com '{BaseTextureName}'; nada a alternar.");
                return;
            }

            Texture2D albedo = ImportTexture();
            if (albedo == null) return;

            Texture2D normal = GroundNormalMapBuilder.EnsureNormal(albedo.name);

            BiomeProfile.GroundLayer layer = biome.groundLayers[index];
            bool changed = false;
            if (layer.alternateAlbedo == null)
            {
                layer.alternateAlbedo = albedo;
                changed = true;
            }

            if (layer.alternateNormal == null && normal != null && layer.alternateAlbedo == albedo)
            {
                layer.alternateNormal = normal;
                changed = true;
            }

            if (changed)
            {
                biome.groundLayers[index] = layer;
                EditorUtility.SetDirty(biome);
                AssetDatabase.SaveAssets();
            }

            Debug.Log($"Chão de floresta: '{biome.name}', zona {layer.zoneId}: {BaseTextureName} alternando com {(layer.alternateAlbedo != null ? layer.alternateAlbedo.name : "nada")} " +
                      $"(normal {(layer.alternateNormal != null ? layer.alternateNormal.name : "nenhum")}), manchas de ~{biome.groundAlternateMeters:0} m, " +
                      $"{biome.groundAlternateShare:P0} da zona.");
        }

        // Copia a textura de cor para a pasta de chão (só na primeira vez).
        private static Texture2D ImportTexture()
        {
            Texture2D existing = AssetDatabase.LoadAssetAtPath<Texture2D>(Target);
            if (existing != null) return existing;

            if (!File.Exists(Source))
            {
                Debug.LogWarning($"Chão de floresta: '{Source}' não encontrado.");
                return null;
            }

            if (!AssetDatabase.CopyAsset(Source, Target))
            {
                Debug.LogWarning($"Chão de floresta: não foi possível copiar '{Source}' para '{Target}'.");
                return null;
            }

            AssetDatabase.ImportAsset(Target, ImportAssetOptions.ForceUpdate);
            return AssetDatabase.LoadAssetAtPath<Texture2D>(Target);
        }
    }
}
