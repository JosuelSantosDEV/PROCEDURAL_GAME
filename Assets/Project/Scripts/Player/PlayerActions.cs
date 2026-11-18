using System;
using System.Collections.Generic;
using PROCEDURAL_GAME.Core;
using PROCEDURAL_GAME.World;
using UnityEngine;

namespace PROCEDURAL_GAME.Player
{
    /// <summary>
    /// Ações que prendem o corpo enquanto a animação toca: atacar (sequência gancho, chute e uppercut no mesmo botão), coletar
    /// (agachar, pegar, levantar: beber, comer e, depois, lanterna, chave...) e morrer. O efeito da coleta acontece no ponto mais baixo do agachar.
    /// O tempo vem da duração dos clipes, gravada pelo menu Setup Player Model; o corpo é sempre solto por relógio, nunca por evento de animação.
    /// Cada golpe tem três fases: preparação e impacto (compromisso: não cancela) e recuperação (a partir do fim do impacto, medido no
    /// clipe pelo menu). Na recuperação, pular ou inclinar a manete encerra o golpe na hora; um toque de pular dado antes fica guardado e
    /// sai assim que a recuperação começa.
    /// ACERTO (fase 3 do combate): durante a janela de impacto, a mão ou o pé que golpeia (medido pelo menu) varre o espaço entre um
    /// frame e o seguinte (cápsula de raio <see cref="strikeRadius"/>); o que tiver <see cref="IHittable"/> é acertado UMA vez por golpe.
    /// GOLPE RECEBIDO (<see cref="ReceiveHit"/>): tira vida e toca a reação curta "Hurt", que interrompe ataque e coleta; não interrompe
    /// o próprio golpe no impacto (compromisso), nem no ar, rolando ou nadando (aí só tira vida).
    /// </summary>
    // Depois do PlayerMovement (100) e do PlayerStats (105).
    [DefaultExecutionOrder(106)]
    [RequireComponent(typeof(PlayerMovement), typeof(PlayerStats), typeof(PlayerInputReader))]
    public class PlayerActions : MonoBehaviour
    {
        /// <summary>O que o botão de interação faz agora.</summary>
        public enum Interaction
        {
            None,
            Drink,
            Eat
        }

        private static readonly int HookId = Animator.StringToHash("Hook");
        private static readonly int KickId = Animator.StringToHash("Kick");
        private static readonly int UppercutId = Animator.StringToHash("Uppercut");
        private static readonly int CollectId = Animator.StringToHash("Collect");
        private static readonly int DieId = Animator.StringToHash("Die");
        private static readonly int AttackingId = Animator.StringToHash("Attacking");
        private static readonly int HurtId = Animator.StringToHash("Hurt");

        // Nome do estado do uppercut no controller (PlayerBuilder): o avanço segue o tempo DESTE estado.
        private static readonly int UppercutStateHash = Animator.StringToHash("Uppercut");

        // Pedido de uppercut que não chegou ao Animator neste tempo (s) (ex.: reação a golpe antes de entrar): desiste do avanço.
        private const float TravelStartTimeout = 0.5f;

        // Inclinação da manete (0 a 1) a partir da qual ela encerra a recuperação de um golpe.
        private const float MoveCancelThreshold = 0.2f;

        // Quanto antes do fim do golpe o próximo golpe guardado entra (s): igual ao fade entre eles no controller (PlayerBuilder.AttackChainFade).
        private const float AttackChainFade = 0.15f;

        [Tooltip("Animator do modelo. Se vazio, procura nos filhos.")]
        [SerializeField] private Animator animator;

        [Tooltip("Energia gasta (0 a 1) por ataque. Sem energia não ataca.")]
        [SerializeField, Range(0f, 1f)] private float attackEnergyCost = 0.15f;

        [Tooltip("Distância (m) em que já dá para pegar um objeto do chão.")]
        [SerializeField, Min(0f)] private float pickupReach = 3f;

        [Tooltip("Depois do golpe, tempo (s) em que o corpo ainda fica parado esperando outro toque de ataque. Com a manete inclinada e toques seguidos, é o que evita andar entre um golpe e outro.")]
        [SerializeField, Min(0f)] private float attackRecovery = 0.2f;

        [Tooltip("Só os toques de ataque (e de pulo) dados neste trecho final do golpe (s antes do fim) ou na espera depois dele valem. Toques dados antes disso são DESCARTADOS (não ficam guardados): bater várias vezes no começo do golpe não gera um golpe ou pulo a mais depois. O pulo também vale na recuperação (depois do impacto), saindo na hora.")]
        [SerializeField, Min(0f)] private float attackChainWindow = 0.3f;

        [Tooltip("Sem atacar por este tempo (s), a sequência recomeça pelo gancho.")]
        [SerializeField, Min(0f)] private float comboResetSeconds = 1.5f;

        [Header("Duração das animações (s), gravada pelo menu Setup Player Model")]
        [SerializeField, Min(0.1f)] private float hookSeconds = 0.9f;

        [SerializeField, Min(0.1f)] private float kickSeconds = 1.1f;

        [SerializeField, Min(0.1f)] private float uppercutSeconds = 1.4f;

        [SerializeField, Min(0.1f)] private float crouchDownSeconds = 1f;

        [SerializeField, Min(0.1f)] private float crouchUpSeconds = 1f;

        [SerializeField, Min(0.1f)] private float deathSeconds = 2.1f;

        [Header("Janela do impacto de cada golpe (0 a 1 do clipe), medida pelo menu Setup Player Model")]
        [Tooltip("Começo e fim do movimento rápido do golpe (mão ou pé). Depois do fim começa a recuperação, que pode ser cancelada. Servirá também para o golpe acertar os inimigos.")]
        [SerializeField] private Vector2 hookHitWindow = new Vector2(0.3f, 0.5f);

        [SerializeField] private Vector2 kickHitWindow = new Vector2(0.386f, 0.499f);

        [SerializeField] private Vector2 uppercutHitWindow = new Vector2(0.3f, 0.5f);

        [Header("Acerto nos inimigos")]
        [Tooltip("Membro que golpeia em cada golpe (o mais rápido no clipe), gravado pelo menu Setup Player Model.")]
        [SerializeField] private HumanBodyBones hookLimb = HumanBodyBones.RightHand;

        [SerializeField] private HumanBodyBones kickLimb = HumanBodyBones.RightFoot;

        [SerializeField] private HumanBodyBones uppercutLimb = HumanBodyBones.RightHand;

        [Tooltip("Raio (m) da mão/pé que golpeia: o que encostar nessa esfera, ao longo do movimento do impacto, é acertado.")]
        [SerializeField, Min(0.05f)] private float strikeRadius = 0.55f;

        [Tooltip("Dano de cada golpe, em unidades de vida do alvo (a Mulher Zumbi tem 4,5: 4 a 5 golpes).")]
        [SerializeField, Min(0f)] private float hookDamage = 1f;

        [SerializeField, Min(0f)] private float kickDamage = 1.5f;

        [Tooltip("Uppercut: golpe final da sequência, mais forte.")]
        [SerializeField, Min(0f)] private float uppercutDamage = 1.5f;

        [Header("Avanço do uppercut (medido no clipe pelo menu Setup Player Model)")]
        [Tooltip("Metros para a direita (x) ao longo do clipe (0 a 1). A cápsula do Player acompanha o ponto em que a animação está: termina onde o golpe termina, sem voltar ao início.")]
        [SerializeField] private AnimationCurve uppercutTravelX = new AnimationCurve();

        [Tooltip("Metros para a frente (z) ao longo do clipe (0 a 1).")]
        [SerializeField] private AnimationCurve uppercutTravelZ = new AnimationCurve();

        [Header("Golpe recebido")]
        [Tooltip("Duração da reação na tela (s), gravada pelo menu Setup Player Model. 0 = sem clipe de reação (só tira vida).")]
        [SerializeField, Min(0f)] private float hurtSeconds = 0.6f;

        [Tooltip("Fração da reação (0 a 1) em que o jogador já volta a andar: o fim da animação sai em fade para a locomoção (o controller tem a mesma saída). Recuperação mais rápida, pedido do usuário.")]
        [SerializeField, Range(0.2f, 1f)] private float hurtRecoverFraction = 0.6f;

        [Tooltip("Depois de um golpe recebido, tempo (s) sem tomar outro: dois golpes seguidos (ou um golpe com as duas mãos) não matam de uma vez.")]
        [SerializeField, Min(0f)] private float hitInvulnerability = 0.7f;

        private PlayerMovement movement;
        private PlayerStats stats;
        private PlayerInputReader input;
        private WorldGenerator world;
        private PickupRegistry.Item nearbyPickup;
        private PickupRegistry.Item pendingPickup;
        private Interaction pendingEffect;
        private float effectAt;
        private float lockedUntil;
        private int comboIndex;
        private bool attacking;
        private bool attackQueued;
        private bool jumpQueued;
        private float attackEndsAt = -1000f;
        private float recoveryAt;
        private bool hasAttackingParameter;
        private bool hasHurtParameter;
        private bool dead;

        // Golpe em curso: membro, dano, começo do impacto, ponto do membro no frame anterior e quem já foi acertado.
        private Transform strikeBone;
        private float strikeDamage;
        private float impactStartAt;
        private Vector3 lastStrikePoint;
        private bool hasLastStrikePoint;
        private readonly HashSet<IHittable> struck = new HashSet<IHittable>();

        // Atacante do golpe sendo aplicado agora (vale durante o TakeDamage) e quem matou.
        private Component pendingAttacker;
        private Component killer;
        private float invulnerableUntil;
        private readonly Collider[] strikeHits = new Collider[12];

        // Avanço do uppercut: acompanhando, já achou o estado no Animator, último ponto aplicado (m, no espaço do corpo) e prazo para achar.
        private bool travelTracking;
        private bool travelStarted;
        private Vector2 travelLast;
        private float travelDeadline;

        /// <summary>O que dá para fazer aqui. O botão só aparece com algo disponível.</summary>
        public Interaction Available { get; private set; }

        /// <summary>Quanto dura a animação de morte (a tela de morte espera).</summary>
        public float DeathSeconds => deathSeconds;

        /// <summary>
        /// Quem deu o golpe que matou o jogador (ex.: um zumbi), ou nulo (morte por sede, fome...). Já vale DURANTE o evento Died: quem o
        /// escuta pode decidir a sequência de morte (devorar, câmera subindo) sem depender da ordem dos ouvintes.
        /// </summary>
        public Component Killer => killer != null ? killer : pendingAttacker;

        /// <summary>Texto curto para o jogador ("Sem energia", "Você comeu"...).</summary>
        public event Action<string> Message;

        private void Awake()
        {
            movement = GetComponent<PlayerMovement>();
            stats = GetComponent<PlayerStats>();
            input = GetComponent<PlayerInputReader>();
            if (animator == null) animator = GetComponentInChildren<Animator>();

            // Controller antigo (antes de rodar o menu de novo) não tem o parâmetro: não o escreve (evita avisos).
            hasAttackingParameter = animator != null && PlayerAnimator.HasParameter(animator, AttackingId);
            hasHurtParameter = animator != null && PlayerAnimator.HasParameter(animator, HurtId);
        }

        private void Start()
        {
            world = FindObjectOfType<WorldGenerator>();
        }

        private void OnEnable()
        {
            stats.Died += OnDied;
        }

        private void OnDisable()
        {
            stats.Died -= OnDied;
        }

        private void Update()
        {
            if (dead) return;

            UpdateActionTravel();

            if (movement.ActionLocked)
            {
                if (pendingEffect != Interaction.None && Time.time >= effectAt) ApplyEffect();

                if (attacking)
                {
                    ReadAttackInput();
                    if (TryCancelAttack()) return;
                    UpdateAttackChain();
                }

                if (Time.time >= lockedUntil) Unlock();
                return;
            }

            UpdateAvailable();

            // JumpAllowed é falso no ar e durante o pouso: não ataca nesses momentos.
            if (input.AttackPressed && movement.JumpAllowed) StartAttack();
        }

        // Depois do Animator: a mão/pé já está na pose deste frame.
        private void LateUpdate()
        {
            if (dead || !attacking) return;
            UpdateStrike();
        }

        /// <summary>
        /// Avanço do uppercut: a animação toca no lugar (o deslocamento do clipe não fica na pose) e a CÁPSULA anda pela curva medida no
        /// clipe, no ponto em que o estado do Animator está (inclusive durante os fades de entrada e saída). Assim o corpo avança junto com
        /// a animação e o Player termina onde o golpe termina: antes, com o deslocamento na pose, o corpo voltava de uma vez ao ponto de
        /// partida no fim do clipe. Vale enquanto o estado existir no Animator, mesmo depois de o golpe ser cancelado (o resto do clipe
        /// ainda sai em fade). O corpo não gira no uppercut; a direção é a do corpo a cada frame.
        /// </summary>
        private void UpdateActionTravel()
        {
            if (!travelTracking) return;

            if (!TryGetStatePhase(UppercutStateHash, out float phase))
            {
                // Saiu do estado (ou nunca entrou dentro do prazo): para.
                if (travelStarted || Time.time > travelDeadline) travelTracking = false;
                return;
            }

            if (!travelStarted)
            {
                travelStarted = true;
                travelLast = Vector2.zero; // a curva começa em 0 no início do clipe
            }

            phase = Mathf.Clamp01(phase);
            Vector2 offset = new Vector2(uppercutTravelX.Evaluate(phase), uppercutTravelZ.Evaluate(phase));
            Vector2 delta = offset - travelLast;
            travelLast = offset;
            if (delta.sqrMagnitude < 1e-10f) return;

            Vector3 forward = Vector3.ProjectOnPlane(transform.forward, Vector3.up).normalized;
            Vector3 right = Vector3.Cross(Vector3.up, forward);
            movement.AddActionMotion(right * delta.x + forward * delta.y);
        }

        // Ponto (tempo normalizado) de um estado no Animator: o atual ou o destino de uma transição em curso. Falso se não está tocando.
        private bool TryGetStatePhase(int stateHash, out float phase)
        {
            phase = 0f;
            if (animator == null) return false;

            AnimatorStateInfo current = animator.GetCurrentAnimatorStateInfo(0);
            if (current.shortNameHash == stateHash)
            {
                phase = current.normalizedTime;
                return true;
            }

            if (!animator.IsInTransition(0)) return false;

            AnimatorStateInfo next = animator.GetNextAnimatorStateInfo(0);
            if (next.shortNameHash != stateHash) return false;

            phase = next.normalizedTime;
            return true;
        }

        private bool HasUppercutTravel => uppercutTravelX != null && uppercutTravelZ != null && uppercutTravelX.length >= 2 && uppercutTravelZ.length >= 2;

        /// <summary>
        /// Na janela de impacto, varre a cápsula entre a posição do membro no frame anterior e a atual: golpe rápido não atravessa o alvo
        /// entre dois frames. Cada alvo conta uma vez por golpe.
        /// </summary>
        private void UpdateStrike()
        {
            if (strikeBone == null || Time.time < impactStartAt || Time.time > recoveryAt)
            {
                hasLastStrikePoint = false;
                return;
            }

            Vector3 point = strikeBone.position;
            if (!hasLastStrikePoint) lastStrikePoint = point;

            int count = Physics.OverlapCapsuleNonAlloc(lastStrikePoint, point, strikeRadius, strikeHits, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
            {
                Collider hit = strikeHits[i];
                if (hit.transform.IsChildOf(transform)) continue;

                IHittable target = hit.GetComponentInParent<IHittable>();
                if (target == null || struck.Contains(target)) continue;

                struck.Add(target);
                target.ReceiveHit(strikeDamage, transform.position);
            }

            lastStrikePoint = point;
            hasLastStrikePoint = true;
        }

        /// <summary>
        /// Golpe recebido (inimigos): tira <paramref name="damage"/> (fração 0 a 1) da vida e toca a reação curta, que interrompe ataque e
        /// coleta. No impacto do próprio golpe o jogador não é interrompido (compromisso); no ar, rolando ou nadando só perde vida.
        /// </summary>
        public void ReceiveHit(float damage, Component attacker = null)
        {
            if (dead || Time.time < invulnerableUntil) return;

            invulnerableUntil = Time.time + hitInvulnerability;
            pendingAttacker = attacker;
            stats.TakeDamage(damage);
            pendingAttacker = null;
            if (dead || stats.IsDead) return;

            bool inImpact = attacking && Time.time >= impactStartAt && Time.time < recoveryAt;
            if (inImpact || hurtSeconds <= 0f || !hasHurtParameter) return;
            if (movement.IsSwimming || movement.IsRolling || !movement.JumpAllowed || !movement.IsGrounded) return;

            // Coleta interrompida não acontece; golpe interrompido não acerta mais.
            pendingEffect = Interaction.None;
            pendingPickup = null;
            attacking = false;
            attackQueued = false;
            jumpQueued = false;
            strikeBone = null;
            SetAttacking(false);

            animator.ResetTrigger(HookId);
            animator.ResetTrigger(KickId);
            animator.ResetTrigger(UppercutId);
            animator.ResetTrigger(CollectId);
            animator.SetTrigger(HurtId);

            Lock(hurtSeconds * hurtRecoverFraction, false);
        }

        // Durante um golpe vale o ÚLTIMO pedido: atacar de novo (encadeia) ou pular (encerra o golpe). Um só fica guardado.
        // Ataque: só conta o toque dado na JANELA CURTA do fim do golpe (attackChainWindow) ou na espera depois dele; antes disso é
        // descartado (pedido do usuário: vários toques no meio do golpe deixavam um golpe a mais "guardado" para depois do fim).
        // Pulo: a mesma janela curta; além dela, só vale na recuperação do golpe (depois do impacto), onde sai NA HORA (cancela o resto do
        // golpe): nada fica guardado. Toque na preparação ou no impacto é descartado.
        private void ReadAttackInput()
        {
            if (input.JumpPressed && Time.time >= Mathf.Min(recoveryAt, attackEndsAt - attackChainWindow))
            {
                jumpQueued = true;
                attackQueued = false;
            }

            if (input.AttackPressed && Time.time >= attackEndsAt - attackChainWindow)
            {
                attackQueued = true;
                jumpQueued = false;
            }
        }

        /// <summary>
        /// Na recuperação do golpe: pulo guardado sai na hora; manete inclinada (sem outro golpe guardado) volta a andar. A transição
        /// do Animator começa no mesmo frame (o pulo pelo gatilho do PlayerMovement no frame seguinte, junto com a física).
        /// </summary>
        private bool TryCancelAttack()
        {
            if (Time.time < recoveryAt) return false;

            if (jumpQueued)
            {
                jumpQueued = false;
                if (!movement.IsGrounded) return false;

                Unlock();
                movement.RequestJump();
                return true;
            }

            if (!attackQueued && input.Move.sqrMagnitude > MoveCancelThreshold * MoveCancelThreshold)
            {
                Unlock();
                return true;
            }

            return false;
        }

        private void Unlock()
        {
            movement.ActionLocked = false;
            movement.TurnWhileLocked = false;
            attacking = false;
            strikeBone = null;
            attackQueued = false;
            jumpQueued = false;
            SetAttacking(false);
        }

        private void SetAttacking(bool value)
        {
            if (hasAttackingParameter) animator.SetBool(AttackingId, value);
        }

        // Toque na janela do fim do golpe fica guardado (um só) e o próximo golpe entra no fim deste, sem o corpo sair do lugar.
        private void UpdateAttackChain()
        {
            if (attackQueued && Time.time >= attackEndsAt - AttackChainFade)
            {
                attackQueued = false;
                StartAttack();
            }
        }

        /// <summary>Chamado pelo botão de interação: agacha, faz o efeito no ponto mais baixo e levanta.</summary>
        public void Interact()
        {
            if (dead || movement.ActionLocked || !movement.JumpAllowed || Available == Interaction.None) return;

            pendingEffect = Available;
            pendingPickup = nearbyPickup;
            effectAt = Time.time + crouchDownSeconds;

            Lock(crouchDownSeconds + crouchUpSeconds, false);
            animator.SetTrigger(CollectId);
        }

        private void StartAttack()
        {
            if (!stats.TrySpendEnergy(attackEnergyCost))
            {
                Message?.Invoke("Sem energia");
                return;
            }

            if (Time.time > attackEndsAt + comboResetSeconds) comboIndex = 0;

            // Em 1ª pessoa o chute fica de fora (a perna subindo na frente da câmera não fica bom): só gancho e uppercut, alternados.
            if (comboIndex == 1 && movement.FaceCamera) comboIndex = 2;

            // Ordem: gancho, chute, uppercut (pedido do usuário em 2026-11-17: o direto saiu e o gancho voltou a abrir a sequência).
            // Gancho e uppercut avançam o corpo no próprio clipe e NÃO deixam girar enquanto acontecem (pedido do usuário); o chute deixa.
            float seconds;
            Vector2 window;
            HumanBodyBones limb;
            bool canTurn;
            switch (comboIndex)
            {
                case 0:
                    seconds = hookSeconds;
                    window = hookHitWindow;
                    limb = hookLimb;
                    strikeDamage = hookDamage;
                    canTurn = false;
                    animator.SetTrigger(HookId);
                    break;
                case 1:
                    seconds = kickSeconds;
                    window = kickHitWindow;
                    limb = kickLimb;
                    strikeDamage = kickDamage;
                    canTurn = true;
                    animator.SetTrigger(KickId);
                    break;
                default:
                    seconds = uppercutSeconds;
                    window = uppercutHitWindow;
                    limb = uppercutLimb;
                    strikeDamage = uppercutDamage;
                    canTurn = false;
                    animator.SetTrigger(UppercutId);

                    // A cápsula acompanha o avanço do clipe (ver UpdateActionTravel).
                    travelTracking = HasUppercutTravel;
                    travelStarted = false;
                    travelDeadline = Time.time + TravelStartTimeout;
                    break;
            }

            strikeBone = animator.isHuman ? animator.GetBoneTransform(limb) : null;
            impactStartAt = Time.time + seconds * Mathf.Clamp01(window.x);
            hasLastStrikePoint = false;
            struck.Clear();

            comboIndex = (comboIndex + 1) % 3;
            attacking = true;
            jumpQueued = false;
            attackEndsAt = Time.time + seconds;
            recoveryAt = Time.time + seconds * Mathf.Clamp01(window.y);
            SetAttacking(true);
            // Durante o golpe (e a espera depois dele) o corpo não anda; só o chute deixa virar para mudar a direção do ataque.
            Lock(seconds + attackRecovery, canTurn);
        }

        private void Lock(float seconds, bool canTurn)
        {
            movement.ActionLocked = true;
            movement.TurnWhileLocked = canTurn;
            lockedUntil = Time.time + seconds;
            Available = Interaction.None;
        }

        // Pegar algo do chão tem prioridade sobre beber: quem está na margem ao lado de uma fruta quer a fruta.
        private void UpdateAvailable()
        {
            PickupRegistry pickups = world != null ? world.Pickups : null;

            // Nadando não dá para agachar: nada de beber ou pegar.
            if (movement.IsSwimming) Available = Interaction.None;
            else if (pickups != null && pickups.TryFindNearest(transform.position, pickupReach, out nearbyPickup)) Available = Interaction.Eat;
            else Available = stats.CanDrink ? Interaction.Drink : Interaction.None;
        }

        private void ApplyEffect()
        {
            if (pendingEffect == Interaction.Drink)
            {
                stats.Drink();
                Message?.Invoke("Você bebeu água");
            }
            else if (pendingEffect == Interaction.Eat)
            {
                world.Pickups.Collect(pendingPickup);
                stats.Eat();
                Message?.Invoke("Você comeu");
            }

            pendingEffect = Interaction.None;
            pendingPickup = null;
        }

        private void OnDied()
        {
            dead = true;
            killer = pendingAttacker;
            Available = Interaction.None;
            movement.ActionLocked = true;
            movement.TurnWhileLocked = false;
            attacking = false;
            SetAttacking(false);

            // O ajuste dos pés ao chão puxaria as pernas do corpo caído.
            PlayerFootIK footIk = animator.GetComponent<PlayerFootIK>();
            if (footIk != null) footIk.enabled = false;

            animator.SetTrigger(DieId);
        }
    }
}
