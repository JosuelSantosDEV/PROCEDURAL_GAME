using System.Collections.Generic;
using PROCEDURAL_GAME.Player;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

namespace PROCEDURAL_GAME.EditorTools
{
    /// <summary>
    /// Capacete com lanterna na cabeça do Player (improviso): junta o capacete do pacote "Scooter helmet" e a lanterna do pacote "Flashlight"
    /// num prefab próprio (Assets/Project/Characters/Player/Gear/HeadLamp.prefab), com materiais URP Simple Lit e texturas reduzidas no
    /// celular, e liga o componente <see cref="HeadLamp"/> no Player da cena aberta. Dos pacotes só se usam as malhas e 4 texturas; os
    /// materiais, prefabs e cenas deles ficam de fora do jogo, mas os materiais deles (Standard, do pipeline antigo: rosa no URP) também
    /// são convertidos para Simple Lit, para os prefabs e as cenas de exemplo dos pacotes não aparecerem rosa no Editor.
    /// Menu PROCEDURAL_GAME > Player > Setup Head Lamp (também chamado pelo Setup Player Model). Pode rodar de novo.
    /// </summary>
    public static class HeadLampBuilder
    {
        private const string GearFolder = "Assets/Project/Characters/Player/Gear";
        private const string PrefabPath = GearFolder + "/HeadLamp.prefab";
        private const string MountMeshPath = GearFolder + "/LampMountCube.asset";

        private const string HelmetMeshPath = "Assets/Scooter helmet/Mesh/scooter_helmet.fbx";
        private const string HelmetAlbedoPath = "Assets/Scooter helmet/Textures/Grey_no_name_bc.tga";
        private const string HelmetNormalPath = "Assets/Scooter helmet/Textures/livall_autosave_1_n.tga";

        private const string FlashlightMeshPath = "Assets/Flashlight/Misc/Flashlight.FBX";
        private const string FlashlightAlbedoPath = "Assets/Flashlight/Flashlight_Gold/Textures/FlashLight_DFopac.tga";
        private const string FlashlightNormalPath = "Assets/Flashlight/Flashlight_Gold/Textures/FlashLight_NM.png";
        private const string CookiePath = "Assets/Flashlight/Textures/Flashlight_Cookie.png";

        private static readonly string[] PackageFolders = { "Assets/Scooter helmet", "Assets/Flashlight" };

        // A lanterna do pacote tem 23 cm: reduzida para parecer uma lanterna de mão presa no capacete.
        private const float FlashlightScale = 0.8f;

        // Texturas: 1024 no PC, 512 + ASTC 6x6 no celular (objeto pequeno na tela; as originais têm 4096).
        private const int DesktopTextureSize = 1024;
        private const int MobileTextureSize = 512;

        [MenuItem("PROCEDURAL_GAME/Player/Setup Head Lamp")]
        public static void BuildMenu()
        {
            if (Build()) Debug.Log("Capacete com lanterna pronto. Salve a cena (Ctrl+S). Lanterna: botão Lanterna (rode Create Mobile Controls para criá-lo), F ou Y do gamepad.");
        }

        /// <summary>Cria o prefab (se os pacotes existirem) e liga o HeadLamp no Player da cena aberta. False se faltar algo.</summary>
        public static bool Build()
        {
            PlayerMovement movement = Object.FindObjectOfType<PlayerMovement>();
            if (movement == null)
            {
                Debug.LogError("Nenhum Player (PlayerMovement) na cena aberta. Abra Assets/Scenes/GameWorld.unity.");
                return false;
            }

            ConvertPackageMaterials();

            GameObject prefab = EnsurePrefab();
            if (prefab == null) return false;

            Texture cookie = EnsureCookie();

            HeadLamp lamp = movement.GetComponent<HeadLamp>();
            if (lamp == null) lamp = Undo.AddComponent<HeadLamp>(movement.gameObject);

            SerializedObject so = new SerializedObject(lamp);
            so.FindProperty("gearPrefab").objectReferenceValue = prefab;
            so.FindProperty("cookie").objectReferenceValue = cookie;

            // Valores calibrados pelo usuário no aparelho (ferramenta DEV > COPIAR VALORES).
            so.FindProperty("gearOffset").vector3Value = new Vector3(0f, 0.06f, -0.04f);
            so.FindProperty("gearScale").floatValue = 0.94f;
            so.FindProperty("gearPitch").floatValue = 10f;
            so.FindProperty("lampPitch").floatValue = 10f;
            so.FindProperty("intensity").floatValue = 30f;
            so.FindProperty("range").floatValue = 90f;
            so.FindProperty("spotAngle").floatValue = 150f;
            so.FindProperty("mountOffset").vector2Value = new Vector2(0f, -0.02f);
            so.FindProperty("mountScale").floatValue = 1.2f;
            Animator animator = movement.GetComponentInChildren<Animator>();
            if (animator != null) so.FindProperty("animator").objectReferenceValue = animator;
            so.ApplyModifiedPropertiesWithoutUndo();

            EditorSceneManager.MarkSceneDirty(movement.gameObject.scene);
            return true;
        }

        // Materiais originais dos pacotes (Standard) -> URP Simple Lit, com o mesmo conversor do menu Fix Pink Materials.
        private static void ConvertPackageMaterials()
        {
            List<string> folders = new List<string>();
            foreach (string folder in PackageFolders)
            {
                if (AssetDatabase.IsValidFolder(folder)) folders.Add(folder);
            }

            if (folders.Count == 0) return;

            int converted = 0;
            foreach (string guid in AssetDatabase.FindAssets("t:Material", folders.ToArray()))
            {
                Material material = AssetDatabase.LoadAssetAtPath<Material>(AssetDatabase.GUIDToAssetPath(guid));
                if (material != null && MaterialUpgrader.ConvertIfNeeded(material)) converted++;
            }

            if (converted > 0)
            {
                AssetDatabase.SaveAssets();
                Debug.Log($"{converted} material(is) dos pacotes do capacete e da lanterna convertido(s) para URP Simple Lit (não ficam mais rosa).");
            }
        }

        private static GameObject EnsurePrefab()
        {
            // Os vértices do capacete são lidos para encostar o suporte da lanterna na superfície dele.
            EnsureReadable(HelmetMeshPath);
            Mesh helmetMesh = LoadMesh(HelmetMeshPath);
            Mesh flashlightMesh = LoadMesh(FlashlightMeshPath);
            if (helmetMesh == null || flashlightMesh == null)
            {
                Debug.LogWarning($"Capacete ou lanterna não encontrados ('{HelmetMeshPath}', '{FlashlightMeshPath}'): importe os pacotes \"Scooter helmet\" e \"Flashlight\".");
                return null;
            }

            EnsureFolder(GearFolder);

            Material helmetMaterial = EnsureMaterial("Helmet", HelmetAlbedoPath, HelmetNormalPath, Color.white, 0.3f, false);
            Material bodyMaterial = EnsureMaterial("Flashlight", FlashlightAlbedoPath, FlashlightNormalPath, Color.white, 0.45f, false);
            Material glowMaterial = EnsureMaterial("FlashlightGlow", null, null, new Color(0.85f, 0.85f, 0.8f), 0.8f, true);
            // Suporte: bloco escuro e fosco (borracha/fita), entre a lanterna e o capacete.
            Material mountMaterial = EnsureMaterial("LampMount", null, null, new Color(0.07f, 0.07f, 0.07f), 0.15f, false);

            GameObject root = new GameObject("HeadLamp");
            try
            {
                // Capacete na origem (a origem do modelo fica na borda de baixo, centrada).
                GameObject helmet = CreatePart(root.transform, "Helmet", helmetMesh, new[] { helmetMaterial });
                Bounds helmetBounds = helmetMesh.bounds;

                // Lanterna deitada em cima do capacete, com a lente para a frente (+z) e passando um pouco da aba da frente. Fica num grupo "Lamp"
                // com origem no centro dela: o HeadLamp inclina esse grupo (ajuste da inclinação da lanterna) sem mexer no capacete.
                Bounds flashlightBounds = flashlightMesh.bounds;
                Vector3 axis = FlashlightAxis(flashlightMesh);
                Quaternion toForward = Quaternion.FromToRotation(axis, Vector3.forward);

                Vector3 rotatedExtents = Abs(toForward * flashlightBounds.extents) * FlashlightScale;
                float length = rotatedExtents.z * 2f;
                float radius = Mathf.Max(rotatedExtents.x, rotatedExtents.y);

                Vector3 center = new Vector3(helmetBounds.center.x, helmetBounds.max.y + radius * 0.55f, helmetBounds.max.z - length * 0.45f);
                GameObject lamp = new GameObject("Lamp");
                lamp.transform.SetParent(root.transform, false);
                lamp.transform.localPosition = center;

                Material[] flashlightMaterials = new Material[Mathf.Max(1, flashlightMesh.subMeshCount)];
                for (int i = 0; i < flashlightMaterials.Length; i++) flashlightMaterials[i] = i == 0 ? bodyMaterial : glowMaterial;
                GameObject flashlight = CreatePart(lamp.transform, "Flashlight", flashlightMesh, flashlightMaterials);
                flashlight.transform.localScale = Vector3.one * FlashlightScale;
                flashlight.transform.localRotation = toForward;
                flashlight.transform.localPosition = -(toForward * (flashlightBounds.center * FlashlightScale));

                // Suporte: um bloco que liga a lanterna ao capacete (sem ele a lanterna parecia flutuar: o capacete é curvo e, na frente,
                // onde ela fica, a superfície é mais baixa que o topo). Vai de 1 cm dentro do casco, medido na própria malha do capacete
                // sob o bloco, até um pouco dentro da lanterna. Fica no grupo Lamp: inclina junto com ela.
                float mountWidth = radius * 1.15f;
                float mountLength = length * 0.35f;
                float surface = HelmetSurfaceHeight(helmetMesh, center.x, center.z, mountWidth * 0.5f, mountLength * 0.5f, helmetBounds.max.y - 0.02f);
                float bottom = surface - 0.01f;
                float top = center.y - radius * 0.3f;
                GameObject mount = CreatePart(lamp.transform, "Mount", EnsureMountMesh(), new[] { mountMaterial });
                mount.transform.localPosition = new Vector3(0f, (top + bottom) * 0.5f - center.y, 0f);
                mount.transform.localScale = new Vector3(mountWidth, Mathf.Max(0.005f, top - bottom), mountLength);

                // Ponto da lente (origem da luz), olhando para a frente.
                GameObject lensPoint = new GameObject("LensPoint");
                lensPoint.transform.SetParent(lamp.transform, false);
                lensPoint.transform.localPosition = Vector3.forward * (length * 0.5f + 0.01f);

                GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
                Debug.Log($"Capacete: {helmetBounds.size.x:0.00} x {helmetBounds.size.y:0.00} x {helmetBounds.size.z:0.00} m; lanterna {length:0.00} m em cima, " +
                          $"suporte de {(top - bottom) * 100f:0.0} cm de altura (superfície do capacete sob ele a {(helmetBounds.max.y - surface) * 100f:0.0} cm abaixo do topo). Prefab: {PrefabPath}.");
                return prefab;
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        // Altura da superfície do capacete sob um retângulo (centro x/z, meias medidas): o vértice mais alto dentro dele. Sem vértices
        // legíveis ou sem nenhum vértice ali, vale o valor de reserva.
        private static float HelmetSurfaceHeight(Mesh mesh, float centerX, float centerZ, float halfWidth, float halfLength, float fallback)
        {
            if (!mesh.isReadable) return fallback;

            float highest = float.MinValue;
            foreach (Vector3 vertex in mesh.vertices)
            {
                if (Mathf.Abs(vertex.x - centerX) > halfWidth || Mathf.Abs(vertex.z - centerZ) > halfLength) continue;
                highest = Mathf.Max(highest, vertex.y);
            }

            return highest > float.MinValue ? highest : fallback;
        }

        // Cubo de lado 1, centrado, com normais por face (24 vértices). Guardado como asset do projeto (o prefab o referencia).
        private static Mesh EnsureMountMesh()
        {
            Mesh existing = AssetDatabase.LoadAssetAtPath<Mesh>(MountMeshPath);
            if (existing != null) return existing;

            Vector3[] normals = { Vector3.right, Vector3.left, Vector3.up, Vector3.down, Vector3.forward, Vector3.back };
            Vector3[] vertices = new Vector3[24];
            Vector3[] vertexNormals = new Vector3[24];
            Vector2[] uvs = new Vector2[24];
            int[] triangles = new int[36];

            for (int face = 0; face < 6; face++)
            {
                Vector3 n = normals[face];
                Vector3 u = Mathf.Abs(n.y) > 0.5f ? Vector3.right : Vector3.up;
                Vector3 v = Vector3.Cross(n, u);

                Vector3 c = n * 0.5f;
                Vector3[] corners = { c - u * 0.5f - v * 0.5f, c + u * 0.5f - v * 0.5f, c + u * 0.5f + v * 0.5f, c - u * 0.5f + v * 0.5f };
                for (int k = 0; k < 4; k++)
                {
                    vertices[face * 4 + k] = corners[k];
                    vertexNormals[face * 4 + k] = n;
                }

                uvs[face * 4] = new Vector2(0f, 0f);
                uvs[face * 4 + 1] = new Vector2(1f, 0f);
                uvs[face * 4 + 2] = new Vector2(1f, 1f);
                uvs[face * 4 + 3] = new Vector2(0f, 1f);

                // Frente das faces para fora: no Unity a normal da face é Cross(b - a, c - a) (horário visto de fora).
                int b = face * 4;
                bool outward = Vector3.Dot(Vector3.Cross(corners[1] - corners[0], corners[2] - corners[0]), n) > 0f;
                int[] order = outward ? new[] { 0, 1, 2, 0, 2, 3 } : new[] { 0, 2, 1, 0, 3, 2 };
                for (int k = 0; k < 6; k++) triangles[face * 6 + k] = b + order[k];
            }

            Mesh mesh = new Mesh { name = "LampMountCube", vertices = vertices, normals = vertexNormals, uv = uvs, triangles = triangles };
            mesh.RecalculateBounds();
            AssetDatabase.CreateAsset(mesh, MountMeshPath);
            return mesh;
        }

        private static void EnsureReadable(string path)
        {
            if (AssetImporter.GetAtPath(path) is ModelImporter importer && !importer.isReadable)
            {
                importer.isReadable = true;
                importer.SaveAndReimport();
            }
        }

        private static GameObject CreatePart(Transform parent, string name, Mesh mesh, Material[] materials)
        {
            GameObject part = new GameObject(name);
            part.transform.SetParent(parent, false);
            part.AddComponent<MeshFilter>().sharedMesh = mesh;

            MeshRenderer renderer = part.AddComponent<MeshRenderer>();
            renderer.sharedMaterials = materials;
            renderer.shadowCastingMode = ShadowCastingMode.On;
            renderer.receiveShadows = true;
            renderer.lightProbeUsage = LightProbeUsage.Off;
            renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            return part;
        }

        private static Material EnsureMaterial(string name, string albedoPath, string normalPath, Color color, float smoothness, bool emissive)
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Simple Lit");
            string path = $"{GearFolder}/{name}.mat";

            Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material == null)
            {
                material = new Material(shader) { name = name };
                AssetDatabase.CreateAsset(material, path);
            }

            material.shader = shader;
            material.SetColor("_BaseColor", color);
            material.SetFloat("_Smoothness", smoothness);
            material.SetColor("_SpecColor", new Color(0.12f, 0.12f, 0.12f, 1f));
            material.EnableKeyword("_SPECULAR_COLOR");

            Texture2D albedo = albedoPath != null ? PrepareTexture(albedoPath, false) : null;
            material.SetTexture("_BaseMap", albedo);

            Texture2D normal = normalPath != null ? PrepareTexture(normalPath, true) : null;
            material.SetTexture("_BumpMap", normal);
            if (normal != null) material.EnableKeyword("_NORMALMAP");
            else material.DisableKeyword("_NORMALMAP");

            // Lente: brilho próprio quando a lanterna liga (o HeadLamp troca a cor por renderizador; aqui fica apagada).
            if (emissive)
            {
                material.EnableKeyword("_EMISSION");
                material.SetColor("_EmissionColor", Color.black);
                material.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
            }

            EditorUtility.SetDirty(material);
            return material;
        }

        // 1024 no PC; 512 + ASTC 6x6 no Android/iOS. Só reimporta se mudou algo.
        private static Texture2D PrepareTexture(string path, bool normalMap)
        {
            TextureImporter importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (importer == null)
            {
                Debug.LogWarning($"Textura '{path}' não encontrada.");
                return null;
            }

            bool changed = false;
            TextureImporterType type = normalMap ? TextureImporterType.NormalMap : TextureImporterType.Default;
            if (importer.textureType != type) { importer.textureType = type; changed = true; }
            if (importer.maxTextureSize != DesktopTextureSize) { importer.maxTextureSize = DesktopTextureSize; changed = true; }

            foreach (string platform in new[] { "Android", "iPhone" })
            {
                TextureImporterPlatformSettings settings = importer.GetPlatformTextureSettings(platform);
                if (settings.overridden && settings.maxTextureSize == MobileTextureSize && settings.format == TextureImporterFormat.ASTC_6x6) continue;

                settings.overridden = true;
                settings.maxTextureSize = MobileTextureSize;
                settings.format = TextureImporterFormat.ASTC_6x6;
                importer.SetPlatformTextureSettings(settings);
                changed = true;
            }

            if (changed) importer.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        // Máscara da luz (cookie) para spot: pequena, sem repetição nas bordas.
        private static Texture EnsureCookie()
        {
            TextureImporter importer = AssetImporter.GetAtPath(CookiePath) as TextureImporter;
            if (importer == null)
            {
                Debug.LogWarning($"Máscara da lanterna '{CookiePath}' não encontrada: a luz fica sem desenho.");
                return null;
            }

            // O URP aceita textura comum como máscara de spot (cor RGB); só não pode repetir nas bordas.
            bool changed = importer.textureType != TextureImporterType.Default || importer.wrapMode != TextureWrapMode.Clamp || importer.maxTextureSize != 256;
            if (changed)
            {
                importer.textureType = TextureImporterType.Default;
                importer.wrapMode = TextureWrapMode.Clamp;
                importer.maxTextureSize = 256;
                importer.SaveAndReimport();
            }

            return AssetDatabase.LoadAssetAtPath<Texture>(CookiePath);
        }

        private static Mesh LoadMesh(string path)
        {
            foreach (Object asset in AssetDatabase.LoadAllAssetsAtPath(path))
            {
                if (asset is Mesh mesh) return mesh;
            }

            return null;
        }

        /// <summary>
        /// Eixo da lanterna (direção da lente) no espaço da malha: o lado mais comprido dos limites; o sentido é o da lente (2ª parte da
        /// malha), medido pelos vértices dela quando a malha é legível, senão pelos limites dela. Sem como saber, vale o sentido positivo.
        /// (A 1ª versão usava só os limites da lente: vinham vazios, o eixo saía errado e a lanterna ficava em pé.)
        /// </summary>
        private static Vector3 FlashlightAxis(Mesh mesh)
        {
            Vector3 extents = mesh.bounds.extents;
            Vector3 axis = extents.x >= extents.y && extents.x >= extents.z ? Vector3.right : extents.y >= extents.z ? Vector3.up : Vector3.forward;
            if (mesh.subMeshCount < 2) return axis;

            Vector3 lens = Vector3.zero;
            bool found = false;
            if (mesh.isReadable)
            {
                Vector3[] vertices = mesh.vertices;
                int[] indices = mesh.GetIndices(1);
                if (indices.Length > 0)
                {
                    foreach (int index in indices) lens += vertices[index];
                    lens /= indices.Length;
                    found = true;
                }
            }

            if (!found)
            {
                Bounds lensBounds = mesh.GetSubMesh(1).bounds;
                found = lensBounds.extents.sqrMagnitude > 0f;
                lens = lensBounds.center;
            }

            float side = found ? Vector3.Dot(lens - mesh.bounds.center, axis) : 0f;
            Debug.Log($"Lanterna: eixo {(side < 0f ? -axis : axis)} na malha (lente {(found ? "medida" : "não medida, sentido positivo")}).");
            return side < 0f ? -axis : axis;
        }

        private static Vector3 DominantAxis(Vector3 direction)
        {
            Vector3 a = Abs(direction);
            if (a.x >= a.y && a.x >= a.z) return new Vector3(Mathf.Sign(direction.x), 0f, 0f);
            if (a.y >= a.z) return new Vector3(0f, Mathf.Sign(direction.y), 0f);
            return new Vector3(0f, 0f, Mathf.Sign(direction.z));
        }

        private static Vector3 Abs(Vector3 v) => new Vector3(Mathf.Abs(v.x), Mathf.Abs(v.y), Mathf.Abs(v.z));

        private static void EnsureFolder(string folder)
        {
            if (AssetDatabase.IsValidFolder(folder)) return;

            string parent = System.IO.Path.GetDirectoryName(folder).Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, System.IO.Path.GetFileName(folder));
        }
    }
}
