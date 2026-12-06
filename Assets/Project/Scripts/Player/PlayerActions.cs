using System;
using System.Collections.Generic;
using PROCEDURAL_GAME.CameraControl;
using PROCEDURAL_GAME.Core;
using PROCEDURAL_GAME.Effects;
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
    /// MIRA ASSISTIDA: ao atacar, o alvo é a zumbi viva de menor ângulo a partir da manete (ou da frente do corpo, com a manete solta; em
    /// 1ª pessoa, da câmera, num cone estreito), com a distância como desempate e sem tronco/pedra no caminho. Durante a preparação do
    /// golpe o corpo vira para ela em ~<see cref="assistTurnSeconds"/> e chega o passo que falta (até <see cref="assistMaxApproach"/> m)
    /// para o membro que golpeia (alcance medido no clipe) cair nela. Caída no chão, o golpe é o PISÃO (Stomp), mirado no tronco.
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
            Eat,
            PickUpWeapon
        }

        /// <summary>Um golpe com arma: duração na tela, janela do impacto, dano, alcance da mão e avanço do clipe (gravados pelo menu).</summary>
        [Serializable]
        public struct MeleeAttack
        {
            [Min(0.1f)] public float seconds;
            public Vector2 hitWindow;
            [Min(0f)] public float damage;
            public Vector2 reach;
            public AnimationCurve travelX;
            public AnimationCurve travelZ;
        }

        private static readonly int HookId = Animator.StringToHash("Hook");
        private static readonly int KickId = Animator.StringToHash("Kick");
        private static readonly int UppercutId = Animator.StringToHash("Uppercut");
        private static readonly int StompId = Animator.StringToHash("Stomp");

        // Golpes de machado (gatilho e estado têm o mesmo nome no controller).
        private static readonly int[] AxeIds = { Animator.StringToHash("Axe1"), Animator.StringToHash("Axe2"), Animator.StringToHash("Axe3") };
        private static readonly int CollectId = Animator.StringToHash("Collect");
        private static readonly int DieId = Animator.StringToHash("Die");
        private static readonly int AttackingId = Animator.StringToHash("Attacking");
        private static readonly int HurtId = Animator.StringToHash("Hurt");

        // Nomes dos estados no controller (PlayerBuilder): o avanço do golpe segue o tempo DESTE estado.
        private static readonly int UppercutStateHash = Animator.StringToHash("Uppercut");
        private static readonly int StompStateHash = Animator.StringToHash("Stomp");

        // Pedido de golpe com avanço que não chegou ao Animator neste tempo (s) (ex.: reação a golpe antes de entrar): desiste do avanço.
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

        [Header("Pisão (Stomp): golpe contra a zumbi caída; duração, janela e membro gravados pelo menu Setup Player Model")]
        [Tooltip("Duração na tela (s). 0 = sem o clipe (o golpe contra a caída é a sequência normal).")]
        [SerializeField, Min(0f)] private float stompSeconds;

        [SerializeField] private Vector2 stompHitWindow = new Vector2(0.35f, 0.55f);

        [SerializeField] private HumanBodyBones stompLimb = HumanBodyBones.RightFoot;

        [Tooltip("Dano do pisão (a caída não reage, só perde vida; golpe fatal = desaba até a pose de morte).")]
        [SerializeField, Min(0f)] private float stompDamage = 1.5f;

        [Tooltip("Avanço do corpo no clipe do pisão (m; x = direita, z = frente), como no uppercut. Vazio = no lugar.")]
        [SerializeField] private AnimationCurve stompTravelX = new AnimationCurve();

        [SerializeField] private AnimationCurve stompTravelZ = new AnimationCurve();

        [Header("Alcance de cada golpe (m; x = direita, z = frente do corpo, no impacto), medido pelo menu Setup Player Model")]
        [Tooltip("Onde a mão/pé que golpeia está no meio do impacto, em relação ao Player no começo do golpe (inclui o avanço do próprio clipe). A mira assistida chega o corpo para esse ponto cair no alvo.")]
        [SerializeField] private Vector2 hookReach = new Vector2(0.3f, 1.3f);

        [SerializeField] private Vector2 kickReach = new Vector2(0.1f, 1.7f);

        [SerializeField] private Vector2 uppercutReach = new Vector2(0.2f, 1.4f);

        [SerializeField] private Vector2 stompReach = new Vector2(0.25f, 0.8f);

        [Header("Mira assistida")]
        [Tooltip("Distância máxima (m, no plano, do Player ao alvo) para o golpe procurar o alvo.")]
        [SerializeField, Min(0f)] private float assistRange = 5.5f;

        [Tooltip("3ª pessoa: ângulo máximo (graus) entre a direção pedida (manete; solta = frente do corpo) e o alvo.")]
        [SerializeField, Range(0f, 180f)] private float assistMaxAngle = 90f;

        [Tooltip("1ª pessoa: ângulo máximo (graus) entre a câmera e o alvo. Estreito: a câmera só corrige um pouco quando o alvo já está quase na mira.")]
        [SerializeField, Range(0f, 90f)] private float firstPersonAssistAngle = 30f;

        [Tooltip("Peso da distância na escolha (o ângulo pesa 1): entre dois alvos quase no mesmo ângulo, ganha o mais perto.")]
        [SerializeField, Min(0f)] private float assistDistanceWeight = 0.35f;

        [Tooltip("Tempo (s) do giro do corpo até o alvo, no começo do golpe.")]
        [SerializeField, Min(0.02f)] private float assistTurnSeconds = 0.1f;

        [Tooltip("Passo máximo (m) que o corpo dá até o alvo durante a preparação do golpe, se ele estiver um pouco além do alcance.")]
        [SerializeField, Min(0f)] private float assistMaxApproach = 1.5f;

        [Tooltip("Quanto do raio do alvo de pé (0 a 1) o membro entra no impacto: 0 = encosta na superfície, 1 = chega ao centro. Era 0,6 (o golpe mirava dentro do corpo e parecia atravessar); agora mira quase a superfície.")]
        [SerializeField, Range(0f, 1f)] private float strikeDepth = 0.1f;

        [Tooltip("Pisão: correção máxima (m) para o lado e para trás, para o pé cair no tronco da caída.")]
        [SerializeField, Min(0f)] private float stompMaxSideStep = 0.6f;

        [Header("Machado (gravado pelo menu Setup Player Model): Horizontal > Downward")]
        [Tooltip("Os golpes com o machado na mão, em sequência no botão Atacar (o Backhand saiu a pedido do usuário).")]
        [SerializeField] private MeleeAttack[] axeAttacks =
        {
            new MeleeAttack { seconds = 1.1f, hitWindow = new Vector2(0.3f, 0.5f), damage = 2f, reach = new Vector2(0.3f, 1.2f) },
            new MeleeAttack { seconds = 1.4f, hitWindow = new Vector2(0.35f, 0.55f), damage = 3f, reach = new Vector2(0.2f, 1.2f) }
        };

        // Golpes de machado em uso: os gravados, até o número de gatilhos conhecidos.
        private int AxeAttackCount => axeAttacks != null ? Mathf.Min(axeAttacks.Length, AxeIds.Length) : 0;

        [Tooltip("Quanto a cabeça do machado vai além da mão (m, para a frente): soma ao alcance medido da mão na mira assistida.")]
        [SerializeField, Min(0f)] private float axeReachBonus = 0.8f;

        [Tooltip("Energia gasta (0 a 1) por golpe de machado.")]
        [SerializeField, Range(0f, 1f)] private float axeEnergyCost = 0.18f;

        [Header("Pegar do chão: vira para o objeto, chega perto e leva a mão até ele (IK só nesse trecho)")]
        [Tooltip("Onde a mão DIREITA fica no ponto mais baixo do agachar (m; x = direita, z = frente), medido no clipe pelo menu Setup Player Model. O corpo se posiciona para essa mão cair no objeto.")]
        [SerializeField] private Vector2 pickupHandReachRight = new Vector2(0.25f, 0.55f);

        [Tooltip("O mesmo para a mão ESQUERDA (usada quando a direita está com o machado).")]
        [SerializeField] private Vector2 pickupHandReachLeft = new Vector2(-0.25f, 0.55f);

        [Tooltip("Passo máximo (m) que o corpo dá até o objeto durante o agachar.")]
        [SerializeField, Min(0f)] private float pickupMaxStep = 2.5f;

        [Tooltip("Ponto do agachar (0 a 1) em que a mão começa a ir até o objeto; no ponto mais baixo ela chega.")]
        [SerializeField, Range(0f, 1f)] private float handReachStart = 0.3f;

        [Tooltip("Ponto do levantar (0 a 1) em que a mão já voltou toda à animação (o IK desliga aos poucos até aqui).")]
        [SerializeField, Range(0.05f, 1f)] private float handReleaseFraction = 0.45f;

        [Tooltip("Altura (m) acima do pé do objeto onde a mão pega: comida.")]
        [SerializeField, Min(0f)] private float foodGrabHeight = 0.2f;

        [Tooltip("Altura (m) acima do machado caído onde a mão pega.")]
        [SerializeField, Min(0f)] private float axeGrabHeight = 0.06f;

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
        private bool hasStompParameter;
        private bool hasAxeParameters;
        private PlayerCameraController cameraController;
        private PlayerWeapon weapon;
        private int axeComboIndex;

        // Golpe em curso é de arma: o acerto segue a lâmina (base e ponta), não a mão.
        private bool weaponStrike;
        private Vector3 lastBladeBase;

        // Pegar do chão: mão que vai ao objeto, ponto de pegar, onde essa mão fica no agachar, quando começou, giro e passo já dado.
        private bool reachActive;
        private AvatarIKGoal reachHand = AvatarIKGoal.RightHand;
        private Vector3 reachTarget;
        private Vector2 reachOffset;
        private float reachStartedAt;
        private float reachTurnSpeed;
        private Vector3 reachApproach;

        // Mira assistida do golpe em curso: alvo (até o impacto: giro e passo), alvo do acerto (até o fim do golpe), alcance do golpe,
        // passo já dado e velocidade do giro.
        private IAimTarget aimTarget;
        private IAimTarget strikeTarget;
        private Vector2 aimReach;
        private bool aimIsStomp;
        private bool aimUsesTravel;
        private Vector3 approachApplied;
        private float aimTurnSpeed;
        private readonly RaycastHit[] sightHits = new RaycastHit[8];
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

        // Avanço do golpe (uppercut, pisão): estado acompanhado, curvas, já achou o estado no Animator, último ponto aplicado (m, no espaço
        // do corpo) e prazo para achar.
        private int travelStateHash;
        private AnimationCurve travelCurveX;
        private AnimationCurve travelCurveZ;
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
            hasStompParameter = animator != null && PlayerAnimator.HasParameter(animator, StompId);
            hasAxeParameters = animator != null && PlayerAnimator.HasParameter(animator, AxeIds[0]);
            weapon = GetComponent<PlayerWeapon>();
        }

        private void Start()
        {
            world = FindObjectOfType<WorldGenerator>();
            cameraController = FindObjectOfType<PlayerCameraController>();
        }

        private bool CanStomp => hasStompParameter && stompSeconds > 0.05f;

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
                UpdateReach();
                if (pendingEffect != Interaction.None && Time.time >= effectAt) ApplyEffect();

                if (attacking)
                {
                    UpdateAim();
                    ReadAttackInput();
                    if (TryCancelAttack()) return;
                    UpdateAttackChain();
                }

                if (Time.time >= lockedUntil) Unlock();
                return;
            }

            UpdateAvailable();

            // JumpAllowed é falso no ar e durante o pouso: não ataca nesses momentos. Sacando ou guardando a arma também não.
            if (input.AttackPressed && movement.JumpAllowed && (weapon == null || !weapon.IsBusy)) StartAttack();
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

            if (!TryGetStatePhase(travelStateHash, out float phase))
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
            Vector2 offset = new Vector2(travelCurveX.Evaluate(phase), travelCurveZ.Evaluate(phase));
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

        private static bool HasTravel(AnimationCurve x, AnimationCurve z) => x != null && z != null && x.length >= 2 && z.length >= 2;

        // Começa a acompanhar o avanço do clipe do golpe (a cápsula anda junto com a animação). Sem curva, o golpe fica no lugar.
        private void StartTravel(int stateHash, AnimationCurve x, AnimationCurve z)
        {
            travelStateHash = stateHash;
            travelCurveX = x;
            travelCurveZ = z;
            travelTracking = HasTravel(x, z);
            travelStarted = false;
            travelLast = Vector2.zero;
            travelDeadline = Time.time + TravelStartTimeout;
        }

        /// <summary>
        /// Na janela de impacto, varre a cápsula entre a posição do membro no frame anterior e a atual: golpe rápido não atravessa o alvo
        /// entre dois frames. Cada alvo conta uma vez por golpe.
        /// </summary>
        private void UpdateStrike()
        {
            bool bladeReady = weaponStrike && weapon != null;
            if ((!bladeReady && strikeBone == null) || Time.time < impactStartAt || Time.time > recoveryAt)
            {
                hasLastStrikePoint = false;
                return;
            }

            // Arma: a ponta da lâmina varre o espaço entre frames e o fio inteiro (base -> ponta) conta no frame. Mão/pé: só o membro.
            Vector3 point = bladeReady ? weapon.BladeTip : strikeBone.position;
            Vector3 bladeBasePoint = bladeReady ? weapon.BladeBase : point;
            float radius = bladeReady ? weapon.BladeRadius : strikeRadius;
            if (!hasLastStrikePoint)
            {
                lastStrikePoint = point;
                lastBladeBase = bladeBasePoint;
            }

            StrikeCapsule(lastStrikePoint, point, radius);
            if (bladeReady)
            {
                StrikeCapsule(bladeBasePoint, point, radius);
                StrikeCapsule(lastBladeBase, bladeBasePoint, radius);
            }

            // O alvo da mira também pela distância ao CORPO: caída, o corpo deitado fica longe da cápsula de pé (que nem segura o jogador).
            if (strikeTarget != null && strikeTarget.IsAimable)
            {
                IHittable aimed = strikeTarget.Hittable;
                Vector3 middle = (lastStrikePoint + point) * 0.5f;
                float distance = Mathf.Min(strikeTarget.DistanceToBody(point), strikeTarget.DistanceToBody(middle));
                if (bladeReady) distance = Mathf.Min(distance, strikeTarget.DistanceToBody((bladeBasePoint + point) * 0.5f));

                if (aimed != null && !struck.Contains(aimed) && distance <= radius)
                {
                    struck.Add(aimed);
                    if (aimed.ReceiveHit(strikeDamage, transform.position)) SpillBlood(strikeTarget, point);
                }
            }

            lastStrikePoint = point;
            lastBladeBase = bladeBasePoint;
            hasLastStrikePoint = true;
        }

        // Acerta o que encostar na cápsula a..b (cada alvo uma vez por golpe; o próprio Player não conta).
        private void StrikeCapsule(Vector3 a, Vector3 b, float radius)
        {
            int count = Physics.OverlapCapsuleNonAlloc(a, b, radius, strikeHits, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
            {
                Collider hit = strikeHits[i];
                if (hit.transform.IsChildOf(transform)) continue;

                IHittable target = hit.GetComponentInParent<IHittable>();
                if (target == null || struck.Contains(target)) continue;

                struck.Add(target);
                if (target.ReceiveHit(strikeDamage, transform.position)) SpillBlood(hit.GetComponentInParent<IAimTarget>(), (a + b) * 0.5f);
            }
        }

        /// <summary>
        /// Sangue do acerto: respingo na SUPERFÍCIE do corpo (de pé, o ponto do golpe levado ao contorno do tronco em volta do eixo do alvo,
        /// na altura do golpe; caído, o próprio ponto do membro), jogado para longe do jogador e no sentido do golpe; arma = respingo
        /// pesado; golpe que mata = o maior. A mancha no chão vem junto (BloodEffects).
        /// </summary>
        private void SpillBlood(IAimTarget target, Vector3 point)
        {
            Vector3 contact = point;
            if (target != null && !target.IsLyingDown && target.Root != null)
            {
                Vector3 aim = target.AimPoint;
                Vector3 axis = new Vector3(target.Root.position.x, Mathf.Clamp(point.y, aim.y - 1.2f, aim.y + 0.9f), target.Root.position.z);
                Vector3 outward = Flat(point - axis);
                if (outward.sqrMagnitude < 1e-4f) outward = Flat(transform.position - axis);
                if (outward.sqrMagnitude < 1e-4f) outward = -transform.forward;
                contact = axis + outward.normalized * (target.AimRadius * 0.7f);
            }

            Vector3 away = Flat(contact - transform.position);
            away = away.sqrMagnitude > 1e-4f ? away.normalized : Flat(transform.forward).normalized;
            Vector3 swing = hasLastStrikePoint ? point - lastStrikePoint : Vector3.zero;
            swing = swing.sqrMagnitude > 1e-6f ? swing.normalized : away;
            Vector3 direction = away * 0.7f + swing * 0.3f + Vector3.up * (target != null && target.IsLyingDown ? 0.8f : 0.2f);

            bool fatal = target != null && !target.IsAimable;
            BloodHit kind = fatal ? BloodHit.Fatal : weaponStrike ? BloodHit.Heavy : BloodHit.Light;
            BloodEffects.Hit(contact, direction, kind);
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
            BleedFrom(attacker, damage);
            if (dead || stats.IsDead) return;

            bool inImpact = attacking && Time.time >= impactStartAt && Time.time < recoveryAt;
            if (inImpact || hurtSeconds <= 0f || !hasHurtParameter) return;
            if (movement.IsSwimming || movement.IsRolling || !movement.JumpAllowed || !movement.IsGrounded) return;

            // Coleta interrompida não acontece; golpe interrompido não acerta mais.
            EndReach();
            pendingEffect = Interaction.None;
            pendingPickup = null;
            attacking = false;
            attackQueued = false;
            jumpQueued = false;
            strikeBone = null;
            EndAim(true);
            SetAttacking(false);

            animator.ResetTrigger(HookId);
            animator.ResetTrigger(KickId);
            animator.ResetTrigger(UppercutId);
            if (hasStompParameter) animator.ResetTrigger(StompId);
            if (hasAxeParameters) foreach (int axeId in AxeIds) animator.ResetTrigger(axeId);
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
            EndAim(true);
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
            StartReach();
        }

        // ---------------------------------------------------------------------------------------------------------------
        // Pegar do chão
        // ---------------------------------------------------------------------------------------------------------------

        /// <summary>
        /// Ao pegar comida ou o machado: durante o agachar o corpo vira para o objeto e dá o passo que falta (até <see cref="pickupMaxStep"/>)
        /// para a mão (onde ela fica no ponto mais baixo do clipe, medido pelo menu) cair nele; a mão vai por IK até o objeto e chega no
        /// ponto mais baixo, quando o efeito acontece; no levantar o IK desliga aos poucos. Com o machado na mão direita, pega com a
        /// esquerda. Beber não tem objeto: só agacha, como antes.
        /// </summary>
        private void StartReach()
        {
            reachActive = false;

            Vector3 target;
            float height;
            if (pendingEffect == Interaction.Eat && pendingPickup != null)
            {
                target = pendingPickup.Position;
                height = foodGrabHeight;
            }
            else if (pendingEffect == Interaction.PickUpWeapon && weapon != null)
            {
                target = weapon.GroundPosition;
                height = axeGrabHeight;
            }
            else
            {
                return;
            }

            bool leftHand = weapon != null && weapon.IsArmed;
            reachHand = leftHand ? AvatarIKGoal.LeftHand : AvatarIKGoal.RightHand;
            reachOffset = leftHand ? pickupHandReachLeft : pickupHandReachRight;
            reachTarget = target + Vector3.up * height;
            reachStartedAt = Time.time;
            reachApproach = Vector3.zero;
            reachActive = true;

            // Giro na primeira parte do agachar, com velocidade constante.
            Vector3 to = Flat(target - transform.position);
            float angle = to.sqrMagnitude > 1e-4f ? Vector3.Angle(Flat(transform.forward), to) : 0f;
            reachTurnSpeed = Mathf.Max(360f, angle / Mathf.Max(0.05f, crouchDownSeconds * 0.35f));

            UpdateReach();
        }

        private void UpdateReach()
        {
            if (!reachActive) return;

            float elapsed = Time.time - reachStartedAt;
            if (elapsed > crouchDownSeconds + crouchUpSeconds * handReleaseFraction)
            {
                EndReach();
                return;
            }

            // Do ponto mais baixo em diante o corpo fica onde está; só a mão volta aos poucos.
            if (Time.time >= effectAt)
            {
                movement.ClearActionFacing();
                return;
            }

            Vector3 to = Flat(reachTarget - transform.position);
            if (to.sqrMagnitude < 1e-4f) return;

            Vector3 direction = to.normalized;
            movement.SetActionFacing(direction, reachTurnSpeed);

            // Passo que falta para a mão (já virada para o objeto) cair nele; distribuído até um pouco antes do ponto mais baixo.
            Vector3 handOffset = Quaternion.LookRotation(direction) * new Vector3(reachOffset.x, 0f, reachOffset.y);
            Vector3 needed = Flat(reachTarget) - (Flat(transform.position) + handOffset);
            needed = Vector3.ClampMagnitude(needed, Mathf.Max(0f, pickupMaxStep - reachApproach.magnitude));
            if (needed.sqrMagnitude < 1e-6f) return;

            float remaining = effectAt - crouchDownSeconds * 0.15f - Time.time;
            Vector3 step = needed * Mathf.Clamp01(Time.deltaTime / Mathf.Max(remaining, Time.deltaTime));
            movement.AddActionMotion(step);
            reachApproach += step;
        }

        private void EndReach()
        {
            if (reachActive) movement.ClearActionFacing();
            reachActive = false;
        }

        /// <summary>
        /// Mão que vai até o objeto do chão (PlayerHandReachIK), o ponto e o peso do IK: sobe de <see cref="handReachStart"/> do agachar até 1
        /// no ponto mais baixo e cai até zero em <see cref="handReleaseFraction"/> do levantar. Falso = sem IK de mão agora.
        /// </summary>
        public bool TryGetHandReach(out AvatarIKGoal hand, out Vector3 target, out float weight)
        {
            hand = reachHand;
            target = reachTarget;
            weight = 0f;
            if (!reachActive || dead) return false;

            float elapsed = Time.time - reachStartedAt;
            if (elapsed < crouchDownSeconds)
            {
                weight = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(crouchDownSeconds * handReachStart, crouchDownSeconds, elapsed));
            }
            else
            {
                weight = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(crouchDownSeconds, crouchDownSeconds + crouchUpSeconds * handReleaseFraction, elapsed));
            }

            return weight > 0.001f;
        }

        private void StartAttack()
        {
            // Com o machado na mão (e o controller com os golpes dele) a sequência é a do machado.
            bool axeArmed = weapon != null && weapon.IsArmed && hasAxeParameters && AxeAttackCount > 0;
            if (axeArmed && axeComboIndex >= AxeAttackCount) axeComboIndex = 0;

            if (!stats.TrySpendEnergy(axeArmed ? axeEnergyCost : attackEnergyCost))
            {
                Message?.Invoke("Sem energia");
                return;
            }

            if (Time.time > attackEndsAt + comboResetSeconds)
            {
                comboIndex = 0;
                axeComboIndex = 0;
            }

            // Em 1ª pessoa o chute fica de fora (a perna subindo na frente da câmera não fica bom): só gancho e uppercut, alternados.
            if (comboIndex == 1 && movement.FaceCamera) comboIndex = 2;

            // Mira assistida: o alvo decide para onde o golpe vai; contra a zumbi caída o golpe é o pisão (não avança a sequência).
            IAimTarget target = FindAimTarget();
            bool stomp = target != null && target.IsLyingDown && CanStomp;

            // Ordem: gancho, chute, uppercut (pedido do usuário em 2026-11-17: o direto saiu e o gancho voltou a abrir a sequência).
            // Gancho e uppercut avançam o corpo no próprio clipe e NÃO deixam girar enquanto acontecem (pedido do usuário); o chute deixa.
            float seconds;
            Vector2 window;
            HumanBodyBones limb;
            Vector2 reach;
            bool canTurn;
            bool ownTravel = false;
            weaponStrike = false;
            switch (stomp ? -1 : axeArmed ? 10 + axeComboIndex : comboIndex)
            {
                case 10:
                case 11:
                case 12:
                    MeleeAttack axeAttack = axeAttacks[axeComboIndex];
                    seconds = axeAttack.seconds;
                    window = axeAttack.hitWindow;
                    limb = HumanBodyBones.RightHand;
                    reach = axeAttack.reach + new Vector2(0f, axeReachBonus);
                    strikeDamage = axeAttack.damage;
                    canTurn = false;
                    weaponStrike = true;
                    animator.SetTrigger(AxeIds[axeComboIndex]);
                    StartTravel(AxeIds[axeComboIndex], axeAttack.travelX, axeAttack.travelZ);
                    ownTravel = travelTracking;
                    break;
                case -1:
                    seconds = stompSeconds;
                    window = stompHitWindow;
                    limb = stompLimb;
                    reach = stompReach;
                    strikeDamage = stompDamage;
                    canTurn = false;
                    animator.SetTrigger(StompId);
                    StartTravel(StompStateHash, stompTravelX, stompTravelZ);
                    ownTravel = true;
                    break;
                case 0:
                    seconds = hookSeconds;
                    window = hookHitWindow;
                    limb = hookLimb;
                    reach = hookReach;
                    strikeDamage = hookDamage;
                    canTurn = false;
                    animator.SetTrigger(HookId);
                    break;
                case 1:
                    seconds = kickSeconds;
                    window = kickHitWindow;
                    limb = kickLimb;
                    reach = kickReach;
                    strikeDamage = kickDamage;
                    canTurn = true;
                    animator.SetTrigger(KickId);
                    break;
                default:
                    seconds = uppercutSeconds;
                    window = uppercutHitWindow;
                    limb = uppercutLimb;
                    reach = uppercutReach;
                    strikeDamage = uppercutDamage;
                    canTurn = false;
                    animator.SetTrigger(UppercutId);

                    // A cápsula acompanha o avanço do clipe (ver UpdateActionTravel).
                    StartTravel(UppercutStateHash, uppercutTravelX, uppercutTravelZ);
                    ownTravel = true;
                    break;
            }

            strikeBone = animator.isHuman ? animator.GetBoneTransform(limb) : null;
            impactStartAt = Time.time + seconds * Mathf.Clamp01(window.x);
            hasLastStrikePoint = false;
            struck.Clear();

            if (stomp) { }
            else if (axeArmed) axeComboIndex = (axeComboIndex + 1) % AxeAttackCount;
            else comboIndex = (comboIndex + 1) % 3;
            attacking = true;
            jumpQueued = false;
            attackEndsAt = Time.time + seconds;
            recoveryAt = Time.time + seconds * Mathf.Clamp01(window.y);
            SetAttacking(true);
            // Durante o golpe (e a espera depois dele) o corpo não anda; só o chute deixa virar para mudar a direção do ataque.
            Lock(seconds + attackRecovery, canTurn);
            BeginAim(target, reach, stomp, ownTravel);
        }

        // ---------------------------------------------------------------------------------------------------------------
        // Mira assistida
        // ---------------------------------------------------------------------------------------------------------------

        /// <summary>
        /// Alvo do golpe: a zumbi viva de MENOR ÂNGULO a partir da direção de referência (3ª pessoa: a manete inclinada; solta, a frente do
        /// corpo; 1ª pessoa: a câmera, num cone estreito), até <see cref="assistRange"/> m, sem tronco ou pedra no caminho. A distância entra
        /// como desempate (<see cref="assistDistanceWeight"/>). Nulo = nenhum: o golpe vai para onde já iria.
        /// </summary>
        private IAimTarget FindAimTarget()
        {
            Vector3 forward = Flat(transform.forward);
            Vector3 reference;
            float maxAngle;

            if (movement.FaceCamera && movement.CameraTransform != null)
            {
                reference = Flat(movement.CameraTransform.forward);
                maxAngle = firstPersonAssistAngle;
            }
            else
            {
                Vector3 stick = movement.StickDirection;
                reference = stick.sqrMagnitude > MoveCancelThreshold * MoveCancelThreshold ? Flat(stick) : forward;
                maxAngle = assistMaxAngle;
            }

            if (reference.sqrMagnitude < 1e-4f) reference = forward;

            IAimTarget best = null;
            float bestScore = float.MaxValue;
            IReadOnlyList<IAimTarget> all = AimTargets.All;

            for (int i = 0; i < all.Count; i++)
            {
                IAimTarget candidate = all[i];
                if (candidate == null || !candidate.IsAimable) continue;

                Vector3 to = Flat(candidate.AimPoint - transform.position);
                float distance = to.magnitude;
                if (distance > assistRange + candidate.AimRadius) continue;

                float angle = distance < 0.05f ? 0f : Vector3.Angle(reference, to);
                if (angle > maxAngle) continue;

                float score = angle / Mathf.Max(1f, maxAngle) + assistDistanceWeight * distance / Mathf.Max(0.1f, assistRange);
                if (score >= bestScore || !HasLineOfSight(candidate)) continue;

                bestScore = score;
                best = candidate;
            }

            return best;
        }

        // Linha do meio do corpo do Player ao alvo sem tronco/pedra no meio (o relevo do terreno não conta: uma lombada não esconde ninguém).
        private bool HasLineOfSight(IAimTarget candidate)
        {
            Vector3 from = transform.position;
            Vector3 to = candidate.AimPoint + Vector3.up * 0.3f;
            Vector3 delta = to - from;
            float length = delta.magnitude;
            if (length < 0.05f) return true;

            int count = Physics.RaycastNonAlloc(from, delta / length, sightHits, length, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
            {
                Collider hit = sightHits[i].collider;
                if (hit.transform.IsChildOf(transform)) continue;
                if (candidate.Root != null && hit.transform.IsChildOf(candidate.Root)) continue;
                if (hit.TryGetComponent(out WalkableSurface surface) && surface.IsTerrain) continue;
                return false;
            }

            return true;
        }

        // ownTravel: o golpe anda pelo próprio clipe (uppercut, pisão): o avanço já feito sai do que falta para o alcance.
        private void BeginAim(IAimTarget target, Vector2 reach, bool stomp, bool ownTravel)
        {
            aimUsesTravel = ownTravel;
            aimTarget = target;
            strikeTarget = target;
            aimReach = reach;
            aimIsStomp = stomp;
            approachApplied = Vector3.zero;

            if (target == null)
            {
                movement.ClearActionFacing();
                return;
            }

            // Giro em ~assistTurnSeconds, rápido e com velocidade constante (sem estalo).
            Vector3 to = Flat(target.AimPoint - transform.position);
            float angle = to.sqrMagnitude > 1e-4f ? Vector3.Angle(Flat(transform.forward), to) : 0f;
            aimTurnSpeed = Mathf.Max(360f, angle / assistTurnSeconds);

            // 1ª pessoa: o corpo acompanha a câmera, então a câmera também vira (pouco: o cone é estreito).
            if (movement.FaceCamera && cameraController != null && to.sqrMagnitude > 1e-4f)
            {
                cameraController.TurnTowardsYaw(Quaternion.LookRotation(to).eulerAngles.y, assistTurnSeconds);
            }

            UpdateAim();
        }

        /// <summary>
        /// Até o começo do impacto: vira o corpo para o alvo e chega o passo que falta para o membro que golpeia (alcance medido) cair nele.
        /// Recalculado a cada frame (o alvo pode andar ou cair); o passo é distribuído pelo tempo que falta até o impacto, então termina
        /// exatamente nele. Nunca recua num soco; no pisão corrige um pouco para o lado e para trás, para o pé cair no tronco.
        /// </summary>
        private void UpdateAim()
        {
            if (aimTarget == null) return;

            if (!aimTarget.IsAimable || Time.time >= impactStartAt)
            {
                EndAim(false);
                return;
            }

            Vector3 targetPoint = aimTarget.AimPoint;
            Vector3 to = Flat(targetPoint - transform.position);
            if (to.sqrMagnitude < 1e-4f) return;

            Vector3 direction = to.normalized;
            movement.SetActionFacing(direction, aimTurnSpeed);

            if (assistMaxApproach <= 0f) return;

            // Onde o membro vai estar no impacto, a partir daqui, já virado para o alvo (o avanço do clipe já andado sai da conta).
            Vector2 remainingReach = aimReach - (aimUsesTravel && travelTracking ? travelLast : Vector2.zero);
            Vector3 strikeOffset = Quaternion.LookRotation(direction) * new Vector3(remainingReach.x, 0f, remainingReach.y);

            // De pé, o membro entra strikeDepth do raio do alvo; caída, o ponto já é o tronco.
            Vector3 goal = Flat(targetPoint) - direction * (aimTarget.AimRadius * (1f - strikeDepth));
            Vector3 needed = goal - (Flat(transform.position) + strikeOffset);

            float ahead = Vector3.Dot(needed, direction);
            Vector3 side = needed - direction * ahead;
            if (aimIsStomp)
            {
                ahead = Mathf.Max(ahead, -stompMaxSideStep);
                side = Vector3.ClampMagnitude(side, stompMaxSideStep);
            }
            else
            {
                ahead = Mathf.Max(0f, ahead);
                side = Vector3.zero;
            }

            Vector3 total = direction * ahead + side;
            float budget = Mathf.Max(0f, assistMaxApproach - approachApplied.magnitude);
            total = Vector3.ClampMagnitude(total, budget);
            if (total.sqrMagnitude < 1e-6f) return;

            // Distribui o que falta pelo tempo até o impacto: chega junto com o golpe.
            float remaining = impactStartAt - Time.time;
            Vector3 step = total * Mathf.Clamp01(Time.deltaTime / Mathf.Max(remaining, Time.deltaTime));
            movement.AddActionMotion(step);
            approachApplied += step;
        }

        // Fim do giro/passo da mira (no impacto, ou o golpe acabou). allDone = o golpe acabou: o alvo do acerto também sai.
        private void EndAim(bool allDone)
        {
            if (aimTarget != null || allDone) movement.ClearActionFacing();
            aimTarget = null;
            if (allDone) strikeTarget = null;
        }

        private static Vector3 Flat(Vector3 vector)
        {
            vector.y = 0f;
            return vector;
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
            else if (weapon != null && weapon.CanPickUp) Available = Interaction.PickUpWeapon;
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
            else if (pendingEffect == Interaction.PickUpWeapon)
            {
                if (weapon != null) weapon.PickUp();
                Message?.Invoke("Você pegou o machado");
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

        // Golpe recebido: respingo no peito, do lado de quem bateu, jogado para trás; sangue na borda da tela (mais forte com mais dano).
        private void BleedFrom(Component attacker, float damage)
        {
            Vector3 chest = transform.position + Vector3.up * (0.5f * transform.lossyScale.y);
            Vector3 toAttacker = attacker != null ? Flat(attacker.transform.position - transform.position) : Flat(transform.forward);
            toAttacker = toAttacker.sqrMagnitude > 1e-4f ? toAttacker.normalized : Flat(transform.forward).normalized;

            BloodEffects.Hit(chest + toAttacker * 0.45f, -toAttacker + Vector3.up * 0.25f, BloodHit.Player);
            BloodEffects.ScreenHit(Mathf.Lerp(0.6f, 1f, Mathf.Clamp01(damage / 0.3f)));
        }

        private void OnDied()
        {
            dead = true;
            killer = pendingAttacker;

            // Morto por um inimigo (devorado): o sangue se espalha debaixo do corpo.
            if (killer != null && animator != null && animator.isHuman) BloodEffects.PoolUnder(animator.GetBoneTransform(HumanBodyBones.Hips));
            Available = Interaction.None;
            movement.ActionLocked = true;
            movement.TurnWhileLocked = false;
            attacking = false;
            EndAim(true);
            EndReach();
            SetAttacking(false);

            // O ajuste dos pés ao chão puxaria as pernas do corpo caído.
            PlayerFootIK footIk = animator.GetComponent<PlayerFootIK>();
            if (footIk != null) footIk.enabled = false;

            animator.SetTrigger(DieId);
        }
    }
}
