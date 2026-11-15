using PROCEDURAL_GAME.World;
using UnityEngine;

namespace PROCEDURAL_GAME.Enemies
{
    /// <summary>
    /// Corpo do zumbi: animações, reações (atacar, ser acertado, morrer, devorar) e LOCOMOÇÃO. Quem decide para onde ir é o
    /// <see cref="ZombieBrain"/>; este componente só executa: anda na direção pedida, desliza em troncos, pedras, no jogador e em outros
    /// zumbis (um capsule cast por frame, sem física de corpo rígido nem NavMesh), cola no relevo pela mesma função do terreno e nunca
    /// entra na água. Fica na raiz do prefab; o Animator fica no filho "Model" (controller montado pelo menu Setup Mulher Zumbi).
    /// Regra do projeto: nada de eventos de animação. Cada reação volta ao normal por RELÓGIO (duração do clipe, gravada pelo menu).
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class Zombie : MonoBehaviour
    {
        public enum State
        {
            Walking,
            Screaming,
            Attacking,
            Hit,
            Devouring,
            Dead
        }

        private static readonly int AttackId = Animator.StringToHash("Attack");
        private static readonly int HitId = Animator.StringToHash("Hit");
        private static readonly int DieId = Animator.StringToHash("Die");
        private static readonly int DevourId = Animator.StringToHash("Devour");
        private static readonly int WalkSpeedId = Animator.StringToHash("WalkSpeed");
        private static readonly int GaitId = Animator.StringToHash("Gait");
        private static readonly int ScreamId = Animator.StringToHash("Scream");

        // Batidas que o capsule cast guarda por consulta.
        private const int HitBufferSize = 12;

        // Uma superfície com normal mais "para cima" que isto é chão (rampa do terreno), não parede.
        private const float GroundNormalY = 0.6f;

        // Folga entre o corpo e o obstáculo ao deslizar.
        private const float Skin = 0.05f;

        [SerializeField] private Animator animator;

        [Tooltip("Velocidade com que o corpo vira, em graus por segundo.")]
        [SerializeField] private float turnSpeed = 120f;

        [Header("Passo")]
        [Tooltip("Velocidade natural do clipe de andar na escala do prefab (m/s): andando nela, os pés não deslizam. Gravada pelo menu Setup Mulher Zumbi (medida nos pés).")]
        [SerializeField] private float naturalWalkSpeed = 2.4f;

        [Tooltip("Velocidade natural do clipe de CORRER na escala do prefab (m/s), medida pelo menu. 0 = sem clipe de corrida (ela só anda).")]
        [SerializeField] private float naturalRunSpeed = 0f;

        [Tooltip("Corrida = natural do clipe × isto (pedido do usuário: 50% mais rápida). A animação acelera junto (ritmo = velocidade ÷ natural).")]
        [SerializeField] private float runSpeedMultiplier = 1.5f;

        [Tooltip("Teto da corrida (m/s): abaixo da corrida do jogador (10 m/s), para ele sempre conseguir fugir correndo, gastando energia.")]
        [SerializeField] private float maxRunSpeed = 9.5f;

        [Tooltip("Limites do ritmo da animação em relação ao natural (abaixo/acima disso os pés deslizam um pouco, mas a pose não fica ridícula).")]
        [SerializeField] private Vector2 walkAnimationRange = new Vector2(0.45f, 1.8f);

        [Tooltip("Tempo (s) da troca entre a pose de andar e a de correr.")]
        [SerializeField] private float gaitBlendSeconds = 0.35f;

        [Tooltip("Como a velocidade acompanha o pedido (s): inércia leve, sem arrancadas.")]
        [SerializeField] private float speedSmoothing = 0.25f;

        [Header("Colisão")]
        [Tooltip("Altura de degrau ignorada pelo teste de colisão (m): pedrinhas e raízes baixas não param o corpo.")]
        [SerializeField] private float stepHeight = 0.6f;

        [Tooltip("Camadas que bloqueiam o corpo.")]
        [SerializeField] private LayerMask obstacleMask = ~0;

        [Tooltip("Distância da margem (m, positiva = fora da água) abaixo da qual o corpo não entra: zumbis não nadam.")]
        [SerializeField] private float waterMargin = 1.5f;

        [Header("Ataque")]
        [Tooltip("O avanço do ataque para a esta distância horizontal do alvo, em metros (cápsula do jogador + a dela + folga): o golpe não entra no jogador.")]
        [SerializeField] private float attackStopDistance = 1.3f;

        [Header("Durações (gravadas pelo menu Setup Mulher Zumbi)")]
        [Tooltip("Duração do ataque na tela, em segundos: depois disso volta a andar.")]
        [SerializeField] private float attackSeconds = 3.5f;

        [Tooltip("Duração da reação ao golpe, em segundos.")]
        [SerializeField] private float hitSeconds = 1.67f;

        [Tooltip("Duração do grito, em segundos. 0 = sem clipe de grito.")]
        [SerializeField] private float screamSeconds = 0f;

        // Relevo do mundo (mesma função do terreno, sem física). Sem mundo na cena, a altura não é corrigida.
        private static WorldGenerator world;

        private readonly RaycastHit[] hits = new RaycastHit[HitBufferSize];

        private Transform target;
        private CapsuleCollider body;
        private float stateTimer;

        // Pedido do cérebro: direção (horizontal, normalizada ou zero) e velocidade (m/s); e para onde olhar quando parado.
        private Vector3 moveDirection;
        private float requestedSpeed;
        private Vector3? lookPoint;
        private float currentSpeed;
        private float speedVelocity;
        private bool requestedRun;
        private float gait;

        public State Current { get; private set; } = State.Walking;

        public bool IsDead => Current == State.Dead;

        /// <summary>Velocidade natural de andar (m/s): o cérebro escolhe as velocidades como frações dela.</summary>
        public float NaturalWalkSpeed => naturalWalkSpeed;

        /// <summary>Tem clipe de corrida.</summary>
        public bool CanRun => naturalRunSpeed > 0.1f;

        /// <summary>Velocidade de corrida (m/s): a natural do clipe × multiplicador, limitada pelo teto.</summary>
        public float RunSpeed => CanRun ? Mathf.Min(naturalRunSpeed * runSpeedMultiplier, maxRunSpeed) : naturalWalkSpeed;

        /// <summary>Tem clipe de grito.</summary>
        public bool CanScream => screamSeconds > 0.05f;

        /// <summary>Velocidade horizontal real neste frame (m/s).</summary>
        public float CurrentSpeed => currentSpeed;

        /// <summary>Raio do corpo (m).</summary>
        public float Radius => body != null ? body.radius : 0.5f;

        /// <summary>Altura do corpo (m).</summary>
        public float Height => body != null ? body.height : 3.5f;

        /// <summary>Quem ela persegue e encara. Sem valor, procura o objeto com a tag Player.</summary>
        public Transform Target
        {
            get => target;
            set => target = value;
        }

        /// <summary>Mundo procedural (relevo e lagos); nulo fora do jogo.</summary>
        public static WorldGenerator World => world;

        private void Awake()
        {
            if (animator == null) animator = GetComponentInChildren<Animator>();
            body = GetComponent<CapsuleCollider>();
        }

        private void Start()
        {
            if (target == null)
            {
                GameObject player = GameObject.FindGameObjectWithTag("Player");
                if (player != null) target = player.transform;
            }

            if (world == null) world = FindObjectOfType<WorldGenerator>();
            SetWalkAnimation(0f);
        }

        private void Update()
        {
            if (Current == State.Dead || Current == State.Devouring) return;

            // Reações temporárias acabam por relógio (o Animator sai sozinho pelo fim do clipe, no mesmo tempo).
            if (stateTimer > 0f)
            {
                stateTimer -= Time.deltaTime;
                if (stateTimer <= 0f) Current = State.Walking;
            }

            if (Current == State.Walking) Locomote(Time.deltaTime);
            else if ((Current == State.Attacking || Current == State.Screaming) && target != null) TurnTowards(target.position - transform.position);
        }

        // ---------------------------------------------------------------------------------------------------------------
        // Locomoção (pedida pelo ZombieBrain)
        // ---------------------------------------------------------------------------------------------------------------

        /// <summary>
        /// Anda (ou corre, com <paramref name="run"/>) na direção (horizontal) pedida a <paramref name="speed"/> m/s até o próximo pedido.
        /// Zero = parar. A pose de corrida segue o PEDIDO, não a velocidade: andar mais rápido continua sendo andar.
        /// </summary>
        public void SetMove(Vector3 direction, float speed, bool run = false)
        {
            direction.y = 0f;
            moveDirection = direction.sqrMagnitude > 0.0001f ? direction.normalized : Vector3.zero;
            requestedSpeed = moveDirection == Vector3.zero ? 0f : Mathf.Max(0f, speed);
            requestedRun = run && CanRun && requestedSpeed > 0f;
        }

        /// <summary>Ponto para onde o corpo vira quando está parado (nulo = mantém a direção).</summary>
        public void SetLookPoint(Vector3? point) => lookPoint = point;

        private void Locomote(float dt)
        {
            if (dt <= 0f) return;

            currentSpeed = Mathf.SmoothDamp(currentSpeed, requestedSpeed, ref speedVelocity, speedSmoothing, Mathf.Infinity, dt);
            if (requestedSpeed <= 0f && currentSpeed < 0.05f) currentSpeed = 0f;

            if (moveDirection != Vector3.zero && currentSpeed > 0f)
            {
                TurnTowards(moveDirection);

                // Anda para onde o CORPO aponta (vira a 120°/s): curvas suaves, sem andar de lado.
                Vector3 forward = transform.forward;
                forward.y = 0f;
                MoveHorizontally(forward.normalized * (currentSpeed * dt));
            }
            else if (lookPoint.HasValue)
            {
                TurnTowards(lookPoint.Value - transform.position);
            }

            SetWalkAnimation(currentSpeed);
        }

        // Marcha (0 = andar, 1 = correr) segue o pedido de correr, em 'gaitBlendSeconds' (sem salto de pose). Ritmo = velocidade ÷
        // natural da mistura: andar mais rápido = passos mais rápidos; correr 50% mais rápido = corrida 50% mais acelerada (pés sem
        // deslizar). Parado = pose congelada (ainda não há clipe de idle).
        private void SetWalkAnimation(float speed)
        {
            if (animator == null) return;

            float target = requestedRun && speed > 0.05f ? 1f : 0f;
            gait = CanRun ? Mathf.MoveTowards(gait, target, Time.deltaTime / Mathf.Max(0.05f, gaitBlendSeconds)) : 0f;
            float natural = Mathf.Lerp(naturalWalkSpeed, CanRun ? naturalRunSpeed : naturalWalkSpeed, gait);

            float rate = speed > 0.05f ? Mathf.Clamp(speed / Mathf.Max(0.1f, natural), walkAnimationRange.x, walkAnimationRange.y) : 0f;
            animator.SetFloat(WalkSpeedId, rate);
            if (CanRun) animator.SetFloat(GaitId, gait);
        }

        /// <summary>
        /// Move no plano deslizando nos obstáculos (até 2 contatos por frame) e põe a altura do relevo no ponto final. Não entra na água.
        /// </summary>
        private void MoveHorizontally(Vector3 delta)
        {
            Vector3 position = transform.position;

            for (int iteration = 0; iteration < 2 && delta.sqrMagnitude > 1e-8f; iteration++)
            {
                float distance = delta.magnitude;
                Vector3 direction = delta / distance;

                if (!CastBody(position, direction, distance + Skin, out RaycastHit hit))
                {
                    position += delta;
                    break;
                }

                float allowed = Mathf.Max(0f, hit.distance - Skin);
                position += direction * allowed;

                // O resto do passo continua ao longo da superfície (contorna o tronco em vez de parar nele).
                Vector3 normal = hit.normal;
                normal.y = 0f;
                if (normal.sqrMagnitude < 0.0001f) break;

                delta = Vector3.ProjectOnPlane(direction * (distance - allowed), normal.normalized);
            }

            if (IsWater(position.x, position.z) && !IsWater(transform.position.x, transform.position.z)) return;

            if (world != null) position.y = world.GetHeight(position.x, position.z);
            transform.position = position;
        }

        /// <summary>
        /// Capsule cast do corpo, a partir de <paramref name="from"/>, na direção horizontal dada. Ignora o próprio corpo, contatos em que
        /// já começa encostado (para conseguir sair deles) e superfícies que são chão (rampas do terreno). Usado também pelo cérebro.
        /// </summary>
        public bool CastBody(Vector3 from, Vector3 direction, float distance, out RaycastHit nearest)
        {
            nearest = default;
            float radius = Radius * 0.95f;
            float height = Height;

            // A base da cápsula sobe 'stepHeight': pedrinhas e o chão em rampa não contam como parede.
            Vector3 bottom = from + Vector3.up * (radius + stepHeight);
            Vector3 top = from + Vector3.up * Mathf.Max(radius + stepHeight, height - radius);

            int count = Physics.CapsuleCastNonAlloc(bottom, top, radius, direction, hits, distance, obstacleMask, QueryTriggerInteraction.Ignore);
            bool found = false;
            float best = float.MaxValue;

            for (int i = 0; i < count; i++)
            {
                RaycastHit hit = hits[i];
                if (hit.distance <= 0f) continue;
                if (hit.collider == body || hit.collider.transform.IsChildOf(transform)) continue;
                if (hit.normal.y > GroundNormalY) continue;
                if (hit.distance >= best) continue;

                best = hit.distance;
                nearest = hit;
                found = true;
            }

            return found;
        }

        /// <summary>Verdadeiro se (x, z) está na água ou perto demais da margem para um zumbi.</summary>
        public bool IsWater(float x, float z)
        {
            LakeMap lakes = world != null ? world.Lakes : null;
            return lakes != null && lakes.ShoreDistance(x, z) < waterMargin;
        }

        private void TurnTowards(Vector3 direction)
        {
            direction.y = 0f;
            if (direction.sqrMagnitude < 0.0001f) return;

            Quaternion goal = Quaternion.LookRotation(direction);
            transform.rotation = Quaternion.RotateTowards(transform.rotation, goal, turnSpeed * Time.deltaTime);
        }

        // ---------------------------------------------------------------------------------------------------------------
        // Root motion das ações
        // ---------------------------------------------------------------------------------------------------------------

        /// <summary>
        /// Deslocamento do clipe neste frame (root motion, chamado pelo <see cref="ZombieRootMotion"/>). Só as ações movem o corpo (o avanço
        /// do ataque, o recuo do golpe, a queda da morte, o abaixar); andando, quem move é o código. A altura vem SEMPRE do relevo no ponto
        /// novo: em rampa o corpo sobe e desce junto com o chão. Também não entra na água.
        /// </summary>
        public void ApplyRootMotion(Vector3 delta)
        {
            if (Current == State.Walking) return;

            delta.y = 0f;
            if (delta.sqrMagnitude < 1e-10f) return;

            Vector3 next = transform.position + delta;

            // O ataque avança, mas para encostado no alvo em vez de entrar nele.
            if (Current == State.Attacking && target != null)
            {
                float before = HorizontalDistance(transform.position, target.position);
                float after = HorizontalDistance(next, target.position);
                if (after < attackStopDistance && after < before) return;
            }

            if (IsWater(next.x, next.z) && !IsWater(transform.position.x, transform.position.z)) return;

            if (world != null) next.y = world.GetHeight(next.x, next.z);
            transform.position = next;
        }

        private static float HorizontalDistance(Vector3 a, Vector3 b)
        {
            float dx = a.x - b.x;
            float dz = a.z - b.z;
            return Mathf.Sqrt(dx * dx + dz * dz);
        }

        // ---------------------------------------------------------------------------------------------------------------
        // Reações
        // ---------------------------------------------------------------------------------------------------------------

        /// <summary>Para, encara o alvo e grita (ao descobrir o jogador). Só andando e com o clipe de grito.</summary>
        public bool Scream()
        {
            if (Current != State.Walking || animator == null || !CanScream) return false;

            StopWalking();
            SetWalkAnimation(0f);
            animator.SetTrigger(ScreamId);
            Current = State.Screaming;
            stateTimer = screamSeconds;
            return true;
        }

        /// <summary>Começa um ataque (não interrompe reação ao golpe, morte nem devorar). Para de andar.</summary>
        public bool Attack()
        {
            if (Current != State.Walking || animator == null) return false;

            StopWalking();
            animator.SetTrigger(AttackId);
            Current = State.Attacking;
            stateTimer = attackSeconds;
            return true;
        }

        /// <summary>Reação a um golpe recebido: interrompe o ataque.</summary>
        public void TakeHit()
        {
            if (Current == State.Dead || Current == State.Devouring || animator == null) return;

            StopWalking();
            animator.ResetTrigger(AttackId);
            animator.ResetTrigger(ScreamId);
            animator.SetTrigger(HitId);
            Current = State.Hit;
            stateTimer = hitSeconds;
            WasHit = true;
        }

        /// <summary>Ligado ao levar um golpe; o cérebro lê e apaga (fica alerta).</summary>
        public bool WasHit { get; set; }

        /// <summary>Morre: a animação de morte toca e o corpo deixa de bloquear o caminho.</summary>
        public void Die()
        {
            if (Current == State.Dead || animator == null) return;

            StopWalking();
            animator.ResetTrigger(AttackId);
            animator.ResetTrigger(HitId);
            animator.ResetTrigger(ScreamId);
            animator.SetTrigger(DieId);
            Current = State.Dead;
            stateTimer = 0f;
            if (body != null) body.enabled = false;
        }

        /// <summary>Abaixa e devora (para quando o jogador morrer). Fica nisso até ser reiniciado.</summary>
        public void Devour()
        {
            if (Current == State.Dead || animator == null) return;

            StopWalking();
            animator.ResetTrigger(AttackId);
            animator.ResetTrigger(HitId);
            animator.ResetTrigger(ScreamId);
            animator.SetTrigger(DevourId);
            Current = State.Devouring;
            stateTimer = 0f;
        }

        /// <summary>Volta ao começo (andando, viva, com colisão). Usado pela ferramenta DEV.</summary>
        public void ResetState()
        {
            if (animator != null)
            {
                animator.Rebind();
                animator.Update(0f);
            }

            Current = State.Walking;
            stateTimer = 0f;
            StopWalking();
            SetWalkAnimation(0f);
            if (body != null) body.enabled = true;
        }

        private void StopWalking()
        {
            requestedRun = false;
            gait = 0f;
            moveDirection = Vector3.zero;
            requestedSpeed = 0f;
            currentSpeed = 0f;
            speedVelocity = 0f;
        }
    }
}
