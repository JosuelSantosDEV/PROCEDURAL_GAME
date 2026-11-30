using System.Collections.Generic;
using System.IO;
using System.Text;
using PROCEDURAL_GAME.World;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace PROCEDURAL_GAME.EditorTools
{
    /// <summary>
    /// Gera versões leves das pedras do pacote "Realistic Rocks" da Pizza&amp;Games (menu PROCEDURAL_GAME > Rocks > Build Optimized Rocks).
    /// Para cada prefab (sem as versões com musgo), em Assets/Project/Rocks:
    /// - LOD0 = a malha original (472 a 3.048 triângulos) e LOD1 = versão simplificada (~35% dos triângulos) a partir de
    ///   <see cref="Lod1Distance"/> m; some a <see cref="CullDistance"/> m (como as árvores; a neblina já cobre);
    /// - colisor por MALHA (não convexo) simplificado: no máximo <see cref="ColliderMaxTriangles"/> triângulos, no filho
    ///   <see cref="ScatterInstance.CollisionMeshName"/> (o jogo o mantém nos perfis com colisão Mesh);
    /// - material URP Simple Lit (cor + normal), no lugar do "Autodesk Interactive" do pacote (shader graph com 4 texturas PBR);
    /// - texturas de cor e normal importadas a 1024 px (512 + ASTC 6x6 no celular); as originais eram 4096 px, e as de metálico,
    ///   rugosidade e musgo saem do build (nada mais as usa).
    /// Também troca os perfis Pedras e PedrasEsparsas para os prefabs novos com colisão Mesh. Os arquivos do pacote não mudam (só a
    /// importação das texturas usadas). Simplificação: agrupamento de vértices numa grade 3D (vértices na mesma célula viram um);
    /// no LOD1 a posição é a mesma para todas as ilhas de UV da célula (sem rachaduras nas costuras) e a UV/normal é média por ilha.
    /// </summary>
    public static class RockOptimizer
    {
        public const string SourceFolder = "Assets/Pizza&Games/Realistic Rocks/Prefabs";
        public const string OutputFolder = "Assets/Project/Rocks";
        private const string MeshFolder = OutputFolder + "/Meshes";
        private const string MaterialFolder = OutputFolder + "/Materials";
        private const string ReportPath = "About/RockBuild.txt";

        private static readonly string[] ProfilePaths = { "Assets/Project/Scatter/Pedras.asset", "Assets/Project/Scatter/PedrasEsparsas.asset" };

        // Distâncias (m) com o campo de visão de referência das árvores.
        private const float Lod1Distance = 35f;
        private const float CullDistance = 110f;
        private const float ReferenceFov = 60f;

        // LOD1: mira esta fração dos triângulos do LOD0; só vale se ficar abaixo de Lod1MaxFraction. Célula inicial = fração do maior lado.
        private const float Lod1TargetFraction = 0.35f;
        private const float Lod1MaxFraction = 0.75f;
        private const float Lod1StartCell = 0.02f;

        // Colisor: célula inicial pequena (perto da forma real: o pé pousa onde a pedra aparece) crescendo até caber no limite.
        private const int ColliderMaxTriangles = 250;
        private const float ColliderStartCell = 0.025f;
        private const float CellGrowth = 1.15f;

        private const int TextureMaxSize = 1024;
        private const int MobileTextureMaxSize = 512;
        private const float Smoothness = 0.15f;

        private sealed class Geometry
        {
            public readonly List<Vector3> Vertices = new List<Vector3>();
            public readonly List<Vector3> Normals = new List<Vector3>();
            public readonly List<Vector4> Tangents = new List<Vector4>();
            public readonly List<Vector2> Uvs = new List<Vector2>();
            public readonly List<int> Triangles = new List<int>();
            public Material SourceMaterial;

            public float MaxSize
            {
                get
                {
                    if (Vertices.Count == 0) return 0f;
                    Bounds bounds = new Bounds(Vertices[0], Vector3.zero);
                    foreach (Vector3 v in Vertices) bounds.Encapsulate(v);
                    return Mathf.Max(bounds.size.x, Mathf.Max(bounds.size.y, bounds.size.z));
                }
            }
        }

        [MenuItem("PROCEDURAL_GAME/Rocks/Build Optimized Rocks")]
        public static void BuildAll()
        {
            List<string> sources = FindSourcePrefabs();
            if (sources.Count == 0)
            {
                Debug.LogWarning($"Nenhum prefab de pedra em '{SourceFolder}'.");
                return;
            }

            EnsureFolder("Assets/Project", "Rocks");
            EnsureFolder(OutputFolder, "Meshes");
            EnsureFolder(OutputFolder, "Materials");

            // As malhas do FBX são lidas aqui no Editor: liga Read/Write só durante a geração (os prefabs novos usam cópias próprias).
            List<string> madeReadable = MakeSourcesReadable(sources);
            StringBuilder report = new StringBuilder();
            List<GameObject> built = new List<GameObject>();

            try
            {
                foreach (string source in sources)
                {
                    string line = Build(source, out GameObject prefab);
                    report.AppendLine(line);
                    if (prefab != null) built.Add(prefab);
                }
            }
            finally
            {
                foreach (string model in madeReadable)
                {
                    if (!(AssetImporter.GetAtPath(model) is ModelImporter importer)) continue;
                    importer.isReadable = false;
                    importer.SaveAndReimport();
                }
            }

            AssetDatabase.SaveAssets();

            if (built.Count > 0)
            {
                built.Sort((a, b) => string.CompareOrdinal(a.name, b.name));
                foreach (string path in ProfilePaths)
                {
                    ScatterProfile profile = AssetDatabase.LoadAssetAtPath<ScatterProfile>(path);
                    if (profile == null) continue;

                    profile.prefabs = built.ToArray();
                    profile.collision = ScatterCollision.Mesh;
                    EditorUtility.SetDirty(profile);
                    report.AppendLine($"Perfil {profile.name}: {built.Count} pedra(s) otimizada(s), colisão por malha.");
                }

                AssetDatabase.SaveAssets();
            }

            AssetDatabase.Refresh();
            Directory.CreateDirectory(Path.GetDirectoryName(ReportPath) ?? "About");
            File.WriteAllText(ReportPath, report.ToString());
            Debug.Log($"Pedras: {built.Count} prefab(s) gerado(s) em '{OutputFolder}'. Relatório em {ReportPath}.\n{report}");
        }

        /// <summary>
        /// Perfis criados antes (prefabs do pacote, colisão por caixa) passam para as pedras otimizadas, se elas já foram geradas.
        /// Chamado pelo menu Create Procedural World. Listas editadas à mão com outros prefabs ficam como estão.
        /// </summary>
        public static void MigrateProfile(ScatterProfile profile)
        {
            if (profile == null || profile.prefabs == null || profile.prefabs.Length == 0) return;

            foreach (GameObject prefab in profile.prefabs)
            {
                if (prefab == null || !AssetDatabase.GetAssetPath(prefab).StartsWith(SourceFolder)) return;
            }

            GameObject[] optimized = FindOptimizedPrefabs();
            if (optimized.Length == 0) return;

            profile.prefabs = optimized;
            if (profile.collision == ScatterCollision.Box) profile.collision = ScatterCollision.Mesh;
            EditorUtility.SetDirty(profile);
            AssetDatabase.SaveAssets();
        }

        public static GameObject[] FindOptimizedPrefabs()
        {
            List<GameObject> result = new List<GameObject>();
            if (!AssetDatabase.IsValidFolder(OutputFolder)) return result.ToArray();

            foreach (string guid in AssetDatabase.FindAssets("t:Prefab", new[] { OutputFolder }))
            {
                GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(guid));
                if (prefab != null) result.Add(prefab);
            }

            result.Sort((a, b) => string.CompareOrdinal(a.name, b.name));
            return result.ToArray();
        }

        private static List<string> FindSourcePrefabs()
        {
            List<string> result = new List<string>();
            if (!AssetDatabase.IsValidFolder(SourceFolder)) return result;

            foreach (string guid in AssetDatabase.FindAssets("t:Prefab", new[] { SourceFolder }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (Path.GetFileNameWithoutExtension(path).Contains("Moss")) continue;   // musgo: o dobro de materiais para a mesma forma
                result.Add(path);
            }

            result.Sort(string.CompareOrdinal);
            return result;
        }

        private static List<string> MakeSourcesReadable(List<string> sources)
        {
            HashSet<string> models = new HashSet<string>();
            foreach (string source in sources)
            {
                GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(source);
                if (prefab == null) continue;

                foreach (MeshFilter filter in prefab.GetComponentsInChildren<MeshFilter>(true))
                {
                    if (filter.sharedMesh != null) models.Add(AssetDatabase.GetAssetPath(filter.sharedMesh));
                }
            }

            List<string> changed = new List<string>();
            foreach (string model in models)
            {
                if (!(AssetImporter.GetAtPath(model) is ModelImporter importer) || importer.isReadable) continue;

                importer.isReadable = true;
                importer.SaveAndReimport();
                changed.Add(model);
            }

            return changed;
        }

        private static string Build(string sourcePath, out GameObject prefab)
        {
            prefab = null;
            string name = Path.GetFileNameWithoutExtension(sourcePath);
            string prefabPath = $"{OutputFolder}/{name}.prefab";

            // Lido direto do asset, sem instanciar: abrir o prefab do pacote montava o colisor CONVEXO original dele (malha inteira) e o
            // Unity avisava "Couldn't create a Convex Mesh ... maximum polygons limit (256)".
            GameObject source = AssetDatabase.LoadAssetAtPath<GameObject>(sourcePath);
            if (source == null) return $"ERRO {sourcePath}: prefab não encontrado.";
            Geometry geometry = Read(source);

            if (geometry.Triangles.Count == 0) return $"ERRO {sourcePath}: nenhuma malha legível.";

            Material material = CreateMaterial(name, geometry.SourceMaterial);
            if (material == null) return $"ERRO {sourcePath}: shader Simple Lit não encontrado.";

            int lod0Tris = geometry.Triangles.Count / 3;
            Mesh lod0 = SaveMesh(CopyMesh(geometry, $"{name}_LOD0"), $"{MeshFolder}/{name}_LOD0.asset", readable: false);

            Mesh lod1 = BuildSimplified(geometry, Mathf.FloorToInt(lod0Tris * Lod1TargetFraction), Lod1StartCell, keepSeams: true, $"{name}_LOD1");
            int lod1Tris = lod1 != null ? lod1.triangles.Length / 3 : 0;
            if (lod1 != null && lod1Tris > lod0Tris * Lod1MaxFraction)
            {
                Object.DestroyImmediate(lod1);
                lod1 = null;
                lod1Tris = 0;
            }

            if (lod1 != null) lod1 = SaveMesh(lod1, $"{MeshFolder}/{name}_LOD1.asset", readable: false);

            Mesh collision = BuildSimplified(geometry, ColliderMaxTriangles, ColliderStartCell, keepSeams: false, $"{name}_Collider");
            if (collision == null) return $"ERRO {sourcePath}: a malha de colisão ficou vazia.";
            int colliderTris = collision.triangles.Length / 3;

            // Legível: o MeshCollider se dá melhor com a malha de colisão legível (é minúscula).
            collision = SaveMesh(collision, $"{MeshFolder}/{name}_Collider.asset", readable: true);

            GameObject root = new GameObject(name);
            try
            {
                Renderer r0 = AddMeshChild(root.transform, "LOD0", lod0, material);
                Renderer r1 = lod1 != null ? AddMeshChild(root.transform, "LOD1", lod1, material) : null;

                LODGroup group = root.AddComponent<LODGroup>();
                group.fadeMode = LODFadeMode.None;
                group.animateCrossFading = false;
                group.SetLODs(BuildLods(r0, r1, 0.5f, 0.1f));
                group.RecalculateBounds();

                float cullHeight = HeightAt(group.size, CullDistance);
                float lod1Height = Mathf.Max(HeightAt(group.size, Lod1Distance), cullHeight + 0.01f);
                group.SetLODs(BuildLods(r0, r1, lod1Height, cullHeight));
                group.RecalculateBounds();

                GameObject colliderChild = new GameObject(ScatterInstance.CollisionMeshName);
                colliderChild.transform.SetParent(root.transform, false);
                MeshCollider meshCollider = colliderChild.AddComponent<MeshCollider>();
                meshCollider.sharedMesh = collision;
                meshCollider.convex = false;

                prefab = PrefabUtility.SaveAsPrefabAsset(root, prefabPath);

                return $"{sourcePath} -> {prefabPath} | render {lod0Tris} / {(lod1 != null ? lod1Tris.ToString() : "-")} tri | " +
                       $"colisor {colliderTris} tri | tamanho {group.size:0.00} m";
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        // ---------------------------------------------------------------------------------------------------------------
        // Geometria
        // ---------------------------------------------------------------------------------------------------------------

        /// <summary>Todas as malhas do prefab numa só, no espaço da raiz (com a escala do próprio prefab, sem posição/rotação).</summary>
        private static Geometry Read(GameObject root)
        {
            Geometry geometry = new Geometry();

            foreach (MeshFilter filter in root.GetComponentsInChildren<MeshFilter>(true))
            {
                Mesh mesh = filter.sharedMesh;
                if (mesh == null || !mesh.isReadable) continue;

                MeshRenderer renderer = filter.GetComponent<MeshRenderer>();
                if (geometry.SourceMaterial == null && renderer != null) geometry.SourceMaterial = renderer.sharedMaterial;

                Matrix4x4 matrix = ToRootMatrix(root.transform, filter.transform);
                Matrix4x4 normalMatrix = matrix.inverse.transpose;
                bool mirrored = matrix.determinant < 0f;

                Vector3[] vertices = mesh.vertices;
                Vector3[] normals = mesh.normals;
                Vector4[] tangents = mesh.tangents;
                Vector2[] uvs = mesh.uv;
                int[] triangles = mesh.triangles;
                int offset = geometry.Vertices.Count;

                for (int i = 0; i < vertices.Length; i++)
                {
                    geometry.Vertices.Add(matrix.MultiplyPoint3x4(vertices[i]));
                    geometry.Normals.Add(normals.Length == vertices.Length ? normalMatrix.MultiplyVector(normals[i]).normalized : Vector3.up);
                    geometry.Uvs.Add(uvs.Length == vertices.Length ? uvs[i] : Vector2.zero);

                    if (tangents.Length == vertices.Length)
                    {
                        Vector3 t = matrix.MultiplyVector(new Vector3(tangents[i].x, tangents[i].y, tangents[i].z)).normalized;
                        geometry.Tangents.Add(new Vector4(t.x, t.y, t.z, mirrored ? -tangents[i].w : tangents[i].w));
                    }
                }

                for (int t = 0; t < triangles.Length; t += 3)
                {
                    geometry.Triangles.Add(offset + triangles[t]);
                    geometry.Triangles.Add(offset + triangles[mirrored ? t + 2 : t + 1]);
                    geometry.Triangles.Add(offset + triangles[mirrored ? t + 1 : t + 2]);
                }
            }

            // Tangentes só valem se todas as malhas as tinham.
            if (geometry.Tangents.Count != geometry.Vertices.Count) geometry.Tangents.Clear();
            return geometry;
        }

        // Transforms locais do filho até a raiz (inclusive a escala da raiz; a posição e a rotação dela não entram).
        private static Matrix4x4 ToRootMatrix(Transform root, Transform child)
        {
            Matrix4x4 matrix = Matrix4x4.identity;
            for (Transform t = child; t != null && t != root; t = t.parent)
            {
                matrix = Matrix4x4.TRS(t.localPosition, t.localRotation, t.localScale) * matrix;
            }

            return Matrix4x4.Scale(root.localScale) * matrix;
        }

        private static Mesh CopyMesh(Geometry g, string meshName)
        {
            Mesh mesh = new Mesh { name = meshName };
            if (g.Vertices.Count > 65535) mesh.indexFormat = IndexFormat.UInt32;
            mesh.SetVertices(g.Vertices);
            mesh.SetNormals(g.Normals);
            mesh.SetUVs(0, g.Uvs);
            mesh.SetTriangles(g.Triangles, 0);
            if (g.Tangents.Count == g.Vertices.Count) mesh.SetTangents(g.Tangents);
            else mesh.RecalculateTangents();
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>
        /// Simplifica por agrupamento numa grade: a célula começa em <paramref name="startCell"/> × o maior lado e cresce até a malha ter
        /// no máximo <paramref name="maxTriangles"/>. Com <paramref name="keepSeams"/> (malha de desenho), cada ilha de UV vira um vértice
        /// próprio na célula (UV e normal médias da ilha), todos na MESMA posição (sem rachaduras). Sem, só posições (colisor).
        /// </summary>
        private static Mesh BuildSimplified(Geometry g, int maxTriangles, float startCell, bool keepSeams, string meshName)
        {
            float size = g.MaxSize;
            if (size <= 0f || maxTriangles < 4) return null;

            int[] island = keepSeams ? FindIslands(g) : new int[g.Vertices.Count];
            float cell = size * startCell;

            List<Vector3> vertices = null, normals = null;
            List<Vector2> uvs = null;
            List<int> indices = null;

            for (int attempt = 0; attempt < 60; attempt++)
            {
                Cluster(g, island, cell, out vertices, out normals, out uvs, out indices);
                if (indices.Count / 3 <= maxTriangles) break;
                cell *= CellGrowth;
            }

            if (indices == null || indices.Count == 0) return null;

            Mesh mesh = new Mesh { name = meshName };
            mesh.SetVertices(vertices);
            mesh.SetTriangles(indices, 0);

            if (keepSeams)
            {
                mesh.SetNormals(normals);
                mesh.SetUVs(0, uvs);
                mesh.RecalculateTangents();
            }

            mesh.RecalculateBounds();
            return mesh;
        }

        private static void Cluster(Geometry g, int[] island, float cell, out List<Vector3> vertices, out List<Vector3> normals,
            out List<Vector2> uvs, out List<int> indices)
        {
            int count = g.Vertices.Count;
            Dictionary<Vector3Int, int> cellOf = new Dictionary<Vector3Int, int>();
            List<Vector3> cellSums = new List<Vector3>();
            List<int> cellCounts = new List<int>();
            int[] vertexCell = new int[count];

            for (int v = 0; v < count; v++)
            {
                Vector3 p = g.Vertices[v];
                Vector3Int key = new Vector3Int(Mathf.FloorToInt(p.x / cell), Mathf.FloorToInt(p.y / cell), Mathf.FloorToInt(p.z / cell));
                if (!cellOf.TryGetValue(key, out int c))
                {
                    c = cellSums.Count;
                    cellOf[key] = c;
                    cellSums.Add(Vector3.zero);
                    cellCounts.Add(0);
                }

                cellSums[c] += p;
                cellCounts[c]++;
                vertexCell[v] = c;
            }

            // Vértice de saída = (célula, ilha).
            Dictionary<long, int> outOf = new Dictionary<long, int>();
            vertices = new List<Vector3>();
            normals = new List<Vector3>();
            uvs = new List<Vector2>();
            List<int> uvCounts = new List<int>();
            List<int> outCell = new List<int>();
            int[] remap = new int[count];

            for (int v = 0; v < count; v++)
            {
                int c = vertexCell[v];
                long key = ((long)c << 20) | (uint)island[v];
                if (!outOf.TryGetValue(key, out int o))
                {
                    o = vertices.Count;
                    outOf[key] = o;
                    vertices.Add(cellSums[c] / cellCounts[c]);
                    normals.Add(Vector3.zero);
                    uvs.Add(Vector2.zero);
                    uvCounts.Add(0);
                    outCell.Add(c);
                }

                normals[o] += g.Normals[v];
                uvs[o] += g.Uvs[v];
                uvCounts[o]++;
                remap[v] = o;
            }

            for (int o = 0; o < vertices.Count; o++)
            {
                normals[o] = normals[o].sqrMagnitude > 1e-8f ? normals[o].normalized : Vector3.up;
                uvs[o] /= Mathf.Max(1, uvCounts[o]);
            }

            indices = new List<int>();
            HashSet<Vector3Int> seen = new HashSet<Vector3Int>();

            for (int t = 0; t < g.Triangles.Count; t += 3)
            {
                int a = remap[g.Triangles[t]], b = remap[g.Triangles[t + 1]], c = remap[g.Triangles[t + 2]];
                int ca = outCell[a], cb = outCell[b], cc = outCell[c];
                if (ca == cb || cb == cc || ca == cc) continue;   // colapsou

                // Mesma face vinda de ilhas diferentes (costura) ou repetida: uma só.
                int low = Mathf.Min(ca, Mathf.Min(cb, cc));
                int high = Mathf.Max(ca, Mathf.Max(cb, cc));
                if (!seen.Add(new Vector3Int(low, ca + cb + cc - low - high, high))) continue;

                indices.Add(a);
                indices.Add(b);
                indices.Add(c);
            }
        }

        /// <summary>Ilha = peça conectada pelos índices dos triângulos (as costuras de UV separam vértices, então separam as ilhas).</summary>
        private static int[] FindIslands(Geometry g)
        {
            int count = g.Vertices.Count;
            int[] parent = new int[count];
            for (int i = 0; i < count; i++) parent[i] = i;

            for (int t = 0; t < g.Triangles.Count; t += 3)
            {
                Union(parent, g.Triangles[t], g.Triangles[t + 1]);
                Union(parent, g.Triangles[t + 1], g.Triangles[t + 2]);
            }

            int[] island = new int[count];
            for (int i = 0; i < count; i++) island[i] = Find(parent, i);
            return island;
        }

        private static int Find(int[] parent, int index)
        {
            while (parent[index] != index)
            {
                parent[index] = parent[parent[index]];
                index = parent[index];
            }

            return index;
        }

        private static void Union(int[] parent, int a, int b)
        {
            int rootA = Find(parent, a);
            int rootB = Find(parent, b);
            if (rootA != rootB) parent[rootB] = rootA;
        }

        // ---------------------------------------------------------------------------------------------------------------
        // Material, texturas e arquivos
        // ---------------------------------------------------------------------------------------------------------------

        private static Material CreateMaterial(string rockName, Material source)
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Simple Lit");
            if (shader == null)
            {
                Debug.LogError("Shader 'Universal Render Pipeline/Simple Lit' não encontrado. O URP está instalado e ativo?");
                return null;
            }

            Texture baseMap = GetTexture(source, "_BaseMap", "_MainTex") ?? FindTexture(rockName, "_BaseColor");
            Texture normalMap = GetTexture(source, "_BumpMap", "_NormalMap") ?? FindTexture(rockName, "_Normal");
            Color color = source != null && source.HasProperty("_BaseColor") ? source.GetColor("_BaseColor") : Color.white;

            ConfigureTexture(baseMap, normal: false);
            ConfigureTexture(normalMap, normal: true);

            string path = $"{MaterialFolder}/M_{rockName}.mat";
            Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material == null)
            {
                material = new Material(shader);
                AssetDatabase.CreateAsset(material, path);
            }

            material.shader = shader;
            material.SetTexture("_BaseMap", baseMap);
            material.SetColor("_BaseColor", color);
            material.SetTexture("_BumpMap", normalMap);
            if (normalMap != null) material.EnableKeyword("_NORMALMAP");
            else material.DisableKeyword("_NORMALMAP");

            // Pedra fosca: sem brilho especular (economiza a conta e combina com o resto do cenário).
            material.DisableKeyword("_SPECULAR_COLOR");
            material.DisableKeyword("_SPECGLOSSMAP");
            material.SetFloat("_Smoothness", Smoothness);
            material.SetFloat("_Surface", 0f);
            material.SetFloat("_Cull", (float)CullMode.Back);
            material.renderQueue = (int)RenderQueue.Geometry;

            EditorUtility.SetDirty(material);
            return material;
        }

        private static Texture GetTexture(Material material, params string[] properties)
        {
            if (material == null) return null;

            foreach (string property in properties)
            {
                if (!material.HasProperty(property)) continue;
                Texture texture = material.GetTexture(property);
                if (texture != null) return texture;
            }

            return null;
        }

        // Pelo nome: "SM_LittleRock_01" -> "T_LittleRock_01_BaseColor" / "T_LittleRock_01_Normal".
        private static Texture FindTexture(string rockName, string suffix)
        {
            string textureName = (rockName.StartsWith("SM_") ? "T_" + rockName.Substring(3) : rockName) + suffix;
            foreach (string guid in AssetDatabase.FindAssets($"{textureName} t:Texture2D"))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (Path.GetFileNameWithoutExtension(path) == textureName) return AssetDatabase.LoadAssetAtPath<Texture>(path);
            }

            return null;
        }

        private static void ConfigureTexture(Texture texture, bool normal)
        {
            if (texture == null) return;
            if (!(AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(texture)) is TextureImporter importer)) return;

            bool changed = false;
            if (normal && importer.textureType != TextureImporterType.NormalMap)
            {
                importer.textureType = TextureImporterType.NormalMap;
                changed = true;
            }

            if (importer.maxTextureSize != TextureMaxSize) { importer.maxTextureSize = TextureMaxSize; changed = true; }
            if (!importer.mipmapEnabled) { importer.mipmapEnabled = true; changed = true; }
            if (importer.filterMode != FilterMode.Trilinear) { importer.filterMode = FilterMode.Trilinear; changed = true; }
            if (importer.anisoLevel != 2) { importer.anisoLevel = 2; changed = true; }

            foreach (string platform in new[] { "Standalone", "Android", "iOS" })
            {
                bool mobile = platform != "Standalone";
                TextureImporterPlatformSettings settings = importer.GetPlatformTextureSettings(platform);
                int size = mobile ? MobileTextureMaxSize : TextureMaxSize;

                if (settings.overridden && settings.maxTextureSize == size && (!mobile || settings.format == TextureImporterFormat.ASTC_6x6)) continue;

                settings.overridden = true;
                settings.maxTextureSize = size;
                if (mobile)
                {
                    settings.format = TextureImporterFormat.ASTC_6x6;
                    settings.compressionQuality = 50;
                }
                else
                {
                    settings.format = TextureImporterFormat.Automatic;
                }

                importer.SetPlatformTextureSettings(settings);
                changed = true;
            }

            if (changed) importer.SaveAndReimport();
        }

        private static Mesh SaveMesh(Mesh mesh, string path, bool readable)
        {
            Mesh existing = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (existing != null)
            {
                EditorUtility.CopySerialized(mesh, existing);
                Object.DestroyImmediate(mesh);
                mesh = existing;
                EditorUtility.SetDirty(mesh);
            }
            else
            {
                AssetDatabase.CreateAsset(mesh, path);
            }

            // Malha de desenho: o jogo nunca lê os vértices, então sem Read/Write o Unity descarta a cópia da CPU no build.
            SerializedObject serialized = new SerializedObject(mesh);
            SerializedProperty property = serialized.FindProperty("m_IsReadable");
            if (property != null && property.boolValue != readable)
            {
                property.boolValue = readable;
                serialized.ApplyModifiedPropertiesWithoutUndo();
            }

            return mesh;
        }

        private static Renderer AddMeshChild(Transform parent, string childName, Mesh mesh, Material material)
        {
            GameObject child = new GameObject(childName);
            child.transform.SetParent(parent, false);

            child.AddComponent<MeshFilter>().sharedMesh = mesh;
            MeshRenderer renderer = child.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.On;   // o jogo decide pelo nível de sombras
            renderer.receiveShadows = true;
            renderer.lightProbeUsage = LightProbeUsage.Off;
            renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            return renderer;
        }

        private static LOD[] BuildLods(Renderer lod0, Renderer lod1, float lod1Height, float cullHeight)
        {
            if (lod1 == null) return new[] { new LOD(cullHeight, new[] { lod0 }) };
            return new[] { new LOD(lod1Height, new[] { lod0 }), new LOD(cullHeight, new[] { lod1 }) };
        }

        private static float HeightAt(float size, float distance)
        {
            float perMeter = 1f / (2f * Mathf.Tan(ReferenceFov * 0.5f * Mathf.Deg2Rad));
            return Mathf.Clamp(size * perMeter / distance, 0.002f, 0.95f);
        }

        private static void EnsureFolder(string parent, string child)
        {
            if (!AssetDatabase.IsValidFolder($"{parent}/{child}")) AssetDatabase.CreateFolder(parent, child);
        }
    }
}
