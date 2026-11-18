using PROCEDURAL_GAME.Player;
using PROCEDURAL_GAME.World;
using UnityEngine;

namespace PROCEDURAL_GAME.Enemies
{
    /// <summary>
    /// Cérebro do zumbi (fase 2): percepção e decisão, sem NavMesh (que não existe no mundo procedural). A cada <see cref="thinkInterval"/>
    /// (escalonado entre zumbis) decide o que fazer e pede ao <see cref="Zombie"/> uma direção e uma velocidade; o corpo executa a cada frame.
    ///
    /// Estados: VAGANDO (anda devagar até pontos sorteados perto de onde nasceu) → PERSEGUINDO (viu ou ouviu o jogador: vai até ele) →
    /// PROCURANDO (perdeu o jogador: vai até onde o viu por último) → volta a vagar. Perto e de frente, ATACA.
    /// GRITO: ao descobrir o jogador (vindo de vagar ou procurar), para, encara e grita antes de perseguir; não grita colada nele, nem
    /// quando o alerta foi um golpe, nem de novo antes de <see cref="screamCooldown"/>. CORRIDA em arrancadas: logo depois do grito e,
    /// depois, quando o jogador se afasta além de <see cref="runStartDistance"/>; corre por <see cref="runBurstSeconds"/>, descansa
    /// <see cref="runRestSeconds"/>; perto (<see cref="runStopDistance"/>) volta a andar para a aproximação e o ataque. A corrida tem teto
    /// abaixo da do jogador (Zombie.maxRunSpeed): correndo, ele sempre escapa, gastando energia.
    ///
    /// Percepção (estilo Silent Hill: lenta, mas não desiste fácil):
    /// - Visão: cone à frente, alcance fixo <see cref="sightDistance"/> (≈ onde a neblina padrão esconde o jogador); à noite enxerga
    ///   menos, mas a LANTERNA acesa denuncia o jogador de longe e de qualquer ângulo; troncos e morros bloqueiam (raio).
    /// - Audição: correr faz barulho de longe; andar, só de perto; colado nela, sempre percebe.
    /// - Levar um golpe deixa alerta. Jogador mergulhado não é visto.
    /// Desvio: testa a direção desejada e leques para os lados (mesmo capsule cast do corpo + água proibida) e escolhe a mais próxima da
    /// desejada que esteja livre, mantendo o mesmo lado enquanto der (não fica indecisa na frente de um tronco). Presa = contorno forçado.
    /// </summary>
    [RequireComponent(typeof(Zombie))]
    public sealed class ZombieBrain : MonoBehaviour
    {
        public enum Mode
        {
            Wandering,
            Chasing,
            Searching
        }

        // Ângulos testados para os lados da direção desejada (graus), na ordem de preferência.
        private static readonly float[] SteerAngles = { 0f, 25f, 50f, 75f, 100f, 135f };

        [Tooltip("Intervalo entre decisões (s). O movimento é por frame; só a decisão é espaçada.")]
        [SerializeField] private float thinkInterval = 0.2f;

        [Tooltip("Perto do jogador (alcance do ataque + 1,5 m) decide com este intervalo (s): vira e ataca sem esperar.")]
        [SerializeField] private float closeThinkInterval = 0.08f;

        [Header("Velocidades (fração da velocidade natural do clipe de andar)")]
        [Tooltip("Vagando: arrasta os pés devagar (a animação acompanha). 0,875 = 25% acima dos 0,7 anteriores (pedido do usuário).")]
        [SerializeField, Range(0.2f, 1.8f)] private float wanderSpeedFraction = 0.875f;

        [Tooltip("Perseguindo andando, fração do passo natural, com a animação acelerada junto. 1,625 = 25% acima dos 1,3 anteriores (pedido do usuário: andar mais ágil).")]
        [SerializeField, Range(0.5f, 1.8f)] private float chaseSpeedFraction = 1.625f;

        [Header("Grito")]
        [Tooltip("Tempo mínimo entre dois gritos (s).")]
        [SerializeField] private float screamCooldown = 25f;

        [Tooltip("Não grita se o jogador já estiver mais perto que isto (m): ataca direto.")]
        [SerializeField] private float screamMinDistance = 5f;

        [Header("Corrida (arrancadas)")]
        [Tooltip("Duração de cada arrancada (s).")]
        [SerializeField] private float runBurstSeconds = 5f;

        [Tooltip("Descanso entre arrancadas (s), andando.")]
        [SerializeField] private float runRestSeconds = 8f;

        [Tooltip("Nova arrancada só com o jogador além desta distância (m).")]
        [SerializeField] private float runStartDistance = 12f;

        [Tooltip("Perto do jogador (m) deixa de correr: chega andando para atacar.")]
        [SerializeField] private float runStopDistance = 5f;

        [Tooltip("Longe do jogador (m): corre SEMPRE (sem descanso) até chegar a 'Run Stop Distance'. Dificulta fugir abrindo distância (pedido do usuário).")]
        [SerializeField] private float alwaysRunDistance = 30f;

        [Header("Visão")]
        [Tooltip("Alcance da visão de dia (m). Fixo de propósito: NÃO segue a neblina do jogo, que muda com a opção Raio de visão do menu Desempenho (com gráficos mais baixos o jogador seria visto menos). 38 m ≈ onde a neblina do raio Médio cobre ~75%.")]
        [SerializeField] private float sightDistance = 38f;

        [Tooltip("Metade do ângulo do cone de visão (graus).")]
        [SerializeField, Range(10f, 180f)] private float sightHalfAngle = 65f;

        [Tooltip("À noite, sem lanterna: fração do alcance que sobra.")]
        [SerializeField, Range(0.1f, 1f)] private float darkSightFactor = 0.45f;

        [Tooltip("À noite, com a lanterna acesa: o alcance é multiplicado por isto (ela vê a luz) e o cone vira 360°.")]
        [SerializeField, Range(1f, 3f)] private float lampSightFactor = 1.6f;

        [Tooltip("Altura dos olhos como fração da altura do corpo.")]
        [SerializeField, Range(0.5f, 1f)] private float eyeHeightFraction = 0.92f;

        [Header("Audição")]
        [Tooltip("Ouve o jogador CORRENDO até esta distância (m).")]
        [SerializeField] private float hearRunningDistance = 24f;

        [Tooltip("Ouve o jogador ANDANDO até esta distância (m).")]
        [SerializeField] private float hearWalkingDistance = 8f;

        [Tooltip("Colado nela (m): percebe sempre, até parado.")]
        [SerializeField] private float touchDistance = 3f;

        [Header("Memória")]
        [Tooltip("Sem ver nem ouvir o jogador por este tempo (s), desiste de seguir e vai até onde o viu por último.")]
        [SerializeField] private float memorySeconds = 6f;

        [Tooltip("Tempo máximo procurando (s) antes de voltar a vagar.")]
        [SerializeField] private float searchSeconds = 15f;

        [Header("Vagar")]
        [Tooltip("Raio (m) em volta do ponto de origem onde ela vaga.")]
        [SerializeField] private float wanderRadius = 18f;

        [Tooltip("Desiste de um ponto de vagar depois deste tempo (s) e sorteia outro.")]
        [SerializeField] private float wanderPointTimeout = 12f;

        [Header("Ataque")]
        [Tooltip("Distância horizontal MÁXIMA (m) para atacar. A distância usada é a menor entre esta e a de alcance da mão medida no clipe (Zombie.AttackStartDistance): ela se aproxima até a mão alcançar o jogador.")]
        [SerializeField] private float attackRange = 2.8f;

        [Tooltip("Só ataca com o jogador dentro deste ângulo à frente (graus). Durante o golpe ela continua virando para ele.")]
        [SerializeField] private float attackHalfAngle = 50f;

        [Tooltip("Espera depois de um ataque antes do próximo (s): o jogador acertado tem tempo de se recuperar e reagir (antes 0,8 s o prendia).")]
        [SerializeField] private float attackCooldown = 1.4f;

        [Header("Desvio")]
        [Tooltip("Distância à frente testada para escolher a direção (m).")]
        [SerializeField] private float lookAhead = 3f;

        [Tooltip("Se andou menos que esta fração do esperado em 'Stuck Window' segundos, está presa: contorna pelo lado por um tempo.")]
        [SerializeField, Range(0.05f, 0.9f)] private float stuckFraction = 0.3f;

        [SerializeField] private float stuckWindow = 1.5f;

        private readonly RaycastHit[] sightHits = new RaycastHit[16];

        private Zombie zombie;
        private Transform player;
        private PlayerMovement playerMovement;
        private PlayerStats playerStats;
        private HeadLamp playerLamp;

        private Vector3 home;
        private Vector3 wanderPoint;
        private float wanderTimer;
        private Vector3 lastKnown;
        private float lostTimer;
        private float searchTimer;
        private float thinkTimer;
        private float attackTimer;
        private float screamTimer;
        private float runTimer;
        private float runRestTimer;
        private bool burstAfterScream;
        private bool longRun;
        private bool closeToPlayer;

        private int steerSide = 1;
        private Vector3 stuckFrom;
        private float stuckTimer;
        private float detourTimer;
        private Vector3 detourDirection;

        private Random.State randomState;

        public Mode Current { get; private set; } = Mode.Wandering;

        /// <summary>Texto para a ferramenta DEV: estado, sentido que percebeu o jogador e distância.</summary>
        public string DebugText { get; private set; } = string.Empty;

        private void Awake()
        {
            zombie = GetComponent<Zombie>();
        }

        private void OnEnable()
        {
            // Cada zumbi decide num instante diferente: não pesam todos no mesmo frame.
            thinkTimer = Random.value * thinkInterval;
        }

        private void OnDisable()
        {
            if (zombie != null) zombie.SetMove(Vector3.zero, 0f);
            DebugText = "IA desligada";
        }

        private void Start()
        {
            home = transform.position;
            InitRandom();

            GameObject tagged = GameObject.FindGameObjectWithTag("Player");
            if (tagged != null)
            {
                player = tagged.transform;
                playerMovement = tagged.GetComponent<PlayerMovement>();
                playerStats = tagged.GetComponent<PlayerStats>();
                playerLamp = tagged.GetComponentInChildren<HeadLamp>();
            }


            PickWanderPoint();
            stuckFrom = transform.position;
        }

        // Sorteio próprio por zumbi (posição de origem): vagar não depende da ordem dos outros sorteios do jogo.
        private void InitRandom()
        {
            Random.State saved = Random.state;
            Random.InitState(Mathf.RoundToInt(home.x * 73.1f + home.z * 19.7f));
            randomState = Random.state;
            Random.state = saved;
        }

        /// <summary>
        /// Volta ao começo, vagando em volta de <paramref name="origin"/> (usado pelo EnemySpawner ao reaproveitar a zumbi em outro lugar).
        /// </summary>
        public void ResetBrain(Vector3 origin)
        {
            home = origin;
            InitRandom();

            Current = Mode.Wandering;
            lostTimer = 0f;
            searchTimer = 0f;
            attackTimer = 0f;
            screamTimer = 0f;
            runTimer = 0f;
            runRestTimer = 0f;
            longRun = false;
            burstAfterScream = false;
            detourTimer = 0f;
            stuckTimer = 0f;
            stuckFrom = origin;
            thinkTimer = Random.value * thinkInterval;

            PickWanderPoint();
        }

        private void Update()
        {
            float dt = Time.deltaTime;
            if (dt <= 0f) return;

            attackTimer -= dt;
            detourTimer -= dt;
            screamTimer -= dt;

            // Arrancada em andamento conta o tempo; ao acabar, começa o descanso.
            if (runTimer > 0f)
            {
                runTimer -= dt;
                if (runTimer <= 0f) runRestTimer = runRestSeconds;
            }
            else
            {
                runRestTimer -= dt;
            }

            thinkTimer -= dt;
            if (thinkTimer > 0f) return;

            float interval = closeToPlayer ? closeThinkInterval : thinkInterval;
            float elapsed = interval - thinkTimer;
            thinkTimer = Mathf.Max(thinkTimer + interval, 0f);
            Think(Mathf.Max(elapsed, interval));
        }

        // ---------------------------------------------------------------------------------------------------------------
        // Decisão
        // ---------------------------------------------------------------------------------------------------------------

        private void Think(float dt)
        {
            if (zombie.Current == Zombie.State.Dead)
            {
                DebugText = "Morta";
                return;
            }

            // Matou o jogador: o corpo vai até ele e devora sozinho; o cérebro não decide mais nada.
            if (zombie.IsFeeding)
            {
                DebugText = zombie.Current == Zombie.State.Devouring ? "Devorando" : "Indo devorar";
                return;
            }

            // Golpe ou reação em andamento: o corpo cuida (root motion); o cérebro só volta quando ela voltar a andar.
            if (zombie.Current != Zombie.State.Walking)
            {
                if (zombie.WasHit) BecomeAlert();
                DebugText = StateName(zombie.Current);
                return;
            }

            // Ataque interrompido (o jogador escapou do alcance): pode atacar de novo assim que alcançá-lo.
            if (zombie.ConsumeAttackCancelled()) attackTimer = Mathf.Min(attackTimer, 0.3f);

            // Acabou de gritar: sai correndo.
            if (burstAfterScream)
            {
                burstAfterScream = false;
                if (zombie.CanRun) StartBurst();
            }

            bool playerAlive = player != null && (playerStats == null || !playerStats.IsDead);
            closeToPlayer = playerAlive && Flat(player.position - transform.position).magnitude <= attackRange + 1.5f;
            string sense = playerAlive ? Perceive() : null;

            bool alertedByHit = zombie.WasHit;
            if (alertedByHit) BecomeAlert();

            if (sense != null)
            {
                bool discovered = Current != Mode.Chasing && !alertedByHit;
                lastKnown = player.position;
                lostTimer = 0f;
                Current = Mode.Chasing;

                // Descobriu o jogador agora: para e grita (o corpo cuida; ao terminar, sai em arrancada).
                if (discovered && TryScream()) return;
            }
            else if (Current == Mode.Chasing)
            {
                lostTimer += dt;
                if (lostTimer >= memorySeconds || !playerAlive)
                {
                    Current = playerAlive ? Mode.Searching : Mode.Wandering;
                    searchTimer = 0f;
                }
            }

            float natural = zombie.NaturalWalkSpeed;
            Vector3 position = transform.position;

            switch (Current)
            {
                case Mode.Chasing:
                {
                    // Perseguindo, segue o jogador AO VIVO enquanto o percebe (ou por pouco tempo depois): não o ponto velho.
                    Vector3 goal = lostTimer <= 0f ? player.position : lastKnown;
                    float distance = Flat(goal - position).magnitude;

                    if (lostTimer <= 0f && TryAttack(distance)) return;

                    if (distance <= zombie.Radius + 0.6f)
                    {
                        zombie.SetMove(Vector3.zero, 0f);
                        zombie.SetLookPoint(goal);
                    }
                    else
                    {
                        bool run = ShouldRun(distance);
                        Steer(goal, run ? zombie.RunSpeed : natural * chaseSpeedFraction, dt, run);
                    }

                    break;
                }

                case Mode.Searching:
                {
                    searchTimer += dt;
                    if (Flat(lastKnown - position).magnitude < 2f || searchTimer >= searchSeconds)
                    {
                        Current = Mode.Wandering;
                        home = position;
                        PickWanderPoint();
                        goto case Mode.Wandering;
                    }

                    Steer(lastKnown, natural * chaseSpeedFraction, dt);
                    break;
                }

                case Mode.Wandering:
                default:
                {
                    wanderTimer += dt;
                    if (Flat(wanderPoint - position).magnitude < 1.5f || wanderTimer >= wanderPointTimeout) PickWanderPoint();

                    Steer(wanderPoint, natural * wanderSpeedFraction, dt);
                    break;
                }
            }

            string running = (runTimer > 0f || longRun) && Current == Mode.Chasing ? " correndo" : string.Empty;
            DebugText = $"{ModeName(Current)}{running}{(sense != null ? $" ({sense})" : string.Empty)}  {(player != null ? Flat(player.position - position).magnitude : 0f):0} m  vel {zombie.CurrentSpeed:0.0}";
        }

        private void BecomeAlert()
        {
            zombie.WasHit = false;
            if (player == null) return;

            lastKnown = player.position;
            lostTimer = 0f;
            Current = Mode.Chasing;
        }

        private bool TryScream()
        {
            if (!zombie.CanScream || screamTimer > 0f || player == null) return false;
            if (Flat(player.position - transform.position).magnitude < screamMinDistance) return false;
            if (!zombie.Scream()) return false;

            screamTimer = screamCooldown;
            burstAfterScream = true;
            DebugText = "Gritando";
            return true;
        }

        // Longe (≥ alwaysRunDistance): corre sem parar até chegar perto. Senão: corre na arrancada em curso (menos perto do jogador) ou
        // começa outra se ele se afastou e o descanso acabou.
        private bool ShouldRun(float distance)
        {
            if (!zombie.CanRun || lostTimer > 0f)
            {
                longRun = false;
                return false;
            }

            if (!longRun && distance >= alwaysRunDistance)
            {
                longRun = true;
                if (runTimer <= 0f) zombie.ChooseNextRunVariant();
            }

            if (longRun)
            {
                if (distance > runStopDistance) return true;

                longRun = false;
                runTimer = 0f;
                runRestTimer = runRestSeconds;
                return false;
            }

            if (runTimer > 0f) return distance > runStopDistance;

            if (runRestTimer <= 0f && distance > runStartDistance)
            {
                StartBurst();
                return true;
            }

            return false;
        }

        // Nova arrancada: alterna a corrida (Zombie Running / Running Crawl), escolhida ainda andando para a troca não aparecer.
        private void StartBurst()
        {
            runTimer = runBurstSeconds;
            zombie.ChooseNextRunVariant();
        }

        private bool TryAttack(float distance)
        {
            // Só ataca de onde a mão ALCANÇA o jogador (medido no clipe; antes atacava a 2,8 m fixos e o 1º golpe errava): mais longe, continua
            // se aproximando. attackRange é só o teto.
            if (attackTimer > 0f || distance > Mathf.Min(attackRange, zombie.AttackStartDistance)) return false;

            Vector3 toPlayer = Flat(player.position - transform.position);
            if (Vector3.Angle(transform.forward, toPlayer) > attackHalfAngle)
            {
                // Perto, mas de lado: só vira para ele.
                zombie.SetMove(Vector3.zero, 0f);
                zombie.SetLookPoint(player.position);
                return true;
            }

            if (!zombie.Attack()) return false;

            attackTimer = attackCooldown;
            DebugText = "Atacando";
            return true;
        }

        private void PickWanderPoint()
        {
            Random.State saved = Random.state;
            Random.state = randomState;

            Vector3 point = home;
            for (int attempt = 0; attempt < 6; attempt++)
            {
                Vector2 offset = Random.insideUnitCircle * wanderRadius;
                point = home + new Vector3(offset.x, 0f, offset.y);
                if (!zombie.IsWater(point.x, point.z)) break;
            }

            randomState = Random.state;
            Random.state = saved;

            wanderPoint = point;
            wanderTimer = 0f;
        }

        // ---------------------------------------------------------------------------------------------------------------
        // Percepção
        // ---------------------------------------------------------------------------------------------------------------

        /// <summary>Como percebeu o jogador agora ("viu", "ouviu", "perto"), ou nulo.</summary>
        private string Perceive()
        {
            Vector3 toPlayer = Flat(player.position - transform.position);
            float distance = toPlayer.magnitude;

            if (distance <= touchDistance) return "perto";

            // Mergulhado: escondido (nem visto nem ouvido).
            bool submerged = playerMovement != null && playerMovement.IsSubmerged;
            if (submerged) return null;

            if (playerMovement != null)
            {
                bool running = playerMovement.IsSprintMoving;
                bool moving = playerMovement.HorizontalSpeed > 0.5f;
                if (running && distance <= hearRunningDistance) return "ouviu";
                if (moving && distance <= hearWalkingDistance) return "ouviu";
            }

            float nightAmount = NightLevel.Amount;
            bool lampOn = playerLamp != null && playerLamp.isActiveAndEnabled && playerLamp.IsOn;

            float sight = sightDistance;
            float halfAngle = sightHalfAngle;
            if (lampOn)
            {
                sight *= Mathf.Lerp(1f, lampSightFactor, nightAmount);
                halfAngle = Mathf.Lerp(sightHalfAngle, 180f, nightAmount);
            }
            else
            {
                sight *= Mathf.Lerp(1f, darkSightFactor, nightAmount);
            }

            if (distance > sight) return null;
            if (Vector3.Angle(Flat(transform.forward), toPlayer) > halfAngle) return null;
            if (!HasLineOfSight()) return null;

            return lampOn && nightAmount > 0.5f ? "viu a luz" : "viu";
        }


        // Raio dos olhos dela ao peito do jogador: o primeiro obstáculo que não seja ela mesma nem o jogador bloqueia (troncos, morros).
        private bool HasLineOfSight()
        {
            Vector3 eyes = transform.position + Vector3.up * (zombie.Height * eyeHeightFraction);
            // A raiz do Player fica no MEIO da cápsula (centro do CharacterController em 0): o peito fica um pouco acima dela.
            Vector3 chest = player.position + Vector3.up * 0.5f;
            Vector3 direction = chest - eyes;
            float distance = direction.magnitude;
            if (distance < 0.01f) return true;

            int count = Physics.RaycastNonAlloc(eyes, direction / distance, sightHits, distance, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
            {
                Transform other = sightHits[i].collider.transform;
                if (other.IsChildOf(transform) || other.IsChildOf(player)) continue;
                return false;
            }

            return true;
        }

        // ---------------------------------------------------------------------------------------------------------------
        // Desvio de obstáculos
        // ---------------------------------------------------------------------------------------------------------------

        private void Steer(Vector3 goal, float speed, float dt, bool run = false)
        {
            Vector3 position = transform.position;
            Vector3 desired = Flat(goal - position);
            if (desired.sqrMagnitude < 0.01f)
            {
                zombie.SetMove(Vector3.zero, 0f);
                return;
            }

            desired.Normalize();
            UpdateStuck(speed, dt);

            Vector3 direction;
            if (detourTimer > 0f && IsFree(position, detourDirection, speed))
            {
                direction = detourDirection;
            }
            else if (!TryFindFreeDirection(position, desired, speed, out direction))
            {
                // Tudo bloqueado (ex.: o jogador está no lago e ela chegou à margem): espera de frente para ele.
                zombie.SetMove(Vector3.zero, 0f);
                zombie.SetLookPoint(goal);
                return;
            }

            zombie.SetMove(direction, speed, run);
            zombie.SetLookPoint(null);
        }

        private bool TryFindFreeDirection(Vector3 position, Vector3 desired, float speed, out Vector3 direction)
        {
            foreach (float angle in SteerAngles)
            {
                if (angle == 0f)
                {
                    if (IsFree(position, desired, speed))
                    {
                        direction = desired;
                        return true;
                    }

                    continue;
                }

                // Primeiro o lado que já vinha sendo usado: não fica oscilando entre direita e esquerda na frente do tronco.
                for (int s = 0; s < 2; s++)
                {
                    int side = s == 0 ? steerSide : -steerSide;
                    Vector3 candidate = Quaternion.Euler(0f, angle * side, 0f) * desired;
                    if (!IsFree(position, candidate, speed)) continue;

                    steerSide = side;
                    direction = candidate;
                    return true;
                }
            }

            direction = Vector3.zero;
            return false;
        }

        // Correndo olha mais longe (~0,6 s à frente): desvia antes de chegar ao tronco.
        private bool IsFree(Vector3 position, Vector3 direction, float speed)
        {
            float distanceAhead = Mathf.Max(lookAhead, speed * 0.6f);
            if (zombie.CastBody(position, direction, distanceAhead, out _)) return false;

            // Água: o ponto à frente e o do meio não podem estar no lago (se ela já está na água, qualquer saída serve).
            if (zombie.IsWater(position.x, position.z)) return true;

            Vector3 ahead = position + direction * distanceAhead;
            Vector3 middle = position + direction * (distanceAhead * 0.5f);
            return !zombie.IsWater(ahead.x, ahead.z) && !zombie.IsWater(middle.x, middle.z);
        }

        // Presa (andou bem menos do que devia): contorna pelo lado de agora por um tempo, depois volta a buscar o caminho direto.
        private void UpdateStuck(float speed, float dt)
        {
            // Virando no lugar ela não anda de propósito: não é estar presa.
            if (zombie.IsTurningInPlace)
            {
                stuckFrom = transform.position;
                stuckTimer = 0f;
                return;
            }

            stuckTimer += dt;
            if (stuckTimer < stuckWindow) return;

            float moved = Flat(transform.position - stuckFrom).magnitude;
            float expected = speed * stuckTimer;

            if (speed > 0.1f && moved < expected * stuckFraction && detourTimer <= 0f)
            {
                steerSide = -steerSide;
                detourDirection = Quaternion.Euler(0f, 90f * steerSide, 0f) * Flat(transform.forward).normalized;
                detourTimer = 1.2f;
            }

            stuckFrom = transform.position;
            stuckTimer = 0f;
        }

        private static Vector3 Flat(Vector3 v)
        {
            v.y = 0f;
            return v;
        }

        private static string StateName(Zombie.State state)
        {
            switch (state)
            {
                case Zombie.State.Attacking: return "Atacando";
                case Zombie.State.Screaming: return "Gritando";
                case Zombie.State.KnockedDown: return "Caída (levantando)";
                case Zombie.State.FakeDead: return "Caída (vai levantar)";
                case Zombie.State.Reviving: return "Levantando de novo";
                default: return "Acertada";
            }
        }

        private static string ModeName(Mode mode)
        {
            switch (mode)
            {
                case Mode.Chasing: return "Perseguindo";
                case Mode.Searching: return "Procurando";
                default: return "Vagando";
            }
        }
    }
}
