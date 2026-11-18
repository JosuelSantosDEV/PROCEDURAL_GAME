using System.Collections.Generic;
using PROCEDURAL_GAME.World;
using Unity.Mathematics;
using UnityEngine;

namespace PROCEDURAL_GAME.Enemies
{
    /// <summary>
    /// Zumbis pelo mundo (fase 4). O mundo é dividido em células de <see cref="cellSize"/>; cada célula tem uma VAGA de zumbi (de dia) e
    /// uma segunda que só vale à noite (o dobro), cada uma com posição, rotação e tipo sorteados por seed + célula + vaga: o mesmo lugar
    /// sempre tem a mesma zumbi, como as árvores. Vaga perto do jogador (até <see cref="activationRadius"/>) vira uma zumbi ativa, desde que:
    /// a pelo menos <see cref="minSpawnDistance"/> dele e escondida (fora da câmera ou atrás de neblina densa), fora da área segura do início,
    /// fora da água, não morta nesta partida e dentro do limite de <see cref="maxActive"/> vivas (as vagas mais próximas primeiro).
    /// Viva e longe (além de <see cref="despawnRadius"/>) sem estar perseguindo: sai de cena e volta à vaga (reaparece se o jogador voltar).
    /// Morta: a vaga é registrada (não volta na partida; não é gravado em disco) e o corpo some depois de <see cref="corpseSeconds"/>, fora
    /// da vista. As zumbis são reaproveitadas (pool por tipo): criar um personagem com Animator no meio do jogo travaria o celular.
    /// Fica no objeto World; criado pelo WorldGenerator se o bioma tem inimigos.
    /// </summary>
    [DefaultExecutionOrder(-80)]
    public sealed class EnemySpawner : MonoBehaviour
    {
        private sealed class Active
        {
            public long key;
            public GameObject prefab;
            public Zombie zombie;
            public ZombieBrain brain;
            public float diedAt = -1f;
        }

        private const int Salt = 7331;

        [Tooltip("Lado da célula (m): uma vaga de zumbi por célula de dia (≈ 1 a cada 100 x 100 m).")]
        [SerializeField, Min(20f)] private float cellSize = 100f;

        [Tooltip("Chance de cada vaga ter zumbi (o resto fica vazio: trechos de calma).")]
        [SerializeField, Range(0f, 1f)] private float spawnChance = 0.85f;

        [Tooltip("À noite cada célula ganha uma segunda vaga (o dobro de zumbis). Noite = NightLevel acima disto.")]
        [SerializeField, Range(0f, 1f)] private float nightThreshold = 0.5f;

        [Tooltip("Máximo de zumbis VIVAS ativas ao mesmo tempo (desempenho no celular: cada uma tem ~19 mil triângulos).")]
        [SerializeField, Min(1)] private int maxActive = 4;

        [Tooltip("Uma vaga só vira zumbi a pelo menos esta distância (m) do jogador: nunca aparece do nada na frente dele.")]
        [SerializeField, Min(5f)] private float minSpawnDistance = 45f;

        [Tooltip("Vagas até esta distância (m) do jogador viram zumbis ativas.")]
        [SerializeField, Min(20f)] private float activationRadius = 110f;

        [Tooltip("Zumbi viva além desta distância (m), sem estar perseguindo, sai de cena (a vaga continua: volta se o jogador voltar).")]
        [SerializeField, Min(30f)] private float despawnRadius = 160f;

        [Tooltip("Nenhuma vaga a menos desta distância (m) do ponto inicial do jogador (0, 0): tempo para se orientar.")]
        [SerializeField, Min(0f)] private float safeRadius = 80f;

        [Tooltip("Chance de cada zumbi ter uma VIDA EXTRA: cai como morta, fica uns segundos no chão e se levanta (Zombie Stand Up 2). Sorteada por vaga: a mesma zumbi sempre tem ou não.")]
        [SerializeField, Range(0f, 1f)] private float extraLifeChance = 0.35f;

        [Tooltip("Tempo (s) que o corpo fica caído antes de sumir (só some fora da vista).")]
        [SerializeField, Min(1f)] private float corpseSeconds = 30f;

        [Tooltip("Intervalo (s) entre as verificações de vagas. No máximo uma zumbi nova por verificação (o custo de ativar fica espalhado).")]
        [SerializeField, Min(0.1f)] private float checkInterval = 0.5f;

#if UNITY_EDITOR || DEV_TOOLS
        /// <summary>Ferramenta DEV: para de criar zumbis e tira as vivas de cena (para testar o resto sem ser atacado).</summary>
        public static bool DEV_SpawningOff { get; set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void DEV_ClearStatics() => DEV_SpawningOff = false;
#endif

        private readonly Dictionary<long, Active> active = new Dictionary<long, Active>();
        private readonly HashSet<long> killed = new HashSet<long>();
        private readonly Dictionary<GameObject, Stack<Zombie>> pool = new Dictionary<GameObject, Stack<Zombie>>();
        private readonly List<(long key, Vector3 position, float distance, int slot, int cellX, int cellZ)> candidates = new List<(long, Vector3, float, int, int, int)>();
        private readonly List<long> toRemove = new List<long>();

        private WorldGenerator world;
        private GameObject[] prefabs;
        private Transform poolRoot;
        private float checkTimer;

        /// <summary>Zumbis vivas ativas agora.</summary>
        public int LivingCount { get; private set; }

        private void Start()
        {
            world = GetComponent<WorldGenerator>();
            BiomeProfile biome = world != null ? world.Biome : null;
            prefabs = biome != null ? biome.enemies : null;

            if (world == null || prefabs == null || prefabs.Length == 0)
            {
                enabled = false;
                return;
            }

            poolRoot = new GameObject("Enemies").transform;
        }

        private void Update()
        {
            checkTimer -= Time.deltaTime;
            if (checkTimer > 0f) return;
            checkTimer = checkInterval;

            Vector3 player = world.TargetPosition;

#if UNITY_EDITOR || DEV_TOOLS
            if (DEV_SpawningOff)
            {
                RemoveAll();
                return;
            }
#endif

            UpdateActive(player);
            SpawnNearest(player);
        }

        // ---------------------------------------------------------------------------------------------------------------
        // Zumbis ativas: sair de cena, corpos
        // ---------------------------------------------------------------------------------------------------------------

        private void UpdateActive(Vector3 player)
        {
            toRemove.Clear();
            LivingCount = 0;

            foreach (KeyValuePair<long, Active> pair in active)
            {
                Active item = pair.Value;
                if (item.zombie == null)
                {
                    toRemove.Add(pair.Key);
                    continue;
                }

                if (item.zombie.IsDead)
                {
                    // Corpo: some depois de um tempo, mas nunca à vista.
                    if (item.diedAt < 0f) item.diedAt = Time.time;
                    if (Time.time - item.diedAt >= corpseSeconds && !item.zombie.IsVisible) toRemove.Add(pair.Key);
                    continue;
                }

                LivingCount++;

                // Longe e sem perseguir (nem devorando): volta à vaga; reaparece se o jogador voltar.
                bool busy = item.zombie.IsFeeding || (item.brain != null && item.brain.Current == ZombieBrain.Mode.Chasing);
                if (!busy && FlatDistance(item.zombie.transform.position, player) > despawnRadius && !item.zombie.IsVisible)
                {
                    toRemove.Add(pair.Key);
                    LivingCount--;
                }
            }

            foreach (long key in toRemove)
            {
                if (active.TryGetValue(key, out Active item)) Release(item);
                active.Remove(key);
            }
        }

        // ---------------------------------------------------------------------------------------------------------------
        // Vagas: quais viram zumbis
        // ---------------------------------------------------------------------------------------------------------------

        private void SpawnNearest(Vector3 player)
        {
            if (LivingCount >= maxActive) return;

            candidates.Clear();
            bool night = NightLevel.Amount > nightThreshold;
            int slots = night ? 2 : 1;

            int minX = Mathf.FloorToInt((player.x - activationRadius) / cellSize);
            int maxX = Mathf.FloorToInt((player.x + activationRadius) / cellSize);
            int minZ = Mathf.FloorToInt((player.z - activationRadius) / cellSize);
            int maxZ = Mathf.FloorToInt((player.z + activationRadius) / cellSize);

            for (int cz = minZ; cz <= maxZ; cz++)
            {
                for (int cx = minX; cx <= maxX; cx++)
                {
                    for (int slot = 0; slot < slots; slot++)
                    {
                        long key = Key(cx, cz, slot);
                        if (active.ContainsKey(key) || killed.Contains(key)) continue;
                        if (!TryGetSlot(cx, cz, slot, out Vector3 position)) continue;

                        float distance = FlatDistance(position, player);
                        if (distance > activationRadius || distance < minSpawnDistance) continue;

                        candidates.Add((key, position, distance, slot, cx, cz));
                    }
                }
            }

            if (candidates.Count == 0) return;

            candidates.Sort((a, b) => a.distance.CompareTo(b.distance));

            // Uma por verificação: a mais próxima que esteja escondida do jogador.
            foreach (var candidate in candidates)
            {
                if (!IsHidden(candidate.position, candidate.distance)) continue;

                Spawn(candidate.key, candidate.position, candidate.cellX, candidate.cellZ, candidate.slot);
                return;
            }
        }

        /// <summary>
        /// Posição da vaga (ou falso: vaga vazia, na água ou na área segura). Só depende de seed + célula + vaga: sempre a mesma.
        /// </summary>
        private bool TryGetSlot(int cellX, int cellZ, int slot, out Vector3 position)
        {
            position = default;
            if (Unit(cellX, cellZ, slot, 0) >= spawnChance) return false;

            // Longe das bordas da célula: duas vagas vizinhas não ficam coladas.
            float x = (cellX + 0.15f + 0.7f * Unit(cellX, cellZ, slot, 1)) * cellSize;
            float z = (cellZ + 0.15f + 0.7f * Unit(cellX, cellZ, slot, 2)) * cellSize;
            if (x * x + z * z < safeRadius * safeRadius) return false;

            LakeMap lakes = world.Lakes;
            if (lakes != null && lakes.ShoreDistance(x, z) < 3f) return false;

            position = new Vector3(x, world.GetHeight(x, z), z);
            return true;
        }

        // Escondida = fora da câmera, ou atrás de neblina que já cobre ~90% (exp²: 1 - e^(-(d·densidade)²) = 0,9 em d ≈ 1,52/densidade).
        private static bool IsHidden(Vector3 position, float distance)
        {
            Camera cam = Camera.main;
            if (cam == null) return true;

            Vector3 viewport = cam.WorldToViewportPoint(position + Vector3.up * 1.5f);
            bool onScreen = viewport.z > 0f && viewport.x > -0.1f && viewport.x < 1.1f && viewport.y > -0.1f && viewport.y < 1.1f;
            if (!onScreen) return true;

            if (!RenderSettings.fog || RenderSettings.fogMode != FogMode.ExponentialSquared) return false;
            float hiddenFrom = 1.52f / Mathf.Max(0.0001f, RenderSettings.fogDensity);
            return distance >= hiddenFrom;
        }

        private void Spawn(long key, Vector3 position, int cellX, int cellZ, int slot)
        {
            GameObject prefab = prefabs[Mathf.Min(prefabs.Length - 1, (int)(Unit(cellX, cellZ, slot, 3) * prefabs.Length))];
            if (prefab == null) return;

            Quaternion rotation = Quaternion.Euler(0f, Unit(cellX, cellZ, slot, 4) * 360f, 0f);
            Zombie zombie = Acquire(prefab, position, rotation);
            if (zombie == null) return;

            zombie.SetExtraLife(Unit(cellX, cellZ, slot, 5) < extraLifeChance);

            Active item = new Active { key = key, prefab = prefab, zombie = zombie, brain = zombie.GetComponent<ZombieBrain>() };
            if (item.brain != null) item.brain.ResetBrain(position);

            zombie.Died += OnZombieDied;
            active[key] = item;
            LivingCount++;
        }

        private void OnZombieDied(Zombie zombie)
        {
            foreach (KeyValuePair<long, Active> pair in active)
            {
                if (pair.Value.zombie != zombie) continue;

                killed.Add(pair.Key);
                pair.Value.diedAt = Time.time;
                return;
            }
        }

        // ---------------------------------------------------------------------------------------------------------------
        // Pool
        // ---------------------------------------------------------------------------------------------------------------

        private Zombie Acquire(GameObject prefab, Vector3 position, Quaternion rotation)
        {
            if (pool.TryGetValue(prefab, out Stack<Zombie> stack) && stack.Count > 0)
            {
                Zombie reused = stack.Pop();
                reused.transform.SetPositionAndRotation(position, rotation);
                reused.gameObject.SetActive(true);
                reused.ResetState();
                return reused;
            }

            GameObject created = Instantiate(prefab, position, rotation, poolRoot);
            return created.GetComponent<Zombie>();
        }

        private void Release(Active item)
        {
            if (item.zombie == null) return;

            item.zombie.Died -= OnZombieDied;
            item.zombie.gameObject.SetActive(false);

            if (!pool.TryGetValue(item.prefab, out Stack<Zombie> stack))
            {
                stack = new Stack<Zombie>();
                pool[item.prefab] = stack;
            }

            stack.Push(item.zombie);
        }

#if UNITY_EDITOR || DEV_TOOLS
        // Tira todas as VIVAS de cena (as vagas continuam: voltam ao religar).
        private void RemoveAll()
        {
            toRemove.Clear();
            foreach (KeyValuePair<long, Active> pair in active)
            {
                if (pair.Value.zombie == null || !pair.Value.zombie.IsDead) toRemove.Add(pair.Key);
            }

            foreach (long key in toRemove)
            {
                Release(active[key]);
                active.Remove(key);
            }

            LivingCount = 0;
        }
#endif

        // ---------------------------------------------------------------------------------------------------------------

        private static long Key(int cellX, int cellZ, int slot)
        {
            return ((long)(cellX & 0x3FFFFFFF) << 32) | ((long)(cellZ & 0x3FFFFFFF) << 2) | (long)(slot & 3);
        }

        // Número de 0 a 1 que só depende de seed + célula + vaga + índice.
        private float Unit(int cellX, int cellZ, int slot, int index)
        {
            uint h = math.hash(new int4(world.Seed ^ Salt, cellX, cellZ, slot * 31 + index));
            return (h & 0xFFFFFFu) / 16777216f;
        }

        private static float FlatDistance(Vector3 a, Vector3 b)
        {
            float dx = a.x - b.x;
            float dz = a.z - b.z;
            return Mathf.Sqrt(dx * dx + dz * dz);
        }
    }
}
