using PROCEDURAL_GAME.World;
using UnityEngine;

namespace PROCEDURAL_GAME.Player
{
    /// <summary>
    /// Move o personagem com CharacterController: deslocamento horizontal, rotação e gravidade.
    /// O input vem do <see cref="PlayerInputReader"/>.
    /// </summary>
    // Ordem 100: roda depois do EventSystem (ordem 0), que é quem entrega os toques da tela neste frame.
    [DefaultExecutionOrder(100)]
    [RequireComponent(typeof(CharacterController))]
    [RequireComponent(typeof(PlayerInputReader))]
    public class PlayerMovement : MonoBehaviour
    {
        // Velocidade horizontal (m/s) até a qual o Player conta como parado para o pulo.
        private const float StandingSpeed = 0.05f;

        [Header("Movimento")]
        [Tooltip("Velocidade ao andar, em metros por segundo.")]
        [SerializeField, Min(0f)] private float walkSpeed = 5f;

        [Tooltip("Velocidade ao correr (segurando Shift / clique do analógico esquerdo), em metros por segundo.")]
        [SerializeField, Min(0f)] private float sprintSpeed = 8f;

        [Tooltip("Quão rápido o personagem vira para a direção do movimento, em graus por segundo. No chão a DIREÇÃO do deslocamento também vira nesta velocidade (não muda de uma vez): o corpo nunca anda de lado ou de ré com a animação de andar para a frente.")]
        [SerializeField, Min(0f)] private float rotationSpeed = 720f;

        [Tooltip("Rampa de saída (s): tempo para ir de parado até a velocidade de ANDAR (correr leva proporcionalmente mais). A animação de andar entra nesse tempo (fade + marcha), então o deslocamento não fica à frente da animação. Parar continua na hora. 0 = sai na velocidade cheia. Vale também para o giro do corpo parado em 1ª pessoa.")]
        [SerializeField, Range(0f, 0.6f)] private float startRampSeconds = 0.2f;

        [Tooltip("Durante um ataque: velocidade (graus por segundo) com que o corpo vira para onde a manete aponta (3ª pessoa) ou para a câmera (1ª). Mais lenta que a normal, para o golpe mudar de direção sem o corpo girar de uma vez.")]
        [SerializeField, Min(0f)] private float actionTurnSpeed = 450f;

        [Header("Pulo")]
        [Tooltip("Altura máxima do pulo, em metros. A velocidade inicial é calculada a partir dela e da gravidade.")]
        [SerializeField, Min(0f)] private float jumpHeight = 1.5f;

        [Tooltip("Altura do pulo em movimento (andando ou correndo), em metros. Menor que a do pulo parado: somada à velocidade para a frente, a subida ficava íngreme.")]
        [SerializeField, Min(0f)] private float movingJumpHeight = 1.1f;

        [Tooltip("Gravidade só durante o pulo em movimento (m/s², negativa). Mais fraca = saída do chão com menos velocidade, subida mais suave.")]
        [SerializeField] private float movingJumpGravity = -11f;

        [Header("No ar")]
        [Tooltip("No ar a manete muda a velocidade horizontal com esta aceleração (m/s²): dá para corrigir a direção, mas o salto tem embalo. Soltar a manete NÃO para o corpo no ar.")]
        [SerializeField, Min(0f)] private float airAcceleration = 8f;

        [Tooltip("Pulo PARADO: o corpo sai para a frente com esta velocidade (m/s). Menor que a de andar: o pulo em movimento vai mais longe.")]
        [SerializeField, Min(0f)] private float standingJumpForwardSpeed = 3f;

        [Tooltip("Pulo em movimento: o embalo da decolagem é multiplicado por isto (salto mais longo). No ar, a correção da manete mira a mesma velocidade aumentada, senão o embalo extra sumia. O menu Setup Player Model grava.")]
        [SerializeField, Range(1f, 1.6f)] private float movingJumpSpeedBoost = 1.2f;

        [Header("Gravidade")]
        [Tooltip("Aceleração da gravidade (negativa = para baixo), em m/s².")]
        [SerializeField] private float gravity = -20f;

        [Tooltip("Pequena força para baixo enquanto está no chão. Mantém o personagem 'colado' em rampas.")]
        [SerializeField] private float groundedStickVelocity = -2f;

        [Header("Pulo parado")]
        [Tooltip("Pulando PARADO, o corpo agacha (preparação do clipe de pulo parado) por este tempo (s) antes de sair do chão. 0 = sai na hora. Andando ou correndo, o pulo sai na hora. O menu Setup Player Model grava o valor pelo clipe.")]
        [SerializeField, Range(0f, 1.5f)] private float standingJumpWindUp = 0f;

        [Header("Rolagem (fim do pulo em movimento, 3ª pessoa)")]
        [Tooltip("Pulo em movimento termina rolando: sobe com o clipe de pulo e desce com o Falling To Roll, que rola ao tocar o chão.")]
        [SerializeField] private bool rollAfterMovingJump = true;

        [Tooltip("Duração (s) do clipe Falling To Roll. 0 = sem clipe: o pulo em movimento pousa normal. O menu Setup Player Model grava.")]
        [SerializeField, Min(0f)] private float rollClipLength;

        [Tooltip("Ponto do clipe (0 a 1) em que o corpo toca o chão. Medido pelo menu.")]
        [SerializeField, Range(0f, 1f)] private float rollImpactPhase = 0.25f;

        [Tooltip("Ponto do clipe (0 a 1) em que o corpo já está de pé: a partir daqui o jogador volta a controlar (o resto do clipe vira o fade para andar/parado). Medido pelo menu.")]
        [SerializeField, Range(0f, 1f)] private float rollExitPhase = 0.85f;

        [Tooltip("Metros percorridos para a frente ao longo do clipe (x = ponto 0 a 1, y = m, já na escala do Player), medidos no clipe pelo menu. O deslocamento da rolagem sai daqui, então acompanha a animação. Vazia ou plana = clipe In Place: a rolagem usa o embalo do pouso.")]
        [SerializeField] private AnimationCurve rollDistance = new AnimationCurve();

        [Tooltip("Velocidade média (m/s) da rolagem no ritmo normal do clipe, entre o toque no chão e ficar de pé. Medida pelo menu.")]
        [SerializeField, Min(0.1f)] private float rollNaturalSpeed = 4f;

        [Tooltip("Ritmo da rolagem (1 = o do clipe) acompanha a velocidade do pouso dentro destes limites: correndo rola mais rápido e mais longe.")]
        [SerializeField] private Vector2 rollPlaybackRange = new Vector2(0.85f, 1.3f);

        [Tooltip("Rolando, o corpo vira para onde a manete aponta com esta velocidade (graus/s) e a rolagem segue a frente do corpo.")]
        [SerializeField, Min(0f)] private float rollTurnSpeed = 240f;

        [Tooltip("Só rola se, ao pular, a velocidade era pelo menos esta fração da de andar (uma esticada leve da manete pousa normal).")]
        [SerializeField, Range(0f, 1f)] private float rollMinSpeedFraction = 0.5f;

        [Header("Natação (lagos)")]
        [Tooltip("Velocidade nadando (m/s). Correndo ligado, nada mais rápido e gasta energia como na corrida.")]
        [SerializeField, Min(0f)] private float swimSpeed = 2.5f;

        [SerializeField, Min(0f)] private float swimSprintSpeed = 4f;

        [Tooltip("Boiando, quanto os pés ficam abaixo da superfície (m). Medido no clipe de boiar pelo menu: a cabeça fica fora d'água. Também é a profundidade a partir da qual o Player começa a nadar.")]
        [SerializeField, Min(0.1f)] private float floatDepth = 2.9f;

        [Tooltip("Água até esta profundidade (m) dá pé: o Player anda no fundo, nunca nada (nem mergulhado). Também nunca nada onde o fundo é mais raso que a profundidade de boiar, senão o corpo 'nadaria' encostado na areia.")]
        [SerializeField, Min(0f)] private float wadeDepth = 2.2f;

        [Tooltip("Margem (m) entre parar e voltar a nadar: na beirada o Player não fica trocando entre andar e nadar.")]
        [SerializeField, Min(0f)] private float swimHysteresis = 0.3f;

        [Tooltip("Profundidade mínima (m) da água para dar para mergulhar.")]
        [SerializeField, Min(0f)] private float diveMinDepth = 5f;

        [Tooltip("Velocidade (m/s) ao subir segurando o botão (Subir) debaixo d'água, e a do impulso para baixo ao mergulhar.")]
        [SerializeField, Min(0f)] private float swimVerticalSpeed = 2.5f;

        [Tooltip("Duração (s) do impulso para baixo ao mergulhar: o corpo afunda de verdade antes de a flutuação valer.")]
        [SerializeField, Min(0f)] private float diveSeconds = 0.8f;

        [Tooltip("Debaixo d'água sem mexer, o corpo sobe devagar (m/s): o ar dos pulmões puxa para cima.")]
        [SerializeField, Min(0f)] private float buoyancy = 0.5f;

        [Tooltip("Aceleração (m/s²) na água: menor = mais deslizado (inércia da água).")]
        [SerializeField, Min(0.1f)] private float swimAcceleration = 6f;

        [Tooltip("Debaixo d'água a direção segue a câmera; olhar até este ângulo (graus) para cima/baixo ainda nada reto (a câmera da 3ª pessoa já olha um pouco para baixo).")]
        [SerializeField, Range(0f, 45f)] private float underwaterPitchDeadZone = 15f;

        [Header("Troncos (pedras e terreno são chão firme: WalkableSurface)")]
        [Tooltip("Apoiado SÓ numa parte íngreme de um tronco (mais inclinada que o 'Slope Limit' do CharacterController, ou na quina), o corpo escorrega para fora com esta velocidade (m/s) e cai. O CharacterController do Unity não escorrega sozinho: ao pousar na base inclinada de uma árvore o Player ficava parado ali, erguido. Terreno e pedras (WalkableSurface) não entram nisso: em cima de uma pedra ele fica. (Era 4 m/s e o usuário achou que deslizava devagar.)")]
        [SerializeField, Min(0f)] private float steepSlideOutSpeed = 7f;

        [Tooltip("No ar, ao bater de lado num tronco, o embalo do pulo acaba (como uma pessoa que bate numa árvore em pleno salto): o corpo para de subir, perde o avanço e cai. Fica só este afastamento (m/s), para fora do obstáculo, para não descer raspando nele.")]
        [SerializeField, Min(0f)] private float obstaclePushOff = 1.2f;

        [Tooltip("Parte (0 a 1) da velocidade de LADO (paralela ao obstáculo) que sobra depois da batida. 0 = para tudo; o avanço CONTRA o obstáculo sempre acaba.")]
        [SerializeField, Range(0f, 1f)] private float obstacleKeepTangent = 0.15f;

        [Header("Primeira pessoa")]
        [Tooltip("Parado, o corpo só gira quando a câmera passa deste ângulo (graus) em relação a ele: o 'pescoço' aguenta isso. Andando, o corpo acompanha a câmera sempre.")]
        [SerializeField, Range(10f, 120f)] private float neckLimit = 50f;

        [Tooltip("Velocidade (graus por segundo) com que o corpo alcança a câmera parado, depois de passar do limite do pescoço.")]
        [SerializeField, Min(0f)] private float idleTurnSpeed = 300f;

        [Header("Referências")]
        [Tooltip("Câmera que define o que é 'frente'. Se vazio, usa a Main Camera.")]
        [SerializeField] private Transform cameraTransform;

        private CharacterController controller;
        private PlayerInputReader input;
        private float verticalVelocity;
        private float horizontalSpeed;
        private float activeGravity;
        private float activeJumpVelocity;
        private Vector3 horizontalVelocity;
        private bool turningToCamera;
        private int turnInPlace;
        private bool windingUp;
        private float windUpTimer;
        private bool jumpRequested;
        private float requestedSpeed;
        private bool rollArmed;
        private WorldGenerator world;
        private bool swimming;
        private bool submerged;
        private bool inWater;
        private float waterLevel;
        private float bedDepth;
        private Vector3 swimVelocity;
        private float diveTimer;
        private bool rolling;
        private float rollPhase;
        private float rollPlayback = 1f;
        private float rollLandingSpeed;
        private Vector3 rollDirection;
        private Vector3 airVelocity;
        private bool airborne;

        // Mira assistida do golpe: direção e velocidade de giro (ver SetActionFacing).
        private bool hasActionFacing;
        private Quaternion actionFacing;
        private float actionFacingSpeed;

        // Apoio íngreme: contatos do Move deste frame (algum apoio firme? algum íngreme de tronco?), direção para sair dele, e o
        // resultado (apoiado só no íngreme: escorrega e não conta como chão).
        private bool firmContact;
        private bool steepContact;
        private Vector3 steepAway;
        private bool steepPerched;
        private Vector3 steepSlideDirection;

        // Batida de lado num tronco no Move deste frame (soma das normais no plano) e "já bateu neste salto" (sem controle no ar e
        // sem rolagem no pouso, até tocar o chão).
        private bool obstacleContact;
        private Vector3 obstacleNormal;
        private bool hitObstacleInAir;

        // No ar, a velocidade que a manete busca = a pedida × isto (o aumento do pulo em movimento; 1 nos outros casos).
        private float airSpeedScale = 1f;

        // Deslocamento no chão: velocidade (m/s, com a rampa de saída) e direção (graus, vira a rotationSpeed). Fora do chão (ar, rolagem,
        // água) seguem a velocidade real, para a volta ao chão continuar dela.
        private float groundSpeed;
        private float moveYaw;

        // Giro parado em 1ª pessoa: velocidade atual (sobe na rampa de saída, junto com a animação de passo para o lado).
        private float idleTurnRate;

        // Deslocamento pedido por uma ação (avanço do uppercut, medido no clipe), aplicado no próximo Move junto com o resto.
        private Vector3 pendingActionMotion;

        /// <summary>
        /// Em primeira pessoa o corpo olha para onde a câmera olha (e o Player anda de frente, de ré e de lado); em terceira o corpo vira
        /// para a direção do movimento. Quem liga é o PlayerCameraController ao trocar de modo.
        /// </summary>
        public bool FaceCamera { get; set; }

        /// <summary>
        /// Primeira pessoa, parado: +1 enquanto o corpo gira para a direita para alcançar a câmera, -1 para a esquerda, 0 se não gira.
        /// O PlayerAnimator usa para dar passos na direção do giro em vez de arrastar os pés.
        /// </summary>
        public int TurnInPlace => turnInPlace;

        /// <summary>Velocidade horizontal desejada neste frame (vetor, m/s, no mundo).</summary>
        public Vector3 HorizontalVelocity => horizontalVelocity;

        /// <summary>Velocidade de andar (m/s).</summary>
        public float WalkSpeed => walkSpeed;

        /// <summary>Velocidade de correr (m/s).</summary>
        public float SprintSpeed => sprintSpeed;

        /// <summary>O corpo está preso a uma ação (atacar, coletar, morrer): não anda e não pula (o ataque ainda gira, ver <see cref="TurnWhileLocked"/>). Quem liga é o PlayerActions.</summary>
        public bool ActionLocked { get; set; }

        /// <summary>
        /// Com <see cref="ActionLocked"/>: o corpo continua sem andar, mas pode virar (a <see cref="actionTurnSpeed"/>). O PlayerActions liga durante
        /// os ataques, para o jogador mudar a direção do golpe; coletar e morrer continuam presos.
        /// </summary>
        public bool TurnWhileLocked { get; set; }

        /// <summary>
        /// Mira assistida do golpe (PlayerActions): com <see cref="ActionLocked"/>, o corpo vira para esta direção a
        /// <paramref name="degreesPerSecond"/>, mesmo nos golpes que não deixam girar. Vale até <see cref="ClearActionFacing"/>.
        /// </summary>
        public void SetActionFacing(Vector3 direction, float degreesPerSecond)
        {
            direction.y = 0f;
            if (direction.sqrMagnitude < 1e-6f) return;

            actionFacing = Quaternion.LookRotation(direction.normalized);
            actionFacingSpeed = Mathf.Max(1f, degreesPerSecond);
            hasActionFacing = true;
        }

        public void ClearActionFacing() => hasActionFacing = false;

        /// <summary>Direção que a manete aponta, no mundo (relativa à câmera, no plano; comprimento = inclinação, 0 a 1).</summary>
        public Vector3 StickDirection => Vector3.ClampMagnitude(ToCameraSpace(input.Move), 1f);

        /// <summary>Câmera que define o que é "frente".</summary>
        public Transform CameraTransform => cameraTransform;

        /// <summary>Sem energia: o pedido de correr é ignorado (quem liga é o PlayerStats).</summary>
        public bool SprintBlocked { get; set; }

        /// <summary>Está correndo de fato neste frame: com a corrida ligada, liberada e em movimento. É o que gasta energia.</summary>
        public bool IsSprintMoving => !rolling && horizontalSpeed > StandingSpeed && input.Sprinting && !SprintBlocked;

        /// <summary>Velocidade (m/s) que a manete pede agora, mesmo com o corpo preso (ação, rolagem): decide para onde a animação vai depois.</summary>
        public float RequestedSpeed => requestedSpeed;

        /// <summary>No ar num pulo que vai terminar rolando (o PlayerAnimator troca a pose da descida pela do Falling To Roll).</summary>
        public bool RollArmed => rollArmed;

        /// <summary>Rolando no chão: o deslocamento vem da animação e o jogador não controla até ficar de pé.</summary>
        public bool IsRolling => rolling;

        /// <summary>Ponto atual (0 a 1) do clipe de rolagem durante a rolagem. É o mesmo usado no deslocamento: pose e movimento andam juntos.</summary>
        public float RollPhase => rollPhase;

        /// <summary>Ritmo atual da rolagem (1 = o do clipe).</summary>
        public float RollPlayback => rollPlayback;

        public float RollImpactPhase => rollImpactPhase;

        public float RollClipLength => rollClipLength;

        /// <summary>Disparado quando a rolagem termina e o jogador volta a controlar.</summary>
        public event System.Action RollEnded;

        /// <summary>Nadando (boiando na superfície ou mergulhado).</summary>
        public bool IsSwimming => swimming;

        /// <summary>Mergulhado: a direção segue a câmera (para cima/baixo também).</summary>
        public bool IsSubmerged => swimming && submerged;

        /// <summary>Velocidade na água (m/s, 3D).</summary>
        public Vector3 SwimVelocity => swimVelocity;

        /// <summary>Velocidade de nado normal (m/s): referência para o ritmo da animação.</summary>
        public float SwimSpeed => swimSpeed;

        /// <summary>Na superfície, com água funda o bastante para mergulhar aqui.</summary>
        public bool CanDive => swimming && !submerged && bedDepth >= diveMinDepth;

        /// <summary>O que o botão de pulo faz agora (a tela troca o nome do botão).</summary>
        public JumpButtonRole JumpRole => !swimming ? JumpButtonRole.Jump : submerged ? JumpButtonRole.Rise : JumpButtonRole.Dive;

        /// <summary>
        /// Se um novo pulo é aceito agora. O PlayerAnimator desliga do início do pulo até o fim da animação de pouso: toques nesse intervalo são
        /// descartados, não guardados para depois.
        /// </summary>
        public bool JumpAllowed { get; set; } = true;

        /// <summary>Disparado quando o jogador pede um pulo PARADO e o corpo começa a agachar (o pulo em si sai depois, em <see cref="Jumped"/>).</summary>
        public event System.Action WindUpStarted;

        /// <summary>Duração (s) da preparação do pulo parado.</summary>
        public float StandingJumpWindUp => standingJumpWindUp;

        /// <summary>Disparado no frame em que o Player sai do chão pulando (o <see cref="PlayerAnimator"/> usa para tocar a animação).</summary>
        public event System.Action Jumped;

        /// <summary>Velocidade horizontal desejada neste frame, em m/s (0 parado, andar/correr conforme o analógico).</summary>
        public float HorizontalSpeed => horizontalSpeed;

        /// <summary>Velocidade vertical inicial do pulo (m/s). O PlayerAnimator mapeia a velocidade vertical atual para a pose do clipe.</summary>
        public float JumpVelocity => activeJumpVelocity;

        /// <summary>Velocidade vertical em m/s (positiva subindo).</summary>
        public float VerticalVelocity => verticalVelocity;

        /// <summary>Pés no chão (resultado do último Move).</summary>
        public bool IsGrounded => controller != null && controller.isGrounded && !steepPerched;

        // Chão firme: o CharacterController tocou algo embaixo e não é só uma parte íngreme de tronco.
        private bool Grounded => controller.isGrounded && !steepPerched;

        private void Start()
        {
            world = FindObjectOfType<WorldGenerator>();
        }

        private void Awake()
        {
            controller = GetComponent<CharacterController>();
            input = GetComponent<PlayerInputReader>();
            ResetJumpPhysics();

            if (cameraTransform == null && Camera.main != null)
            {
                cameraTransform = Camera.main.transform;
            }
        }

        /// <summary>
        /// Pede um pulo que sai no próximo frame, sem a preparação do pulo parado. É o pulo guardado durante um ataque, liberado pelo
        /// PlayerActions quando o golpe chega à recuperação. Vale só para o frame seguinte (nada fica pendurado para depois).
        /// </summary>
        public void RequestJump() => jumpRequested = true;

        /// <summary>
        /// Desloca o corpo no plano (m, no mundo) no próximo Move, junto com a gravidade e o resto: uma ação cuja animação avança o corpo
        /// (o uppercut) leva a cápsula junto, colidindo com o que houver na frente. Nadando é ignorado.
        /// </summary>
        public void AddActionMotion(Vector3 delta)
        {
            pendingActionMotion += new Vector3(delta.x, 0f, delta.z);
        }

        private void Update()
        {
            UpdateWaterState();
            if (swimming)
            {
                pendingActionMotion = Vector3.zero;
                steepPerched = false;
                UpdateSwimming();
                SyncGroundMotion(horizontalVelocity);
                return;
            }

            horizontalVelocity = GetHorizontalVelocity();
            horizontalSpeed = horizontalVelocity.magnitude;
            UpdateVerticalVelocity();

            // Um só Move por frame (o isGrounded do CharacterController vem dele): movimento, gravidade e o avanço da ação juntos. Apoiado
            // só numa parte íngreme de tronco: escorrega para fora dela.
            Vector3 velocity = horizontalVelocity + Vector3.up * verticalVelocity;
            if (steepPerched) velocity += steepSlideDirection * steepSlideOutSpeed;

            firmContact = false;
            steepContact = false;
            steepAway = Vector3.zero;
            obstacleContact = false;
            obstacleNormal = Vector3.zero;
            controller.Move(velocity * Time.deltaTime + pendingActionMotion);
            pendingActionMotion = Vector3.zero;
            UpdateSteepPerch();
            UpdateObstacleHit();

            if (rolling)
            {
                // Rolando dá para virar: a rolagem segue a frente do corpo.
                turningToCamera = false;
                turnInPlace = 0;
                RotateDuringRoll();
            }
            else if (ActionLocked)
            {
                turningToCamera = false;
                turnInPlace = 0;
                if (hasActionFacing) transform.rotation = Quaternion.RotateTowards(transform.rotation, actionFacing, actionFacingSpeed * Time.deltaTime);
                else if (TurnWhileLocked) RotateDuringAction();
            }
            else if (FaceCamera && cameraTransform != null)
            {
                RotateTowardsCamera(horizontalVelocity);
            }
            else
            {
                turningToCamera = false;
                turnInPlace = 0;
                RotateTowards(horizontalVelocity);
            }
        }

        private Vector3 GetHorizontalVelocity()
        {
            Vector2 move = input.Move;
            Vector3 direction = ToCameraSpace(move);

            // ClampMagnitude evita que andar na diagonal seja mais rápido que em linha reta.
            float speed = input.Sprinting && !SprintBlocked ? sprintSpeed : walkSpeed;
            Vector3 desired = Vector3.ClampMagnitude(direction, 1f) * speed;
            requestedSpeed = desired.magnitude;

            // Morrer no meio da rolagem para tudo.
            if (rolling && ActionLocked) rolling = false;

            if (rolling && TryGetRollVelocity(out Vector3 rollVelocity))
            {
                SyncGroundMotion(rollVelocity);
                return rollVelocity;
            }

            // Preso a uma ação ou preparando o pulo parado: o corpo não desliza, mesmo com a manete inclinada.
            if (ActionLocked || windingUp)
            {
                groundSpeed = 0f;
                return Vector3.zero;
            }

            // No chão a velocidade é a da manete, com rampa de saída e direção que vira aos poucos (e vira o embalo se o corpo sair do
            // chão: pulo ou borda).
            if (!airborne && Grounded)
            {
                Vector3 ground = GroundVelocity(desired);
                airVelocity = ground;
                airSpeedScale = 1f;
                return ground;
            }

            // No ar: o embalo continua; a manete só corrige, com aceleração limitada (mirando a velocidade aumentada do pulo em movimento).
            // Soltar a manete não para o corpo. Depois de bater num tronco a manete não age até o pouso: o corpo só cai.
            if (!hitObstacleInAir && move.sqrMagnitude > 0.01f && Time.deltaTime > 0f)
            {
                airVelocity = Vector3.MoveTowards(airVelocity, desired * airSpeedScale, airAcceleration * Time.deltaTime);
            }

            SyncGroundMotion(airVelocity);
            return airVelocity;
        }

        /// <summary>
        /// Deslocamento no chão SINCRONIZADO com a animação:
        /// (1) rampa de saída: de parado, a velocidade sobe até a de andar em <see cref="startRampSeconds"/> (o tempo em que a animação de
        /// andar entra), em vez de sair cheia no 1º frame com os pés ainda na pose parada (o corpo deslizava);
        /// (2) a DIREÇÃO do deslocamento vira a <see cref="rotationSpeed"/>, a mesma do corpo: em 3ª pessoa o corpo anda sempre para onde está
        /// virado (antes a direção mudava na hora e, numa virada, o corpo andava de lado/de ré com a animação de frente); saindo do parado
        /// parte da frente do corpo e curva. Em 1ª pessoa (animação em 8 direções) sai direto na direção pedida.
        /// Parar é na hora (a animação também vai ao idle na hora).
        /// </summary>
        private Vector3 GroundVelocity(Vector3 desired)
        {
            float target = desired.magnitude;
            if (target < 0.001f)
            {
                groundSpeed = 0f;
                return Vector3.zero;
            }

            float dt = Time.deltaTime;
            float targetYaw = Mathf.Atan2(desired.x, desired.z) * Mathf.Rad2Deg;
            if (groundSpeed <= StandingSpeed) moveYaw = FaceCamera ? targetYaw : transform.eulerAngles.y;
            moveYaw = Mathf.MoveTowardsAngle(moveYaw, targetYaw, rotationSpeed * dt);

            float rate = startRampSeconds > 0f ? Mathf.Max(0.1f, walkSpeed) / startRampSeconds : float.PositiveInfinity;
            groundSpeed = target > groundSpeed ? Mathf.MoveTowards(groundSpeed, target, rate * dt) : target;

            float radians = moveYaw * Mathf.Deg2Rad;
            return new Vector3(Mathf.Sin(radians), 0f, Mathf.Cos(radians)) * groundSpeed;
        }

        // Fora do chão (ar, rolagem, água): o deslocamento do chão acompanha a velocidade real, para a volta ao chão partir dela (sem
        // parar e recomeçar a rampa ao pousar ou ao sair da rolagem).
        private void SyncGroundMotion(Vector3 velocity)
        {
            velocity.y = 0f;
            groundSpeed = velocity.magnitude;
            if (groundSpeed > 0.01f) moveYaw = Mathf.Atan2(velocity.x, velocity.z) * Mathf.Rad2Deg;
        }

        // ------------------------------------------------------------------------------------------------- natação

        private float FeetY => transform.position.y + controller.center.y - controller.height * 0.5f;

        // Água sob o Player: nível do lago e profundidade do fundo ali (do relevo, a mesma função que gera o terreno).
        private void UpdateWaterState()
        {
            LakeMap lakes = world != null ? world.Lakes : null;
            Vector3 position = transform.position;
            inWater = lakes != null && lakes.Query(position.x, position.z, out float shore, out waterLevel, out _) && shore < 0f;

            if (!inWater)
            {
                if (swimming) StopSwimming();
                return;
            }

            bedDepth = waterLevel - world.GetHeight(position.x, position.z);
            float feetDepth = waterLevel - FeetY;

            // Raso demais para nadar: dá pé, ou o corpo na altura de boiar encostaria no fundo.
            float exitDepth = Mathf.Max(wadeDepth, floatDepth + 0.1f);

            if (!swimming)
            {
                // Entra andando (o fundo passa da profundidade de nadar) ou caindo/pulando na água funda.
                if (bedDepth >= exitDepth + swimHysteresis && feetDepth >= floatDepth * 0.9f) StartSwimming();
            }
            else if (bedDepth < exitDepth)
            {
                // Chegou ao raso, na superfície ou mergulhado: fica de pé e anda (mergulhado, cai até o fundo). Nunca nada na areia.
                StopSwimming();
            }
        }

        private void StartSwimming()
        {
            swimming = true;
            submerged = false;
            rolling = false;
            rollArmed = false;
            windingUp = false;
            jumpRequested = false;
            turnInPlace = 0;

            // Caindo na água: o mergulho de entrada perde força rápido (a mola da superfície traz de volta).
            swimVelocity = new Vector3(horizontalVelocity.x, Mathf.Max(verticalVelocity * 0.35f, -swimVerticalSpeed * 2f), horizontalVelocity.z);
        }

        private void StopSwimming()
        {
            swimming = false;
            submerged = false;
            airborne = false;
            hitObstacleInAir = false;
            airVelocity = Vector3.zero;
            verticalVelocity = 0f;
            ResetJumpPhysics();
        }

        /// <summary>
        /// Na superfície: anda no plano (como em terra) e uma mola segura os pés a <see cref="floatDepth"/> da superfície; o botão de pulo
        /// mergulha (com água funda). Mergulhado: a direção segue a câmera, inclusive para cima e para baixo; segurar o botão sobe, parado o
        /// corpo sobe devagar; ao chegar à altura de boiar subindo, volta à superfície. Sem gravidade; a água dá inércia (aceleração limitada).
        /// </summary>
        private void UpdateSwimming()
        {
            float dt = Time.deltaTime;
            Vector2 move = ActionLocked ? Vector2.zero : input.Move;
            float speed = input.Sprinting && !SprintBlocked ? swimSprintSpeed : swimSpeed;
            requestedSpeed = Vector3.ClampMagnitude(ToCameraSpace(input.Move), 1f).magnitude * speed;

            bool pressed = !ActionLocked && input.JumpPressed;
            if (!submerged && pressed && CanDive)
            {
                submerged = true;
                diveTimer = diveSeconds;
                swimVelocity.y = -swimVerticalSpeed;
            }

            float surfaceFeet = waterLevel - floatDepth;
            Vector3 target;

            if (submerged)
            {
                target = Vector3.ClampMagnitude(UnderwaterDirection(move), 1f) * speed;
                bool rising = !ActionLocked && input.JumpHeld;
                diveTimer -= dt;

                if (rising) target.y = Mathf.Max(target.y, swimVerticalSpeed);
                else if (diveTimer > 0f) target.y = Mathf.Min(target.y, -swimVerticalSpeed); // impulso do mergulho
                else if (move.sqrMagnitude < 0.01f) target.y = buoyancy;

                // Volta à superfície ao chegar à altura de boiar SUBINDO (velocidade real para cima: no começo do mergulho ela é para baixo,
                // então o mergulho não se desfaz no 1º frame). A 1ª versão exigia ter afundado ~0,7 m antes: apertar "Subir" logo depois de
                // mergulhar invertia o corpo antes disso, o mergulho nunca se desfazia e o corpo subia sem parar acima da água, até sair do
                // lago. Por garantia, pés acima da altura de boiar = nunca "mergulhado".
                bool atSurface = FeetY >= surfaceFeet - 0.05f && swimVelocity.y >= 0f && target.y >= 0f;
                if (atSurface || FeetY > surfaceFeet + 0.25f) submerged = false;
            }
            else
            {
                target = Vector3.ClampMagnitude(ToCameraSpace(move), 1f) * speed;
            }

            if (!submerged)
            {
                // Mola até a altura de boiar (subir de um mergulho ou depois de cair na água).
                target.y = Mathf.Clamp((surfaceFeet - FeetY) * 4f, -swimVerticalSpeed * 2f, swimVerticalSpeed * 1.5f);
            }

            if (dt > 0f) swimVelocity = Vector3.MoveTowards(swimVelocity, target, swimAcceleration * dt);

            controller.Move(swimVelocity * dt);

            horizontalVelocity = new Vector3(swimVelocity.x, 0f, swimVelocity.z);
            horizontalSpeed = submerged ? swimVelocity.magnitude : horizontalVelocity.magnitude;
            verticalVelocity = swimVelocity.y;

            if (ActionLocked)
            {
                turnInPlace = 0;
            }
            else if (FaceCamera && cameraTransform != null)
            {
                RotateTowardsCamera(horizontalVelocity);
                turnInPlace = 0; // nadando não há passos de giro
            }
            else
            {
                RotateTowards(horizontalVelocity);
            }
        }

        // Debaixo d'água: frente = para onde a câmera olha, incluindo cima/baixo (com uma zona morta perto do horizontal).
        private Vector3 UnderwaterDirection(Vector2 move)
        {
            if (cameraTransform == null) return new Vector3(move.x, 0f, move.y);

            Vector3 forward = Vector3.ProjectOnPlane(cameraTransform.forward, Vector3.up).normalized;
            Vector3 right = Vector3.ProjectOnPlane(cameraTransform.right, Vector3.up).normalized;

            float pitch = Mathf.Asin(Mathf.Clamp(cameraTransform.forward.y, -1f, 1f)) * Mathf.Rad2Deg;
            float magnitude = Mathf.Max(0f, Mathf.Abs(pitch) - underwaterPitchDeadZone) * 90f / Mathf.Max(1f, 90f - underwaterPitchDeadZone);
            float angle = Mathf.Sign(pitch) * magnitude * Mathf.Deg2Rad;

            Vector3 swimForward = forward * Mathf.Cos(angle) + Vector3.up * Mathf.Sin(angle);
            return swimForward * move.y + right * move.x;
        }

        // ------------------------------------------------------------------------------------------------- rolagem

        /// <summary>
        /// Avança a rolagem e devolve a velocidade dela. O deslocamento é a diferença da curva de distância medida no clipe entre o ponto
        /// anterior e o atual: o corpo anda exatamente o que a animação mostra. Falso quando a rolagem acabou (o jogador volta a controlar
        /// neste mesmo frame).
        /// </summary>
        private bool TryGetRollVelocity(out Vector3 velocity)
        {
            velocity = Vector3.zero;
            float dt = Time.deltaTime;
            if (dt <= 0f) return true;

            float previous = rollPhase;
            rollPhase = Mathf.Min(1f, rollPhase + dt * rollPlayback / Mathf.Max(0.1f, rollClipLength));

            if (rollPhase >= rollExitPhase)
            {
                rolling = false;
                RollEnded?.Invoke();
                return false;
            }

            float meters;
            if (HasRollMotion)
            {
                meters = rollDistance.Evaluate(rollPhase) - rollDistance.Evaluate(previous);
            }
            else
            {
                // Clipe In Place: o embalo do pouso vai a zero até ficar de pé.
                float progress = Mathf.InverseLerp(rollImpactPhase, rollExitPhase, rollPhase);
                meters = rollLandingSpeed * (1f - progress) * dt;
            }

            // Segue a frente atual do corpo (o jogador pode virar durante a rolagem).
            Vector3 forward = Vector3.ProjectOnPlane(transform.forward, Vector3.up);
            if (forward.sqrMagnitude > 0.0001f) rollDirection = forward.normalized;

            velocity = rollDirection * (Mathf.Max(0f, meters) / dt);
            return true;
        }

        private bool HasRollMotion => rollDistance != null && rollDistance.length >= 2 &&
                                      rollDistance.Evaluate(rollExitPhase) - rollDistance.Evaluate(rollImpactPhase) > 0.3f;

        private bool CanRoll => rollAfterMovingJump && rollClipLength > 0f && !FaceCamera;

        // Rolando: o corpo vira para onde a manete aponta (3ª pessoa; a rolagem não existe em 1ª).
        private void RotateDuringRoll()
        {
            Vector3 direction = ToCameraSpace(input.Move);
            if (direction.sqrMagnitude < 0.01f) return;

            Quaternion target = Quaternion.LookRotation(direction);
            transform.rotation = Quaternion.RotateTowards(transform.rotation, target, rollTurnSpeed * Time.deltaTime);
        }

        private void StartRoll()
        {
            rolling = true;
            rollPhase = rollImpactPhase;
            rollLandingSpeed = horizontalSpeed;
            rollPlayback = Mathf.Clamp(rollLandingSpeed / rollNaturalSpeed, rollPlaybackRange.x, rollPlaybackRange.y);

            Vector3 forward = Vector3.ProjectOnPlane(transform.forward, Vector3.up);
            rollDirection = forward.sqrMagnitude > 0.0001f ? forward.normalized : Vector3.forward;
        }

        /// <summary>
        /// Converte o input (X = lados, Y = frente/trás) para o mundo, usando a direção da câmera.
        /// Achatamos no plano horizontal: olhar para o chão não deve fazer o personagem afundar.
        /// </summary>
        private Vector3 ToCameraSpace(Vector2 move)
        {
            if (cameraTransform == null) return new Vector3(move.x, 0f, move.y);

            Vector3 forward = Vector3.ProjectOnPlane(cameraTransform.forward, Vector3.up).normalized;
            Vector3 right = Vector3.ProjectOnPlane(cameraTransform.right, Vector3.up).normalized;

            return right * move.x + forward * move.y;
        }

        private void UpdateVerticalVelocity()
        {
            // isGrounded reflete o resultado do Move do frame anterior. Apoiado só numa parte íngreme não é chão (não pula, não "gruda").
            bool isGrounded = Grounded;

            if (isGrounded && verticalVelocity < 0f)
            {
                verticalVelocity = groundedStickVelocity;
                ResetJumpPhysics();
                airborne = false;

                // Pousou de um pulo em movimento: rola. Trocou para a 1ª pessoa no ar ou bateu num tronco no salto: pousa normal (o
                // Animator sai da pose no ar para andar/parado, como num pouso comum).
                if (rollArmed)
                {
                    rollArmed = false;
                    if (CanRoll && !ActionLocked && !hitObstacleInAir) StartRoll();
                }

                hitObstacleInAir = false;
            }

            // O pedido de pulo vale só neste frame.
            bool jumpPressed = input.JumpPressed || jumpRequested;
            bool skipWindUp = jumpRequested;
            jumpRequested = false;

            if (windingUp)
            {
                // Preparação do pulo parado: agacha e então sai do chão (cancela se o chão some, por exemplo ao cair de uma borda).
                windUpTimer -= Time.deltaTime;
                if (!isGrounded) windingUp = false;
                else if (windUpTimer <= 0f)
                {
                    windingUp = false;
                    LaunchStanding();
                }
            }
            else if (isGrounded && JumpAllowed && !ActionLocked && !rolling && jumpPressed)
            {
                // Só pula com os pés no chão; a gravidade abaixo se encarrega de trazer de volta.
                if (!skipWindUp && standingJumpWindUp > 0f && horizontalSpeed <= StandingSpeed)
                {
                    windingUp = true;
                    windUpTimer = standingJumpWindUp;
                    WindUpStarted?.Invoke();
                }
                else if (horizontalSpeed > StandingSpeed)
                {
                    // Antes do Launch: quem ouve o Jumped já sabe se este pulo termina rolando.
                    rollArmed = CanRoll && horizontalSpeed >= walkSpeed * rollMinSpeedFraction;
                    Launch(movingJumpHeight, movingJumpGravity);
                }
                else
                {
                    LaunchStanding();
                }
            }

            verticalVelocity += activeGravity * Time.deltaTime;

            // Escorregando de um apoio íngreme a queda não acumula velocidade enquanto o corpo ainda está encostado nele (no CharacterController
            // ela ficaria somando parada e o corpo despencaria de uma vez ao sair).
            if (steepPerched) verticalVelocity = Mathf.Max(verticalVelocity, -steepSlideOutSpeed);
        }

        /// <summary>
        /// Contatos do Move (chamado pelo CharacterController).
        /// (1) Batida em tronco (qualquer altura da cápsula, superfície mais inclinada que o 'Slope Limit', fora o chão firme = terreno e
        /// pedras, marcados com WalkableSurface): soma a normal no plano, para o embalo do salto acabar (<see cref="UpdateObstacleHit"/>).
        /// (2) Calota de BAIXO da cápsula (o que apoia o corpo): apoio firme = superfície dentro do 'Slope Limit' ou chão firme; apoio
        /// íngreme = parte inclinada (ou quina) de um tronco. Direção para sair = do ponto de contato para o eixo da cápsula, no plano.
        /// </summary>
        private void OnControllerColliderHit(ControllerColliderHit hit)
        {
            bool steep = hit.normal.y < Mathf.Cos(controller.slopeLimit * Mathf.Deg2Rad);
            bool firmSurface = steep && hit.collider.TryGetComponent(out WalkableSurface _);

            Vector3 away = new Vector3(transform.position.x - hit.point.x, 0f, transform.position.z - hit.point.z);
            if (away.sqrMagnitude < 0.0001f) away = new Vector3(hit.normal.x, 0f, hit.normal.z);

            if (steep && !firmSurface)
            {
                Vector3 side = new Vector3(hit.normal.x, 0f, hit.normal.z);
                if (side.sqrMagnitude < 0.0001f) side = away;
                if (side.sqrMagnitude > 0.0001f)
                {
                    obstacleContact = true;
                    obstacleNormal += side.normalized;
                }
            }

            float bottomSphereY = transform.position.y + controller.center.y - controller.height * 0.5f + controller.radius;
            if (hit.point.y > bottomSphereY) return;

            if (!steep || firmSurface)
            {
                firmContact = true;
                return;
            }

            steepContact = true;
            if (away.sqrMagnitude > 0.0001f) steepAway += away.normalized;
        }

        /// <summary>
        /// Batida de lado num tronco FORA DO CHÃO (salto, queda de borda, ou apoiado só no íngreme): o embalo acaba, como numa
        /// pessoa que bate numa árvore em pleno salto. O avanço contra o obstáculo zera, o de lado cai a <see cref="obstacleKeepTangent"/>,
        /// sobra um afastamento de <see cref="obstaclePushOff"/> para fora, a subida para (a queda começa na hora) e, até o pouso, a manete
        /// não corrige o ar e o pulo em movimento não rola. Andando no chão contra um tronco nada muda. Repete a cada frame de contato.
        /// </summary>
        private void UpdateObstacleHit()
        {
            if (!obstacleContact || rolling) return;

            // Sem pulo, só vale caindo de verdade (borda, apoio íngreme): andando encostado num tronco o isGrounded pisca por um frame em
            // terreno irregular, e isso não pode cortar o passo.
            if (!airborne && (Grounded || verticalVelocity > groundedStickVelocity - 2f)) return;

            Vector3 normal = obstacleNormal.normalized;
            if (normal.sqrMagnitude < 0.5f) return;

            Vector3 velocity = new Vector3(airVelocity.x, 0f, airVelocity.z);
            float into = Vector3.Dot(velocity, normal);
            if (into < 0f) velocity -= normal * into;

            airVelocity = velocity * obstacleKeepTangent + normal * obstaclePushOff;
            airSpeedScale = 1f;
            airborne = true;
            hitObstacleInAir = true;
            if (verticalVelocity > 0f) verticalVelocity = 0f;
        }

        // Depois do Move: apoiado SÓ em partes íngremes (nenhum apoio firme) = escorrega para fora no próximo frame.
        private void UpdateSteepPerch()
        {
            steepPerched = controller.isGrounded && steepContact && !firmContact && steepAway.sqrMagnitude > 0.0001f;
            if (steepPerched) steepSlideDirection = steepAway.normalized;
        }

        // Pulo parado: também sai do lugar, para a frente do corpo, mais curto que o pulo em movimento.
        private void LaunchStanding()
        {
            Vector3 forward = Vector3.ProjectOnPlane(transform.forward, Vector3.up);
            airVelocity = forward.sqrMagnitude > 0.0001f ? forward.normalized * standingJumpForwardSpeed : Vector3.zero;
            Launch(jumpHeight, gravity);
        }

        private void Launch(float height, float jumpGravity)
        {
            // O embalo do salto: no pulo em movimento, a velocidade de agora × o aumento (vai mais longe); o parado já definiu a dele.
            bool moving = horizontalSpeed > StandingSpeed;
            if (moving) airVelocity = horizontalVelocity * movingJumpSpeedBoost;
            airSpeedScale = moving ? movingJumpSpeedBoost : 1f;
            airborne = true;
            activeGravity = jumpGravity;
            activeJumpVelocity = GetJumpVelocity(height, jumpGravity);
            verticalVelocity = activeJumpVelocity;
            Jumped?.Invoke();
        }

        // No chão e em queda sem pulo (borda) valem a gravidade e o pulo normais.
        private void ResetJumpPhysics()
        {
            activeGravity = gravity;
            activeJumpVelocity = GetJumpVelocity(jumpHeight, gravity);
        }

        /// <summary>
        /// Física: para subir uma altura h com gravidade g, a velocidade inicial é v = √(2·h·|g|).
        /// </summary>
        private static float GetJumpVelocity(float height, float jumpGravity) => Mathf.Sqrt(2f * height * -jumpGravity);

        /// <summary>
        /// Primeira pessoa: o corpo acompanha o giro da câmera (o jogador não gira o pescoço 360°). Andando, alinha rápido; parado, só gira
        /// depois que a câmera passa do limite do pescoço e então alcança a câmera (não há animação de giro no lugar: parado o corpo só
        /// precisa acompanhar de vez em quando).
        /// </summary>
        private void RotateTowardsCamera(Vector3 velocity)
        {
            float cameraYaw = cameraTransform.eulerAngles.y;
            float difference = Mathf.DeltaAngle(transform.eulerAngles.y, cameraYaw);
            float speed;

            if (velocity.sqrMagnitude > 0.0001f)
            {
                turningToCamera = false;
                turnInPlace = 0;
                idleTurnRate = 0f;
                speed = rotationSpeed;
            }
            else
            {
                if (Mathf.Abs(difference) > neckLimit) turningToCamera = true;
                else if (Mathf.Abs(difference) < 2f) turningToCamera = false;

                if (!turningToCamera)
                {
                    turnInPlace = 0;
                    idleTurnRate = 0f;
                    return;
                }

                // O giro começa devagar e chega a idleTurnSpeed na rampa de saída: a animação de passo para o lado entra nesse tempo.
                turnInPlace = difference > 0f ? 1 : -1;
                float rate = startRampSeconds > 0f ? idleTurnSpeed / startRampSeconds : float.PositiveInfinity;
                idleTurnRate = Mathf.MoveTowards(idleTurnRate, idleTurnSpeed, rate * Time.deltaTime);
                speed = idleTurnRate;
            }

            float yaw = Mathf.MoveTowardsAngle(transform.eulerAngles.y, cameraYaw, speed * Time.deltaTime);
            transform.rotation = Quaternion.Euler(0f, yaw, 0f);
        }

        // Ataque: 1ª pessoa = o corpo acompanha a câmera (o golpe vai para onde se olha); 3ª = vira para onde a manete aponta, sem andar.
        // Manete solta em 3ª pessoa: o corpo fica como está.
        private void RotateDuringAction()
        {
            Quaternion target;

            if (FaceCamera && cameraTransform != null)
            {
                target = Quaternion.Euler(0f, cameraTransform.eulerAngles.y, 0f);
            }
            else
            {
                Vector3 direction = ToCameraSpace(input.Move);
                if (direction.sqrMagnitude < 0.01f) return;
                target = Quaternion.LookRotation(direction);
            }

            transform.rotation = Quaternion.RotateTowards(transform.rotation, target, actionTurnSpeed * Time.deltaTime);
        }

        private void RotateTowards(Vector3 horizontalVelocity)
        {
            if (horizontalVelocity.sqrMagnitude < 0.0001f) return;

            Quaternion target = Quaternion.LookRotation(horizontalVelocity);
            transform.rotation = Quaternion.RotateTowards(transform.rotation, target, rotationSpeed * Time.deltaTime);
        }
    }
}
