using System.Collections.Generic;
using PROCEDURAL_GAME.Player;
using PROCEDURAL_GAME.UI;
using PROCEDURAL_GAME.World;
using UnityEngine;
using UnityEngine.UI;

namespace PROCEDURAL_GAME.Effects
{
    /// <summary>Tipo de golpe para o sangue: muda o respingo, a mancha no chão e o tamanho.</summary>
    public enum BloodHit
    {
        Light,   // soco, chute, pisão
        Heavy,   // arma
        Fatal,   // golpe que mata
        Player   // o jogador foi acertado
    }

    /// <summary>
    /// Sangue do combate com o pacote BloodEffectsPack (URP): respingo no ponto do acerto, jogado para longe de quem bateu; uma gota que
    /// cai e vira mancha no chão; poça que se espalha debaixo de um corpo caído; e sangue na borda da tela quando o JOGADOR apanha (e um
    /// pouco fixo com a vida baixa). Tudo em POOL criado no começo da partida (instanciar no meio do combate travaria o celular); manchas
    /// têm limite (a mais velha é reaproveitada) e somem sozinhas. Nasce no objeto World pelo WorldGenerator (só em bioma com inimigos) e
    /// lê a lista do <see cref="BloodLibrary"/> em Resources; sem ela, não faz nada (as chamadas estáticas são seguras).
    /// </summary>
    public sealed class BloodEffects : MonoBehaviour
    {
        private static BloodEffects instance;

#if UNITY_EDITOR || DEV_TOOLS
        /// <summary>DEV: multiplica a escala dos respingos e manchas (calibração no aparelho).</summary>
        public static float DEV_ScaleMultiplier = 1f;
#endif

        private const string BaseColorProperty = "_BaseColor";
        private const string SmoothnessProperty = "_Smoothness";
        private const float DecalLift = 0.03f;     // m acima do chão (sem brigar com o terreno)
        private const float DecalStack = 0.003f;   // cada mancha nova um pouco acima (manchas sobrepostas não piscam)
        private const int MaxPending = 32;

        private sealed class Splash
        {
            public GameObject root;
            public ParticleSystem[] systems;
            public float busyUntil;
        }

        private sealed class Decal
        {
            public Transform transform;
            public Renderer renderer;
            public Color baseColor;
            public bool active;
            public float bornAt;
            public float lifetime;
            public float size;
            public float growSeconds;
        }

        private struct Pending
        {
            public float at;
            public bool pool;
            public Vector3 position;
            public Transform follow;
            public float size;
        }

        private BloodLibrary library;
        private WorldGenerator world;
        private readonly List<Splash> lightSplashes = new List<Splash>();
        private readonly List<Splash> heavySplashes = new List<Splash>();
        private int nextLight;
        private int nextHeavy;
        private readonly List<Decal> decals = new List<Decal>();
        private int nextDecal;
        private int decalCounter;
        private readonly List<Pending> pending = new List<Pending>();
        private MaterialPropertyBlock block;
        private readonly RaycastHit[] groundHits = new RaycastHit[8];

        private Image screenImage;
        private float screenHitAlpha;
        private float shownScreenAlpha = -1f;
        private PlayerStats playerStats;
        private float nextPlayerLookup;

        // ---------------------------------------------------------------------------------------------------------------
        // API
        // ---------------------------------------------------------------------------------------------------------------

        /// <summary>Respingo no ponto do acerto, para <paramref name="direction"/> (para longe de quem bateu), e a gota que vira mancha.</summary>
        public static void Hit(Vector3 point, Vector3 direction, BloodHit kind)
        {
            if (instance != null) instance.SpawnHit(point, direction, kind);
        }

        /// <summary>Poça que se espalha debaixo de <paramref name="bone"/> (o quadril de um corpo caído) depois que ele assenta.</summary>
        public static void PoolUnder(Transform bone)
        {
            if (instance == null || bone == null || instance.library == null) return;
            instance.Schedule(new Pending
            {
                at = Time.time + instance.library.poolDelay,
                pool = true,
                follow = bone,
                position = bone.position,
                size = Random.Range(instance.library.poolSize.x, instance.library.poolSize.y)
            });
        }

        /// <summary>Sangue na borda da tela (jogador acertado). <paramref name="strength"/> 0 a 1.</summary>
        public static void ScreenHit(float strength)
        {
            if (instance == null || instance.library == null) return;
            instance.screenHitAlpha = Mathf.Max(instance.screenHitAlpha, instance.library.screenHitAlpha * Mathf.Clamp01(strength));
        }

        // ---------------------------------------------------------------------------------------------------------------
        // Montagem (começo da partida)
        // ---------------------------------------------------------------------------------------------------------------

        private void Awake()
        {
            library = Resources.Load<BloodLibrary>(BloodLibrary.ResourceName);
            if (library == null)
            {
                Debug.LogWarning("Sangue: 'Resources/BloodLibrary' não encontrado. Rode PROCEDURAL_GAME > Effects > Setup Blood Effects.");
                enabled = false;
                return;
            }

            instance = this;
            world = GetComponent<WorldGenerator>();
            block = new MaterialPropertyBlock();

            Transform poolRoot = new GameObject("BloodPool").transform;
            poolRoot.SetParent(transform, false);

            CreateSplashes(library.lightSplashes, lightSplashes, poolRoot);
            CreateSplashes(library.heavySplashes, heavySplashes, poolRoot);
            CreateDecals(poolRoot);
            CopyMaterials(poolRoot);
            reflection = library.reflection;
            ApplyReflection();
            CreateScreen();
        }

        private void OnDestroy()
        {
            if (instance == this) instance = null;
            foreach (Material material in materialCopies) Destroy(material);
            materialCopies.Clear();
        }

        // ---------------------------------------------------------------------------------------------------------------
        // Reflexo (brilho molhado)
        // ---------------------------------------------------------------------------------------------------------------

        // Cópias dos materiais do pacote usados pelos respingos e manchas (uma por material: o asset original não é alterado) e o brilho
        // original de cada uma.
        private readonly List<Material> materialCopies = new List<Material>();
        private readonly List<float> baseSmoothness = new List<float>();
        private float reflection = 1f;

        /// <summary>Fração atual do brilho original do sangue (1 = original, 0 = fosco).</summary>
        public static float Reflection => instance != null ? instance.reflection : 1f;

        /// <summary>Muda o reflexo do sangue (fração do brilho original, 0 a 1). Vale na hora para respingos e manchas.</summary>
        public static void SetReflection(float value)
        {
            if (instance == null) return;
            instance.reflection = Mathf.Clamp01(value);
            instance.ApplyReflection();
        }

        private void CopyMaterials(Transform poolRoot)
        {
            Dictionary<Material, Material> copies = new Dictionary<Material, Material>();
            foreach (Renderer renderer in poolRoot.GetComponentsInChildren<Renderer>(true))
            {
                Material[] materials = renderer.sharedMaterials;
                bool changed = false;
                for (int i = 0; i < materials.Length; i++)
                {
                    Material original = materials[i];
                    if (original == null || !original.HasProperty(SmoothnessProperty)) continue;

                    if (!copies.TryGetValue(original, out Material copy))
                    {
                        copy = new Material(original) { name = original.name + " (Sangue)" };
                        copies.Add(original, copy);
                        materialCopies.Add(copy);
                        baseSmoothness.Add(original.GetFloat(SmoothnessProperty));
                    }

                    materials[i] = copy;
                    changed = true;
                }

                if (changed) renderer.sharedMaterials = materials;
            }
        }

        private void ApplyReflection()
        {
            for (int i = 0; i < materialCopies.Count; i++) materialCopies[i].SetFloat(SmoothnessProperty, baseSmoothness[i] * reflection);
        }

        private void CreateSplashes(GameObject[] prefabs, List<Splash> list, Transform parent)
        {
            if (prefabs == null) return;

            foreach (GameObject prefab in prefabs)
            {
                if (prefab == null) continue;
                for (int i = 0; i < library.poolPerPrefab; i++)
                {
                    GameObject copy = Instantiate(prefab, parent);
                    copy.name = prefab.name;
                    ParticleSystem[] systems = copy.GetComponentsInChildren<ParticleSystem>(true);
                    foreach (ParticleSystem system in systems)
                    {
                        ParticleSystem.MainModule main = system.main;
                        main.playOnAwake = false;
                        main.stopAction = ParticleSystemStopAction.None;
                        main.loop = false;
                        system.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                    }

                    copy.SetActive(false);
                    list.Add(new Splash { root = copy, systems = systems });
                }
            }
        }

        private void CreateDecals(Transform parent)
        {
            if (library.groundDecals == null) return;

            List<GameObject> prefabs = new List<GameObject>();
            foreach (GameObject prefab in library.groundDecals)
            {
                if (prefab != null) prefabs.Add(prefab);
            }
            if (prefabs.Count == 0) return;

            for (int i = 0; i < library.maxDecals; i++)
            {
                GameObject copy = Instantiate(prefabs[i % prefabs.Count], parent);
                Renderer renderer = copy.GetComponentInChildren<Renderer>();
                if (renderer == null)
                {
                    Destroy(copy);
                    continue;
                }

                renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                Material material = renderer.sharedMaterial;
                Color color = material != null && material.HasProperty(BaseColorProperty) ? material.GetColor(BaseColorProperty) : Color.white;
                copy.SetActive(false);
                decals.Add(new Decal { transform = copy.transform, renderer = renderer, baseColor = color });
            }
        }

        // Imagem de tela cheia com o material do pacote; só ligada enquanto há sangue (sem custo de GPU no resto do tempo). Fica abaixo
        // dos controles de toque e da HUD.
        private void CreateScreen()
        {
            if (library.screenMaterial == null || library.screenSprite == null) return;

            RectTransform canvas = UiKit.CreateCanvas(transform, "BloodScreen", -10);
            GraphicRaycaster raycaster = canvas.GetComponent<GraphicRaycaster>();
            if (raycaster != null) Destroy(raycaster);

            GameObject go = new GameObject("Blood", typeof(RectTransform), typeof(Image));
            RectTransform rect = (RectTransform)go.transform;
            rect.SetParent(canvas, false);
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;

            screenImage = go.GetComponent<Image>();
            screenImage.sprite = library.screenSprite;
            screenImage.material = library.screenMaterial;
            screenImage.raycastTarget = false;
            screenImage.color = new Color(1f, 1f, 1f, 0f);
            screenImage.enabled = false;
        }

        // ---------------------------------------------------------------------------------------------------------------
        // Respingo e manchas
        // ---------------------------------------------------------------------------------------------------------------

        private float ScaleMultiplier
        {
            get
            {
#if UNITY_EDITOR || DEV_TOOLS
                return DEV_ScaleMultiplier;
#else
                return 1f;
#endif
            }
        }

        private void SpawnHit(Vector3 point, Vector3 direction, BloodHit kind)
        {
            if (direction.sqrMagnitude < 1e-4f) direction = Vector3.up;
            direction.Normalize();

            bool heavy = kind == BloodHit.Heavy || kind == BloodHit.Fatal;
            float scale = kind switch
            {
                BloodHit.Heavy => library.heavyScale,
                BloodHit.Fatal => library.fatalScale,
                BloodHit.Player => library.playerScale,
                _ => library.lightScale
            } * ScaleMultiplier;

            // Golpe de arma sem respingo pesado no pool: usa o leve (e vice-versa).
            List<Splash> list = heavy && heavySplashes.Count > 0 ? heavySplashes : lightSplashes.Count > 0 ? lightSplashes : heavySplashes;
            if (list.Count > 0)
            {
                Splash splash = list == heavySplashes ? Take(list, ref nextHeavy) : Take(list, ref nextLight);
                Vector3 up = Mathf.Abs(Vector3.Dot(direction, Vector3.up)) > 0.95f ? Vector3.forward : Vector3.up;
                Quaternion rotation = Quaternion.LookRotation(direction, up) * Quaternion.AngleAxis(Random.Range(-25f, 25f), Vector3.forward);

                splash.root.transform.SetPositionAndRotation(point, rotation);
                splash.root.transform.localScale = Vector3.one * scale;
                splash.root.SetActive(true);
                foreach (ParticleSystem system in splash.systems)
                {
                    system.Clear(false);
                    system.Play(false);
                }
                splash.busyUntil = Time.time + library.splashSeconds;
            }

            // A gota cai um pouco à frente do jato (o sangue voa para longe de quem bateu).
            Vector2 range = heavy ? library.heavyDropSize : library.dropSize;
            float size = Random.Range(range.x, range.y) * (kind == BloodHit.Player ? 0.7f : 1f);
            Vector3 flat = new Vector3(direction.x, 0f, direction.z);
            Schedule(new Pending
            {
                at = Time.time + library.dropDelay,
                position = point + flat * (0.35f * scale),
                size = size
            });
        }

        // O próximo do pool: um livre, ou o mais antigo (circular).
        private static Splash Take(List<Splash> list, ref int next)
        {
            for (int i = 0; i < list.Count; i++)
            {
                Splash candidate = list[(next + i) % list.Count];
                if (!candidate.root.activeSelf || Time.time >= candidate.busyUntil)
                {
                    next = (next + i + 1) % list.Count;
                    return candidate;
                }
            }

            Splash oldest = list[next];
            next = (next + 1) % list.Count;
            return oldest;
        }

        private void Schedule(Pending item)
        {
            if (pending.Count >= MaxPending) pending.RemoveAt(0);
            pending.Add(item);
        }

        private void PlaceDecal(Vector3 near, float size, bool pool)
        {
            if (decals.Count == 0 || !TryGround(near, out Vector3 point, out Vector3 normal)) return;

            Decal decal = decals[nextDecal];
            nextDecal = (nextDecal + 1) % decals.Count;

            Vector3 tangent = Vector3.ProjectOnPlane(Quaternion.Euler(0f, Random.Range(0f, 360f), 0f) * Vector3.forward, normal);
            if (tangent.sqrMagnitude < 1e-4f) tangent = Vector3.ProjectOnPlane(Vector3.right, normal);

            // O quadrado do pacote olha para -Z: -Z na normal do chão = deitado no relevo.
            decalCounter = (decalCounter + 1) % 20;
            decal.transform.SetPositionAndRotation(point + normal * (DecalLift + decalCounter * DecalStack), Quaternion.LookRotation(-normal, tangent.normalized));
            decal.size = size * ScaleMultiplier;
            decal.growSeconds = pool ? library.poolGrowSeconds : 0.15f;
            decal.lifetime = pool ? library.decalLifetime * 2f : library.decalLifetime;
            decal.bornAt = Time.time;
            decal.active = true;
            decal.transform.gameObject.SetActive(true);
            UpdateDecal(decal);
        }

        // Chão debaixo do ponto: terreno ou pedra (WalkableSurface) por raio; sem colisor ali, a altura do relevo. Na água não há mancha.
        private bool TryGround(Vector3 near, out Vector3 point, out Vector3 normal)
        {
            point = near;
            normal = Vector3.up;

            if (world != null && world.Lakes != null && world.Lakes.Query(near.x, near.z, out float d, out _, out _) && d < 0.5f) return false;

            int count = Physics.RaycastNonAlloc(near + Vector3.up * 1.5f, Vector3.down, groundHits, 8f, ~0, QueryTriggerInteraction.Ignore);
            float best = float.MaxValue;
            bool found = false;
            for (int i = 0; i < count; i++)
            {
                RaycastHit hit = groundHits[i];
                if (hit.distance >= best || hit.collider.GetComponentInParent<WalkableSurface>() == null) continue;
                best = hit.distance;
                point = hit.point;
                normal = hit.normal;
                found = true;
            }

            if (found) return true;
            if (world == null) return false;

            const float Step = 0.5f;
            float h = world.GetHeight(near.x, near.z);
            float dx = world.GetHeight(near.x + Step, near.z) - world.GetHeight(near.x - Step, near.z);
            float dz = world.GetHeight(near.x, near.z + Step) - world.GetHeight(near.x, near.z - Step);
            point = new Vector3(near.x, h, near.z);
            normal = new Vector3(-dx, 2f * Step, -dz).normalized;
            return true;
        }

        private void UpdateDecal(Decal decal)
        {
            float age = Time.time - decal.bornAt;
            if (age >= decal.lifetime)
            {
                decal.active = false;
                decal.transform.gameObject.SetActive(false);
                return;
            }

            // Espalha (rápido na gota, devagar na poça: começa forte e desacelera) e some no fim.
            float grow = Mathf.Clamp01(age / decal.growSeconds);
            grow = 1f - (1f - grow) * (1f - grow);
            float size = decal.size * Mathf.Lerp(0.25f, 1f, grow);
            decal.transform.localScale = new Vector3(size, size, 1f);

            float fade = Mathf.Clamp01((decal.lifetime - age) / library.decalFadeSeconds);
            Color color = decal.baseColor;
            color.a *= fade;
            decal.renderer.GetPropertyBlock(block);
            block.SetColor(BaseColorProperty, color);
            decal.renderer.SetPropertyBlock(block);
        }

        // ---------------------------------------------------------------------------------------------------------------
        // Atualização
        // ---------------------------------------------------------------------------------------------------------------

        private void Update()
        {
            for (int i = pending.Count - 1; i >= 0; i--)
            {
                Pending item = pending[i];
                if (Time.time < item.at) continue;
                pending.RemoveAt(i);
                PlaceDecal(item.follow != null ? item.follow.position : item.position, item.size, item.pool);
            }

            for (int i = 0; i < decals.Count; i++)
            {
                if (decals[i].active) UpdateDecal(decals[i]);
            }

            ReleaseSplashes(lightSplashes);
            ReleaseSplashes(heavySplashes);
            UpdateScreen();
        }

        private static void ReleaseSplashes(List<Splash> list)
        {
            foreach (Splash splash in list)
            {
                if (splash.root.activeSelf && Time.time >= splash.busyUntil) splash.root.SetActive(false);
            }
        }

        private void UpdateScreen()
        {
            if (screenImage == null) return;

            screenHitAlpha = Mathf.MoveTowards(screenHitAlpha, 0f, Time.deltaTime * library.screenHitAlpha / library.screenFadeSeconds);

            // Vida baixa: um pouco de sangue fixo na borda, mais forte quanto menos vida.
            float lowLife = 0f;
            if (playerStats == null && Time.unscaledTime >= nextPlayerLookup)
            {
                nextPlayerLookup = Time.unscaledTime + 1f;
                GameObject player = GameObject.FindGameObjectWithTag("Player");
                if (player != null) playerStats = player.GetComponent<PlayerStats>();
            }
            if (playerStats != null && !playerStats.IsDead && library.lowLifeThreshold > 0f && playerStats.Life < library.lowLifeThreshold)
            {
                lowLife = library.lowLifeAlpha * (1f - playerStats.Life / library.lowLifeThreshold);
            }

            float alpha = Mathf.Max(screenHitAlpha, lowLife);
            if (Mathf.Abs(alpha - shownScreenAlpha) < 0.004f) return;

            shownScreenAlpha = alpha;
            screenImage.enabled = alpha > 0.004f;
            screenImage.color = new Color(1f, 1f, 1f, alpha);
        }
    }
}
