using System.Collections.Generic;
using System.Linq;
using PROCEDURAL_GAME.Effects;
using UnityEditor;
using UnityEngine;

namespace PROCEDURAL_GAME.EditorTools
{
    /// <summary>
    /// Menu PROCEDURAL_GAME > Effects > Setup Blood Effects (também chamado pelo Setup Mulher Zumbi): cria/preenche
    /// Assets/Project/Resources/BloodLibrary.asset com os efeitos do pacote BloodEffectsPack (versão URP) usados no combate e ajusta SÓ
    /// as texturas que eles usam para o celular (Android/iOS: ASTC 6x6, cor e flipbooks até 1024, mapas de normal até 512; PC até 1024).
    /// Idempotente: listas já preenchidas (editadas no Inspector) ficam como estão; texturas só são reimportadas se algo mudar.
    /// Do pacote ficam de fora: a versão Built-in, as cenas de demonstração, os projetores de decal (exigiriam o Decal Renderer
    /// Feature do URP, caro em celular), as tripas e os scripts (só o BloodModifier_URP fica nos prefabs, sem custo em jogo).
    /// </summary>
    public static class BloodEffectsBuilder
    {
        private const string PackRoot = "Assets/RVFX/BloodEffectsPack/";
        private const string LibraryPath = "Assets/Project/Resources/BloodLibrary.asset";

        private static readonly string[] LightSplashPaths =
        {
            PackRoot + "1_URP/Blood/Splash/Blood_Splash_01_URP.prefab",
            PackRoot + "1_URP/Blood/Splash/Blood_Splash_02_URP.prefab",
        };

        private static readonly string[] HeavySplashPaths =
        {
            PackRoot + "1_URP/Blood/Splash/Blood_Splash_03_URP.prefab",
            PackRoot + "1_URP/Blood/Splash/Blood_Splash_04_URP.prefab",
            PackRoot + "1_URP/Blood/Splash/Blood_Splash_05_URP.prefab",
        };

        private static readonly string[] DecalPaths =
        {
            PackRoot + "1_URP/Blood/Decal/BloodDecal_01_Static_URP.prefab",
            PackRoot + "1_URP/Blood/Decal/BloodDecal_02_Static_URP.prefab",
            PackRoot + "1_URP/Blood/Decal/BloodDecal_03_Static_URP.prefab",
            PackRoot + "1_URP/Blood/Decal/BloodDecal_04_Static_URP.prefab",
        };

        // Borda da tela com desfoque (o centro fica limpo para jogar).
        private const string ScreenMaterialPath = PackRoot + "UIEffect/Material/BloodScreen_03.mat";
        private const string ScreenSpritePath = PackRoot + "UIEffect/Texture/BloodUISprite.png";

        private const int DesktopMaxSize = 1024;
        private const int MobileColorMaxSize = 1024;
        private const int MobileNormalMaxSize = 512;

        [MenuItem("PROCEDURAL_GAME/Effects/Setup Blood Effects")]
        public static void Setup()
        {
            if (!AssetDatabase.IsValidFolder(PackRoot.TrimEnd('/')))
            {
                Debug.LogWarning($"Sangue: pacote não encontrado em '{PackRoot}'. Sem sangue no combate.");
                return;
            }

            BloodLibrary library = AssetDatabase.LoadAssetAtPath<BloodLibrary>(LibraryPath);
            if (library == null)
            {
                if (!AssetDatabase.IsValidFolder("Assets/Project/Resources")) AssetDatabase.CreateFolder("Assets/Project", "Resources");
                library = ScriptableObject.CreateInstance<BloodLibrary>();
                AssetDatabase.CreateAsset(library, LibraryPath);
            }

            if (IsEmpty(library.lightSplashes)) library.lightSplashes = Load<GameObject>(LightSplashPaths);
            if (IsEmpty(library.heavySplashes)) library.heavySplashes = Load<GameObject>(HeavySplashPaths);
            if (IsEmpty(library.groundDecals)) library.groundDecals = Load<GameObject>(DecalPaths);
            if (library.screenMaterial == null) library.screenMaterial = AssetDatabase.LoadAssetAtPath<Material>(ScreenMaterialPath);
            if (library.screenSprite == null) library.screenSprite = AssetDatabase.LoadAssetAtPath<Sprite>(ScreenSpritePath);
            EditorUtility.SetDirty(library);
            AssetDatabase.SaveAssets();

            int textures = ConfigureTextures(library);

            Debug.Log($"Sangue pronto: '{LibraryPath}' com {Count(library.lightSplashes)} respingo(s) leve(s), {Count(library.heavySplashes)} pesado(s), " +
                      $"{Count(library.groundDecals)} mancha(s) de chão e sangue na tela {(library.screenMaterial != null && library.screenSprite != null ? "ligado" : "SEM material/imagem")}; " +
                      $"{textures} textura(s) do pacote ajustada(s) para o celular.");
        }

        private static bool IsEmpty(GameObject[] list) => list == null || list.Length == 0 || list.All(item => item == null);

        private static int Count(GameObject[] list) => list == null ? 0 : list.Count(item => item != null);

        private static T[] Load<T>(string[] paths) where T : Object
        {
            List<T> result = new List<T>();
            foreach (string path in paths)
            {
                T asset = AssetDatabase.LoadAssetAtPath<T>(path);
                if (asset != null) result.Add(asset);
                else Debug.LogWarning($"Sangue: '{path}' não encontrado.");
            }
            return result.ToArray();
        }

        // Só as texturas do pacote que os efeitos escolhidos usam (as outras não vão para o build).
        private static int ConfigureTextures(BloodLibrary library)
        {
            List<string> roots = new List<string>();
            void Add(Object asset)
            {
                if (asset != null) roots.Add(AssetDatabase.GetAssetPath(asset));
            }

            foreach (GameObject prefab in (library.lightSplashes ?? new GameObject[0]).Concat(library.heavySplashes ?? new GameObject[0]).Concat(library.groundDecals ?? new GameObject[0])) Add(prefab);
            Add(library.screenMaterial);
            Add(library.screenSprite);

            int changed = 0;
            foreach (string path in AssetDatabase.GetDependencies(roots.ToArray(), true))
            {
                if (!path.StartsWith(PackRoot)) continue;
                AssetImporter importer = AssetImporter.GetAtPath(path);

                if (importer is TextureImporter texture && ConfigureTexture(texture)) changed++;

                // Malha das partículas (o quadrado dos jatos): no build, partícula com malha exige a malha legível (Read/Write).
                if (importer is ModelImporter model && !model.isReadable)
                {
                    model.isReadable = true;
                    model.SaveAndReimport();
                    Debug.Log($"Sangue: Read/Write ligado em '{path}' (malha usada pelas partículas).");
                }
            }
            return changed;
        }

        private static bool ConfigureTexture(TextureImporter importer)
        {
            bool normal = importer.textureType == TextureImporterType.NormalMap || importer.assetPath.Contains("_Normal");
            bool changed = false;
            if (importer.maxTextureSize > DesktopMaxSize) { importer.maxTextureSize = DesktopMaxSize; changed = true; }

            int mobileSize = normal ? MobileNormalMaxSize : MobileColorMaxSize;
            foreach (string platform in new[] { "Android", "iOS" })
            {
                TextureImporterPlatformSettings settings = importer.GetPlatformTextureSettings(platform);
                int size = Mathf.Min(mobileSize, importer.maxTextureSize);
                if (settings.overridden && settings.maxTextureSize == size && settings.format == TextureImporterFormat.ASTC_6x6) continue;

                settings.overridden = true;
                settings.maxTextureSize = size;
                settings.format = TextureImporterFormat.ASTC_6x6;
                settings.compressionQuality = 50;
                importer.SetPlatformTextureSettings(settings);
                changed = true;
            }

            // Só reimporta se algo mudou (reimportar igual faz o Unity avisar "Importer generated inconsistent result").
            if (changed) importer.SaveAndReimport();
            return changed;
        }
    }
}
