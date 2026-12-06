using System.Collections.Generic;
using PROCEDURAL_GAME.Player;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace PROCEDURAL_GAME.EditorTools
{
    /// <summary>
    /// Prefab do machado (menu PROCEDURAL_GAME > Weapons > Setup Axe; também chamado pelo Setup Player Model). Modelo e texturas vieram do
    /// projeto antigo (pacote "Horror_Axe", malha de 378 triângulos); o material e o prefab do pacote não são usados.
    /// O prefab tem a ORIGEM no ponto de pegada (perto do fim do cabo) e eixos próprios: +y = do cabo para a cabeça, +z = para o gume. A
    /// malha é orientada e escalada para isso a partir dos vértices (eixo mais comprido = cabo; a ponta com a cabeça é a mais larga; o gume
    /// é o lado mais comprido da cabeça). Filhos BladeBase e BladeTip marcam a lâmina (o golpe acerta varrendo entre os dois).
    /// </summary>
    public static class AxeBuilder
    {
        private const string Folder = "Assets/Project/Weapons/Axe";
        private const string ModelPath = Folder + "/Model/SM_HRR_Axe_01.obj";
        private const string AlbedoPath = Folder + "/Textures/T_HRR_Axe_Albedo.png";
        private const string NormalPath = Folder + "/Textures/T_HRR_Axe_Normal.png";
        private const string MaterialPath = Folder + "/Axe.mat";
        private const string PrefabPath = Folder + "/Axe.prefab";

        // Comprimento real do machado (m, na escala 1 do personagem): o modelo é escalado para isto, venha em que unidade vier.
        private const float AxeLength = 0.63f;

        // Ponto de pegada a esta fração do comprimento, a partir do fim do cabo.
        private const float GripFraction = 0.14f;

        private const int TextureMaxSize = 1024;
        private const int MobileTextureMaxSize = 512;

        [MenuItem("PROCEDURAL_GAME/Weapons/Setup Axe")]
        public static GameObject Build()
        {
            if (!ConfigureModel()) return null;
            ConfigureTexture(AlbedoPath, false);
            ConfigureTexture(NormalPath, true);

            Material material = EnsureMaterial();
            Mesh mesh = LoadMesh();
            if (material == null || mesh == null)
            {
                Debug.LogError($"Machado: malha ou material não encontrados ('{ModelPath}').");
                return null;
            }

            Vector3[] vertices = mesh.vertices;
            if (vertices.Length == 0)
            {
                Debug.LogError("Machado: a malha não está legível (Read/Write).");
                return null;
            }

            MeasureFrame(vertices, out Vector3 along, out Vector3 edge, out Vector3 gripPoint, out float length, out float headStart, out float edgeReach, out float headWidth);
            float scale = AxeLength / Mathf.Max(0.0001f, length);

            // Rotação que leva os eixos do machado (y = cabo -> cabeça, z = gume) para os da malha; a malha vai com a inversa.
            Quaternion meshFromAxe = Quaternion.LookRotation(edge, along);
            Quaternion axeFromMesh = Quaternion.Inverse(meshFromAxe);

            GameObject root = new GameObject("Axe");
            try
            {
                GameObject visual = new GameObject("Mesh");
                visual.transform.SetParent(root.transform, false);
                visual.transform.localRotation = axeFromMesh;
                visual.transform.localScale = Vector3.one * scale;
                visual.transform.localPosition = axeFromMesh * (-gripPoint * scale);
                visual.AddComponent<MeshFilter>().sharedMesh = mesh;
                MeshRenderer renderer = visual.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = material;
                renderer.shadowCastingMode = ShadowCastingMode.On;
                renderer.lightProbeUsage = LightProbeUsage.Off;
                renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;

                // Lâmina: do começo da cabeça (no eixo) até a ponta do gume, no fim do machado.
                float gripAlong = length * GripFraction;
                AddMarker(root.transform, PlayerWeapon.BladeBaseName, new Vector3(0f, (headStart - gripAlong) * scale, 0f));
                AddMarker(root.transform, PlayerWeapon.BladeTipName, new Vector3(0f, (length - gripAlong) * scale, edgeReach * 0.7f * scale));

                GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
                Debug.Log($"Machado: prefab '{PrefabPath}' ({mesh.triangles.Length / 3} tri, {AxeLength:0.00} m; escala da malha {scale:0.000}; " +
                          $"cabeça a partir de {headStart / length:0.00} do comprimento, gume a {edgeReach * scale:0.00} m do eixo, largura da cabeça {headWidth * scale:0.00} m).");
                return prefab;
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        /// <summary>
        /// Eixos do machado nos vértices: o eixo mais comprido é o cabo; a ponta da cabeça é a que tem o corte transversal mais largo
        /// (último quarto); dentro da cabeça, o eixo transversal mais largo vai do contragolpe ao gume, e o gume é o lado que vai mais longe.
        /// </summary>
        private static void MeasureFrame(Vector3[] vertices, out Vector3 along, out Vector3 edge, out Vector3 gripPoint, out float length,
            out float headStart, out float edgeReach, out float headWidth)
        {
            Bounds bounds = new Bounds(vertices[0], Vector3.zero);
            foreach (Vector3 v in vertices) bounds.Encapsulate(v);

            Vector3 size = bounds.size;
            int a = size.x >= size.y && size.x >= size.z ? 0 : size.y >= size.z ? 1 : 2;
            int b = -1;
            for (int i = 0; i < 3; i++)
            {
                if (i == a) continue;
                if (b < 0 || size[i] > size[b]) b = i;
            }

            float min = bounds.min[a];
            float total = size[a];
            length = total;

            // Qual ponta tem a cabeça: a mais larga no eixo b, no último quarto de cada lado.
            float WidthNear(bool high)
            {
                float lo = float.MaxValue, hi = float.MinValue;
                foreach (Vector3 v in vertices)
                {
                    float t = (v[a] - min) / total;
                    if (high ? t < 0.75f : t > 0.25f) continue;
                    lo = Mathf.Min(lo, v[b]);
                    hi = Mathf.Max(hi, v[b]);
                }

                return hi - lo;
            }

            bool headAtMax = WidthNear(true) >= WidthNear(false);
            along = Vector3.zero;
            along[a] = headAtMax ? 1f : -1f;

            // Medidas ao longo do cabo, a partir do fim do cabo (0) até o fim da cabeça (total).
            float AlongOf(Vector3 v) => headAtMax ? v[a] - min : bounds.max[a] - v[a];

            // Centro do cabo (eixos b e c) no trecho do meio: o cabo é o eixo do machado.
            Vector3 handleCenter = Vector3.zero;
            int count = 0;
            foreach (Vector3 v in vertices)
            {
                float t = AlongOf(v) / total;
                if (t < 0.2f || t > 0.6f) continue;
                handleCenter += v;
                count++;
            }

            handleCenter = count > 0 ? handleCenter / count : bounds.center;

            // Cabeça: onde a largura em b passa de 2x a do cabo.
            float handleWidth = 0f;
            float headLo = float.MaxValue, headHi = float.MinValue;
            foreach (Vector3 v in vertices)
            {
                float t = AlongOf(v) / total;
                if (t >= 0.2f && t <= 0.6f) handleWidth = Mathf.Max(handleWidth, Mathf.Abs(v[b] - handleCenter[b]));
                if (t < 0.7f) continue;
                headLo = Mathf.Min(headLo, v[b] - handleCenter[b]);
                headHi = Mathf.Max(headHi, v[b] - handleCenter[b]);
            }

            headStart = total;
            foreach (Vector3 v in vertices)
            {
                if (Mathf.Abs(v[b] - handleCenter[b]) > Mathf.Max(0.0001f, handleWidth) * 2f) headStart = Mathf.Min(headStart, AlongOf(v));
            }

            headStart = Mathf.Clamp(headStart, total * 0.5f, total * 0.95f);
            headWidth = headHi - headLo;

            // Gume = o lado da cabeça que vai mais longe do eixo.
            bool edgePositive = headHi >= -headLo;
            edgeReach = edgePositive ? headHi : -headLo;
            edge = Vector3.zero;
            edge[b] = edgePositive ? 1f : -1f;

            // Ponto de pegada: no eixo do cabo, a GripFraction do comprimento a partir do fim do cabo.
            gripPoint = handleCenter;
            gripPoint[a] = headAtMax ? min + total * GripFraction : bounds.max[a] - total * GripFraction;
        }

        private static void AddMarker(Transform parent, string name, Vector3 localPosition)
        {
            GameObject marker = new GameObject(name);
            marker.transform.SetParent(parent, false);
            marker.transform.localPosition = localPosition;
        }

        private static bool ConfigureModel()
        {
            if (!(AssetImporter.GetAtPath(ModelPath) is ModelImporter importer))
            {
                Debug.LogError($"Machado: modelo '{ModelPath}' não encontrado (copiado do projeto antigo).");
                return false;
            }

            bool changed = false;
            foreach (KeyValuePair<AssetImporter.SourceAssetIdentifier, Object> remap in importer.GetExternalObjectMap())
            {
                importer.RemoveRemap(remap.Key);
                changed = true;
            }

            if (importer.materialImportMode != ModelImporterMaterialImportMode.None) { importer.materialImportMode = ModelImporterMaterialImportMode.None; changed = true; }
            if (!importer.isReadable) { importer.isReadable = true; changed = true; }
            if (importer.importAnimation) { importer.importAnimation = false; changed = true; }
            if (importer.animationType != ModelImporterAnimationType.None) { importer.animationType = ModelImporterAnimationType.None; changed = true; }

            if (changed) importer.SaveAndReimport();
            return true;
        }

        private static Mesh LoadMesh()
        {
            foreach (Object asset in AssetDatabase.LoadAllAssetsAtPath(ModelPath))
            {
                if (asset is Mesh mesh) return mesh;
            }

            return null;
        }

        private static void ConfigureTexture(string path, bool normal)
        {
            if (!(AssetImporter.GetAtPath(path) is TextureImporter importer)) return;

            // Só reimporta se alguma configuração mudou: reimportar à força com as mesmas configurações fazia o Unity avisar "Importer
            // generated inconsistent result" (a compressão pode sair com bytes diferentes a cada importação; inofensivo, mas poluía o Console).
            bool changed = false;
            TextureImporterType type = normal ? TextureImporterType.NormalMap : TextureImporterType.Default;
            if (importer.textureType != type) { importer.textureType = type; changed = true; }
            if (importer.maxTextureSize != TextureMaxSize) { importer.maxTextureSize = TextureMaxSize; changed = true; }
            if (!importer.mipmapEnabled) { importer.mipmapEnabled = true; changed = true; }
            if (importer.filterMode != FilterMode.Trilinear) { importer.filterMode = FilterMode.Trilinear; changed = true; }
            if (importer.anisoLevel != 2) { importer.anisoLevel = 2; changed = true; }

            foreach (string platform in new[] { "Android", "iOS" })
            {
                TextureImporterPlatformSettings settings = importer.GetPlatformTextureSettings(platform);
                if (settings.overridden && settings.maxTextureSize == MobileTextureMaxSize && settings.format == TextureImporterFormat.ASTC_6x6 &&
                    settings.compressionQuality == 50) continue;

                settings.overridden = true;
                settings.maxTextureSize = MobileTextureMaxSize;
                settings.format = TextureImporterFormat.ASTC_6x6;
                settings.compressionQuality = 50;
                importer.SetPlatformTextureSettings(settings);
                changed = true;
            }

            if (changed) importer.SaveAndReimport();
        }

        private static Material EnsureMaterial()
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Simple Lit");
            if (shader == null) return null;

            Material material = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
            if (material == null)
            {
                material = new Material(shader);
                AssetDatabase.CreateAsset(material, MaterialPath);
            }

            material.shader = shader;
            material.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>(AlbedoPath));
            material.SetColor("_BaseColor", Color.white);

            Texture2D normalMap = AssetDatabase.LoadAssetAtPath<Texture2D>(NormalPath);
            material.SetTexture("_BumpMap", normalMap);
            if (normalMap != null) material.EnableKeyword("_NORMALMAP");

            // Metal gasto: um pouco de brilho do sol e da lanterna na lâmina (material criado por script não liga a keyword sozinho).
            material.EnableKeyword("_SPECULAR_COLOR");
            material.SetFloat("_SpecularHighlights", 1f);
            material.SetColor("_SpecColor", new Color(0.3f, 0.3f, 0.3f, 1f));
            material.SetFloat("_Smoothness", 0.45f);

            EditorUtility.SetDirty(material);
            AssetDatabase.SaveAssets();
            return material;
        }
    }
}
