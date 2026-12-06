using System.Collections.Generic;
using PROCEDURAL_GAME.CameraControl;
using PROCEDURAL_GAME.Player;
using PROCEDURAL_GAME.UI;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace PROCEDURAL_GAME.EditorTools
{
    /// <summary>
    /// Troca a cápsula do Player pelo personagem (modelo Fuse + animações Mixamo, copiados do projeto antigo para
    /// Assets/Project/Characters/Player). Na cena aberta: cria o material (URP Simple Lit com cor e normal), o Animator Controller
    /// (locomoção por velocidade parado -> correndo, pulo e queda), instancia o modelo como filho "Model" do Player, remove a cápsula
    /// visual e liga os scripts <see cref="PlayerAnimator"/> e <see cref="PlayerBodyVisibility"/>.
    /// Pode ser executado de novo: recria o material, o controller e o filho "Model".
    /// </summary>
    public static class PlayerBuilder
    {
        private const string Root = "Assets/Project/Characters/Player";
        private const string ModelPath = Root + "/Model/Player.fbx";
        private const string JumpPath = Root + "/Animations/Jump.fbx";

        // Andar para frente: Mixamo "Walking" (In Place), baixado pelo usuário. O Walk_Forward do pacote Burak não ficou bom e foi dispensado.
        private const string WalkForwardPath = Root + "/Animations/Walking.fbx";

        // Correr para frente: a do projeto antigo (Mixamo "Running"), a pedido do usuário. As outras 7 direções da corrida continuam do pacote Burak.
        private const string RunForwardPath = Root + "/Animations/Running.fbx";

        // Pulo PARADO: clipe que parte de um personagem parado (Mixamo, baixado pelo usuário). Pulando andando/correndo vale o Jump.fbx.
        private const string StandingJumpPath = Root + "/Animations/Jumping_2.fbx";

        // Sequência de ataque: gancho, chute (projeto antigo) e direto. Morte: projeto antigo. Gancho, direto, agachar e levantar: Mixamo, baixados pelo usuário.
        private const string HookPath = Root + "/Animations/Hook.fbx";
        private const string KickPath = Root + "/Animations/Chute.fbx";
        // 3º golpe: Surprise Uppercut (Mixamo, baixado pelo usuário; substituiu o direto, "Cross Punch", que saiu da sequência). Como o gancho,
        // avança o corpo no próprio clipe (deslocamento na pose).
        private const string UppercutPath = Root + "/Animations/Surprise Uppercut.fbx";
        // Pisão (Mixamo "Stomp", baixado pelo usuário): o golpe contra a zumbi caída no chão (mira assistida). Opcional.
        private const string StompPath = Root + "/Animations/Stomp.fbx";

        // Machado (pacote "Pro Melee Axe Pack" do Mixamo, baixado pelo usuário no esqueleto do Player, sem malha): golpes, braço armado
        // (parado/andando/correndo) e guardar, que também serve para sacar tocado de trás para frente (pedido do usuário).
        private const string AxePackFolder = Root + "/Animations/Pro Melee Axe Pack";
        // 2 golpes: Horizontal > Downward. O Backhand saiu a pedido do usuário em 2026-12-01 (era o golpe de cima para baixo, muito
        // expressivo, que não fica bom em 1ª pessoa).
        private static readonly string[] AxeAttackFiles = { "standing melee attack horizontal", "standing melee attack downward" };
        private const string AxeIdleFile = "standing idle";
        private const string AxeWalkFile = "standing walk forward";
        private const string AxeRunFile = "standing run forward";
        private const string AxeHolsterFile = "standing disarm over shoulder";

        // Duração na tela (s) e dano de cada golpe do machado (a zumbi tem 4,5 de vida: os dois golpes, 2 + 3).
        private static readonly float[] AxeTargetSeconds = { 1.1f, 1.4f };
        private static readonly float[] AxeDamage = { 2f, 3f };

        // Posição do machado calibrada pelo usuário no aparelho (2026-12-01): na mão (m na escala 1, eixos do machado; giro em graus) e
        // nas costas (posição nos eixos do corpo, giro nos do machado).
        private static readonly Vector3 AxeGripOffset = new Vector3(-0.04f, 0f, 0.03f);
        private static readonly Vector3 AxeGripEuler = new Vector3(5f, 0f, 0f);
        private static readonly Vector3 AxeHolsterOffset = new Vector3(0.02f, 0.08f, -0.18f);
        private static readonly Vector3 AxeHolsterEuler = new Vector3(0f, -45f, 25f);

        // Sacar/guardar na tela (s).
        private const float HolsterTargetSeconds = 1.2f;

        // Máscaras das camadas do machado: só o braço/mão direitos (segurar andando) e o tronco + braços + cabeça (sacar e guardar andando).
        private const string ArmMaskPath = Root + "/Animations/ArmedArmMask.mask";
        private const string UpperMaskPath = Root + "/Animations/UpperBodyMask.mask";
        private const string DeathPath = Root + "/Animations/Morte.fbx";
        private const string CrouchDownPath = Root + "/Animations/Standing To Crouched.fbx";
        private const string CrouchUpPath = Root + "/Animations/Crouched To Standing.fbx";

        // Reação a golpe recebido: a do projeto antigo (Mixamo, mesmo esqueleto do Player, sem eventos). Opcional: sem ela o golpe só tira vida.
        private const string HurtPath = Root + "/Animations/Acertado.fbx";

        // Duração da reação na tela (s): o clipe tem ~1,4 s, longo demais no meio de uma luta. Acelerada até HurtMaxSpeed; o jogador volta a
        // andar em HurtRecoverFraction dela (o resto do clipe sai em fade para a locomoção). Recuperação mais rápida, pedido do usuário.
        private const float HurtTargetSeconds = 0.6f;
        private const float HurtMaxSpeed = 2.6f;
        private const float HurtRecoverFraction = 0.6f;

        // Fim do pulo em movimento: desce com a pose de queda e rola ao tocar o chão (Mixamo "Falling To Roll", baixado pelo usuário).
        // Baixado SEM "In Place": o avanço da rolagem é medido no clipe e aplicado pelo CharacterController.
        private const string RollPath = Root + "/Animations/Falling To Roll.fbx";

        // Pose no ar entre o pulo e a rolagem (Mixamo "Male Dynamic Pose 1", baixada pelo usuário, escolhida entre duas): do ápice até
        // tocar o chão o corpo fica nela. A rolagem só entra ao tocar o chão, já no ponto do impacto do Falling To Roll.
        private const string FallPosePath = Root + "/Animations/Male Dynamic Pose 1.fbx";

        // Fade do ápice do pulo para a pose no ar (s) e do toque no chão para a rolagem (s).
        private const float RollFallFade = 0.25f;
        private const float RollTouchFade = 0.12f;

        // Fade do golpe para o pulo ou para andar quando a recuperação é cancelada (s).
        private const float AttackCancelFade = 0.2f;

        // Limites de velocidade (m/s de animação) das transições parado <-> locomoção.
        private const float StopSpeed = 0.1f;
        private const float MoveSpeed = 0.15f;

        // Pacote Burak Uzun (Asset Store, humanoide, in place): usado no lugar, sem copiar. Os 3 primeiros idles entram junto com o Idle do Player.
        private const string BurakIdlePath = "Assets/Burak Uzun/BasicCharacterAnimations/Character Animations/Idles/Idle_InPlace.fbx";
        // Só o "Bored" (uma vez só, depois de 4 voltas do idle antigo). Idle_InPlace e Idle_Alt_InPlace ficaram de fora a pedido do usuário.
        private static readonly string[] BurakIdleClips = { "Rig|Bored_InPlace" };

        // Idle ao parar: o antigo (Player.fbx) repete IdleLoops vezes e então toca o Bored uma vez; depois repete. Sem "memória": cada vez que
        // se entra em idle recomeça pelo antigo.
        private const int IdleLoops = 4;
        private const float IdleFade = 0.4f;

        // Andar e correr em 8 direções do mesmo pacote (versões In Place: quem move é o CharacterController, não a animação).
        private const string BurakMovementRoot = "Assets/Burak Uzun/BasicCharacterAnimations/Character Animations/Movement/";
        private const string BurakWalkPath = BurakMovementRoot + "Walk/Walk_InPlace.fbx";
        private const string BurakRunPath = BurakMovementRoot + "Run/Run_InPlace.fbx";

        // Natação do mesmo pacote: boiar (parado, cabeça fora d'água) e nadar para a frente. Também usados debaixo d'água (o corpo inclina).
        private const string BurakSwimPath = BurakMovementRoot + "Swim/Swim_InPlace.fbx";
        private const string SwimIdleClip = "Rig|Swim_Idle_InPlace";
        private const string SwimForwardClip = "Rig|Swim_Forward_InPlace";

        // Natação (escala 1, multiplicada por PlayerScale): velocidades, impulso vertical, flutuação e profundidade mínima para mergulhar.
        private const float BaseSwimSpeed = 1.25f;
        private const float BaseSwimSprintSpeed = 2f;
        private const float BaseSwimVerticalSpeed = 1.25f;
        private const float BaseBuoyancy = 0.25f;
        private const float BaseDiveMinDepth = 2.5f;
        // Água até esta profundidade dá pé (escala 1; 2,2 m na escala 2x, pouco acima da cintura de um corpo de 4 m): anda, não nada.
        private const float BaseWadeDepth = 1.1f;
        // Boiando, o osso da cabeça fica um pouco acima da água (o rosto fora d'água).
        private const float BaseHeadAboveWater = 0.08f;
        // Fade de entrada e saída da natação (s).
        private const float SwimFade = 0.3f;

        // Direção de cada clipe (nome "Rig|<Walk|Run>_<direção>_InPlace") e posição na mistura 2D (x = direita, y = frente).
        private static readonly string[] DirectionNames = { "Forward", "Forward_Right", "Right", "Backward_Right", "Backward", "Backward_Left", "Left", "Forward_Left" };
        private static readonly Vector2[] DirectionPositions =
        {
            new Vector2(0f, 1f), new Vector2(0.7071f, 0.7071f), new Vector2(1f, 0f), new Vector2(0.7071f, -0.7071f),
            new Vector2(0f, -1f), new Vector2(-0.7071f, -0.7071f), new Vector2(-1f, 0f), new Vector2(-0.7071f, 0.7071f)
        };
        private const string DiffusePath = Root + "/Textures/Player_Diffuse.png";
        private const string NormalPath = Root + "/Textures/Player_Normal.png";
        private const string MaterialPath = Root + "/Materials/Player.mat";
        private const string ControllerPath = Root + "/Animations/PlayerAnimator.controller";
        private const string ModelChildName = "Model";
        private const string UndoName = "Setup Player Model";

        // Escala do personagem em relação ao tamanho original (cápsula de 2 m / modelo Fuse ≈ 1,8 m). Valor ÚNICO: muda o modelo,
        // o CharacterController e as distâncias da câmera juntos. Os valores base abaixo são absolutos (rodar o menu de novo não acumula).
        private const float PlayerScale = 2f;
        private const float BaseControllerHeight = 2f;
        // Cápsula esbelta (era 0,5, larga demais para um corpo humano): raio ≈ meia largura dos ombros + folga.
        private const float BaseControllerRadius = 0.3f;
        // Degrau que o corpo sobe andando (0,9 m na escala 2x; era 0,3 = 0,6 m): pedras baixas se passam por cima, sem pular.
        private const float BaseStepOffset = 0.45f;
        // Rampa máxima que se sobe andando (graus; o padrão do CharacterController é 45): com folga, lados de pedra de ~45° se sobem.
        private const float WalkableSlopeLimit = 50f;
        private const float BaseSkinWidth = 0.03f;
        private const float BaseEyeHeight = 0.6f;
        private const float BasePivotHeight = 1.2f;
        // 6 m e 0,35 m na escala 2x: a 8 m e 0,5 m, na floresta, quase sempre havia um tronco na frente.
        private const float BaseThirdPersonDistance = 3.5f;
        private const float BaseCameraCollisionRadius = 0.175f;
        // Limite de olhar para baixo em 1ª pessoa com corpo visível (graus). Era 60; o usuário pediu 5° a menos.
        private const float FirstPersonMaxPitch = 55f;

        // Avanço extra da câmera em 1ª pessoa com corpo visível, além dos olhos do modelo (escala 1; os olhos são medidos no osso da cabeça).
        private const float BaseFirstPersonForwardOffset = 0.05f;

        // Movimento (valores do jogo em escala 1, multiplicados por PlayerScale: mesma sensação de pulo e de queda do corpo menor).
        // Pulos 20% mais altos (pedido do usuário em 2026-11-17): parado 1,5 -> 1,8; em movimento 1,1 -> 1,32 (escala 1).
        private const float BaseJumpHeight = 1.8f;
        private const float BaseGravity = -20f;
        private const float BaseGroundedStick = -2f;

        // Pulo em movimento (escala 1): 2,64 m e -22 m/s² na escala 2x. Sai do chão a ~10,8 m/s e sobe em ~0,49 s (~0,98 s no ar).
        private const float BaseMovingJumpHeight = 1.32f;
        private const float BaseMovingJumpGravity = -11f;

        // No ar (escala 1): a manete muda a velocidade com esta aceleração (m/s²); sem manete o embalo continua. Pulo PARADO: velocidade
        // para a frente do corpo (m/s), menor que a de andar, para o salto parado também sair do lugar.
        private const float BaseAirAcceleration = 4f;
        private const float BaseStandingJumpForward = 1.5f;

        // Pulo em movimento vai mais longe (pedido do usuário): o embalo da decolagem é multiplicado por isto (e a correção da manete no ar
        // mira a mesma velocidade aumentada, senão o embalo extra sumia no ar). Com o pulo 20% mais alto (~10% mais tempo no ar), correndo
        // a 8,5 m/s o salto vai a ~10 m (era ~8,9 m a 10 m/s) e andando a ~6,5 m (era ~4,9 m).
        private const float MovingJumpSpeedBoost = 1.2f;

        // Fade da corrida para a pose do pulo (s). Com 0,05 s a pose trocava de uma vez.
        private const float MovingJumpEntryFade = 0.2f;

        // Tempo máximo (s) de agachar antes de um pulo parado sair do chão (mais que isso o toque parece atrasado).
        private const float StandingJumpMaxWindUp = 1f;

        // Duração de cada golpe na tela (s): a animação é acelerada ou freada para caber aqui, sem passar destes limites de velocidade.
        private const float HookTargetSeconds = 1.5f;
        private const float KickTargetSeconds = 1.1f;
        // Uppercut 25% mais lento (pedido do usuário): o clipe tem 3,5 s e tocava a x2 (1,75 s); agora x1,5 (2,33 s).
        private const float UppercutTargetSeconds = 2.33f;
        // Pisão: rápido e pesado (o pé desce de uma vez); a velocidade do estado sai do clipe, nos mesmos limites dos outros golpes.
        private const float StompTargetSeconds = 1.3f;
        private const float MinAttackSpeed = 0.75f;
        private const float MaxAttackSpeed = 2f;

        // Fade entre um golpe e o seguinte (s). Igual ao AttackChainFade do PlayerActions.
        private const float AttackChainFade = 0.15f;

        // Fade de entrada do pulo parado (s): a preparação começa suave a partir do idle.
        private const float StandingJumpEntryFade = 0.15f;

        // Fade do pouso (s), do ar para idle/andar/correr. Começa no instante do toque, então não é atraso: é o tempo da mistura das poses.
        // 0,08 s parecia teleporte. Se mudar, ajuste também landingGaitRamp no PlayerAnimator.
        private const float LandingFade = 0.25f;

        // Velocidades aprovadas pelo usuário em teste no aparelho (m/s). Só mudam aqui se o ritmo dos passos ficar fora de
        // [MinCadence, MaxCadence] em relação à velocidade natural do clipe (medida em MeasureBodyVelocities): aí são trazidas para dentro
        // do limite, para os pés não deslizarem.
        // Andar: 4,5 m/s (2026-12-06, pedido do usuário: 50% mais rápido que os 3 m/s da rodada anterior, com a animação mais rápida para
        // não parecer arrastar). O ritmo dos passos é velocidade ÷ natural do clipe (~1,45 com a natural medida de ~3,1 m/s): os pés
        // acompanham o chão. Até 2026-12-06 era 5,5 aprovado, que o limite de ritmo 1,35 trazia para 4 m/s.
        private const float TunedWalkSpeed = 4.5f;
        // Ritmo máximo dos passos do ANDAR em relação ao natural (o da corrida continua MaxCadence). O PlayerAnimator limita a 1,5.
        private const float MaxWalkCadence = 1.5f;
        // Corrida 15% mais lenta (pedido do usuário em 2026-11-17): era 10 m/s. A zumbi tem teto de corrida abaixo disto (Zombie.maxRunSpeed).
        private const float TunedSprintSpeed = 8.5f;
        private const float MinCadence = 0.75f;
        private const float MaxCadence = 1.35f;
        private const float FallbackWalkNaturalSpeed = 1.5f;
        private const float FallbackRunNaturalSpeed = 4.5f;

        [MenuItem("PROCEDURAL_GAME/Player/Setup Player Model")]
        public static void Build()
        {
            PlayerMovement movement = Object.FindObjectOfType<PlayerMovement>();
            if (movement == null)
            {
                Debug.LogError("Nenhum Player (PlayerMovement) na cena aberta. Abra Assets/Scenes/GameWorld.unity.");
                return;
            }

            GameObject modelAsset = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath);
            if (modelAsset == null)
            {
                Debug.LogError($"Modelo '{ModelPath}' não encontrado.");
                return;
            }

            Material material = EnsureMaterial();
            if (material == null) return;

            // Andar e correr em 8 direções (pacote Burak Uzun) e a velocidade natural de cada um (m/s medidos nos pés do clipe, na escala do Player).
            AnimationClip[] walkClips = CollectDirectionalClips(BurakWalkPath, "Walk");
            AnimationClip[] runClips = CollectDirectionalClips(BurakRunPath, "Run");
            if (walkClips == null || runClips == null) return;

            AnimationClip walkForward = EnsureMixamoClip(WalkForwardPath, true);
            AnimationClip runForward = EnsureMixamoClip(RunForwardPath, true);
            if (walkForward == null || runForward == null) return;
            walkClips[0] = walkForward; // posição 0 = Forward
            runClips[0] = runForward;

            float walkNatural = MeasureLocomotion(modelAsset, walkClips, "andar", FallbackWalkNaturalSpeed, out float[] walkScales) * PlayerScale;
            float runNatural = MeasureLocomotion(modelAsset, runClips, "correr", FallbackRunNaturalSpeed, out float[] runScales) * PlayerScale;
            float walkSpeed = RoundToHalf(Mathf.Clamp(TunedWalkSpeed, walkNatural * MinCadence, walkNatural * MaxWalkCadence));
            float sprintSpeed = RoundToHalf(Mathf.Clamp(TunedSprintSpeed, runNatural * MinCadence, runNatural * MaxCadence));

            // Idles que se alternam parado: o do Player (índice 0, também usado na mistura parado -> correndo) + os do pacote Burak Uzun.
            List<AnimationClip> idles = CollectIdleClips();
            if (idles == null) return;

            // Pontos do clipe de pulo (pés saem do chão / ponto mais alto / pés voltam a tocar), medidos nos pés: o PlayerAnimator mapeia a
            // velocidade vertical para eles.
            JumpPhases jumpPhases = MeasureJumpPhases(modelAsset, FindClip(JumpPath));

            // Pulo parado (opcional: sem o arquivo, o pulo parado usa o clipe do pulo andando).
            AnimationClip standingJump = EnsureMixamoClip(StandingJumpPath, false);
            JumpPhases standingPhases = standingJump != null ? MeasureJumpPhases(modelAsset, standingJump) : default;
            if (standingJump == null) Debug.LogWarning("Pulo parado (Jumping_2.fbx) indisponível: o pulo parado usará o clipe do pulo andando.");

            // Preparação do pulo parado = o tempo real do agachar do clipe (até os pés saírem do chão): o corpo só sai do chão quando ela termina.
            float standingWindUp = 0f;
            if (standingJump != null)
            {
                float crouchTime = standingPhases.leave * standingPhases.clipLength;
                standingWindUp = crouchTime < 0.05f ? 0f : Mathf.Min(StandingJumpMaxWindUp, crouchTime);
                Debug.Log($"Pulo parado: {standingWindUp:0.00} s de preparação antes de sair do chão.");
            }

            ActionClips actionClips = new ActionClips
            {
                // O gancho avança e recua no próprio clipe: esse deslocamento precisa ficar na pose.
                hook = EnsureMixamoClip(HookPath, false, true),
                kick = EnsureMixamoClip(KickPath, false),
                // Uppercut: o avanço do clipe NÃO fica na pose (na pose o corpo avançava e, no fim do clipe, voltava de uma vez para a cápsula:
                // o "teleporte" que o usuário viu). Vira root motion (descartado pelo Animator) e o PlayerActions move a CÁPSULA pela curva
                // medida no clipe, no ponto em que a animação está: o Player termina onde o golpe termina. Avatar próprio do arquivo.
                uppercut = EnsureMixamoClip(UppercutPath, false, false, ownAvatar: true),
                death = EnsureMixamoClip(DeathPath, false),
                crouchDown = EnsureMixamoClip(CrouchDownPath, false),
                crouchUp = EnsureMixamoClip(CrouchUpPath, false),
                hurt = AssetImporter.GetAtPath(HurtPath) != null ? EnsureMixamoClip(HurtPath, false, false, ownAvatar: true) : null,
                // Pisão: como o uppercut, o avanço do clipe vira a curva que move a cápsula (Avatar próprio do arquivo).
                stomp = AssetImporter.GetAtPath(StompPath) != null ? EnsureMixamoClip(StompPath, false, false, ownAvatar: true) : null
            };
            if (actionClips.stomp == null) Debug.LogWarning($"'{StompPath}' não encontrado: contra a zumbi caída o golpe é a sequência normal.");
            LoadAxeClips(ref actionClips);
            if (actionClips.hurt == null) Debug.LogWarning($"'{HurtPath}' não encontrado: golpes recebidos só tiram vida, sem reação.");
            if (actionClips.hook == null || actionClips.kick == null || actionClips.uppercut == null || actionClips.death == null || actionClips.crouchDown == null || actionClips.crouchUp == null) return;

            // Fases de cada golpe: o fim do movimento rápido da mão/pé é onde começa a recuperação (cancelável).
            // O membro mais rápido (mão ou pé) é o que golpeia: é ele que acerta os inimigos (PlayerActions).
            Vector2 hookWindow = MeasureStrikeWindow(modelAsset, actionClips.hook, "gancho", new Vector2(0.3f, 0.5f), HumanBodyBones.RightHand, out HumanBodyBones hookLimb);
            Vector2 kickWindow = MeasureStrikeWindow(modelAsset, actionClips.kick, "chute", new Vector2(0.386f, 0.499f), HumanBodyBones.RightFoot, out HumanBodyBones kickLimb);
            Vector2 uppercutWindow = MeasureStrikeWindow(modelAsset, actionClips.uppercut, "uppercut", new Vector2(0.3f, 0.5f), HumanBodyBones.RightHand, out HumanBodyBones uppercutLimb);
            Debug.Log("Chute no projeto antigo (evento de acerto): 0,39 a 0,50 do clipe. Compare com a medição acima.");

            // Deslocamento do uppercut ao longo do clipe (a cápsula do Player acompanha).
            MeasureActionTravel(modelAsset, actionClips.uppercut, "uppercut", out AnimationCurve uppercutTravelX, out AnimationCurve uppercutTravelZ);

            // Pisão: janela do pé que desce (só os pés contam) e o avanço do clipe.
            Vector2 stompWindow = new Vector2(0.35f, 0.55f);
            HumanBodyBones stompLimb = HumanBodyBones.RightFoot;
            AnimationCurve stompTravelX = new AnimationCurve();
            AnimationCurve stompTravelZ = new AnimationCurve();
            if (actionClips.stomp != null)
            {
                stompWindow = MeasureStrikeWindow(modelAsset, actionClips.stomp, "pisão", stompWindow, HumanBodyBones.RightFoot, out stompLimb, feetOnly: true);
                MeasureActionTravel(modelAsset, actionClips.stomp, "pisão", out stompTravelX, out stompTravelZ);
            }

            // Alcance de cada golpe (onde o membro está no impacto, em relação ao Player no começo do golpe): a mira assistida chega o corpo
            // para esse ponto cair no alvo. Socos/chute: no meio do impacto; pisão: no fim dele (o pé já pousou).
            Vector2 hookReach = MeasureStrikeReach(modelAsset, actionClips.hook, "gancho", hookLimb, (hookWindow.x + hookWindow.y) * 0.5f, null, null, new Vector2(0.3f, 1.3f));
            Vector2 kickReach = MeasureStrikeReach(modelAsset, actionClips.kick, "chute", kickLimb, (kickWindow.x + kickWindow.y) * 0.5f, null, null, new Vector2(0.1f, 1.7f));
            Vector2 uppercutReach = MeasureStrikeReach(modelAsset, actionClips.uppercut, "uppercut", uppercutLimb, (uppercutWindow.x + uppercutWindow.y) * 0.5f, uppercutTravelX, uppercutTravelZ, new Vector2(0.2f, 1.4f));
            // Machado: janela, avanço e alcance da mão em cada golpe; e o ponto em que a mão deixa (ou pega) o machado nas costas.
            PlayerActions.MeleeAttack[] axeAttacks = actionClips.axe != null ? MeasureAxeAttacks(modelAsset, actionClips.axe) : null;
            HolsterData holster = actionClips.axeHolster != null ? MeasureHolster(modelAsset, actionClips.axeHolster) : default;

            Vector2 stompReach = actionClips.stomp != null
                ? MeasureStrikeReach(modelAsset, actionClips.stomp, "pisão", stompLimb, stompWindow.y, stompTravelX, stompTravelZ, new Vector2(0.25f, 0.8f))
                : new Vector2(0.25f, 0.8f);

            // Rolagem do pulo em movimento (opcional: sem o arquivo, o pulo em movimento pousa normal).
            // Natação (opcional: sem os clipes, o Player anda no fundo do lago como antes).
            AnimationClip swimIdle = FindClipByName(BurakSwimPath, SwimIdleClip);
            AnimationClip swimForward = FindClipByName(BurakSwimPath, SwimForwardClip);
            bool canSwim = swimIdle != null && swimForward != null;
            if (!canSwim) Debug.LogWarning($"Clipes de natação não encontrados em '{BurakSwimPath}': o Player não vai nadar.");
            SwimPose swimIdlePose = canSwim ? MeasureSwimPose(modelAsset, swimIdle, "boiar") : default;
            SwimPose swimForwardPose = canSwim ? MeasureSwimPose(modelAsset, swimForward, "nadar") : default;

            AnimationClip rollClip = AssetImporter.GetAtPath(RollPath) != null ? EnsureMixamoClip(RollPath, false) : null;
            RollData roll = rollClip != null ? MeasureRoll(modelAsset, rollClip) : default;
            if (rollClip == null) Debug.LogWarning($"'{RollPath}' não encontrado: o pulo em movimento pousa sem rolar.");

            // Pose no ar do pulo com rolagem (opcional: sem ela, a descida segue no clipe de pulo e a rolagem entra ao tocar o chão).
            AnimationClip fallPose = rollClip != null && AssetImporter.GetAtPath(FallPosePath) != null ? EnsureMixamoClip(FallPosePath, false) : null;
            if (rollClip != null && fallPose == null) Debug.LogWarning("Pose no ar (Male Dynamic Pose 1) não encontrada: a descida do pulo com rolagem usa o clipe de pulo.");

            // A pose sobe/desce o que for preciso para o quadril ficar na altura do quadril no ápice do pulo: a troca de pose no ápice não
            // move o corpo na vertical.
            float fallPoseLift = 0f;
            if (fallPose != null)
            {
                float apexHips = MeasureHips(modelAsset, FindClip(JumpPath), jumpPhases.apex);
                fallPoseLift = (apexHips - MeasureHips(modelAsset, fallPose, 0f)) * PlayerScale;
                Debug.Log($"Pose no ar: ajuste de altura {fallPoseLift:0.00} m para o quadril ficar no do ápice do pulo.");
            }

            AnimatorController controller = EnsureController(walkSpeed, sprintSpeed, idles, walkClips, runClips, walkScales, runScales, jumpPhases, standingJump, standingPhases, actionClips, rollClip,
                fallPose, canSwim ? swimIdle : null, canSwim ? swimForward : null);
            if (controller == null) return;

            Transform player = movement.transform;
            RemoveCapsuleVisual(player);

            Transform old = player.Find(ModelChildName);
            if (old != null) Undo.DestroyObjectImmediate(old.gameObject);

            GameObject model = (GameObject)PrefabUtility.InstantiatePrefab(modelAsset, player);
            Undo.RegisterCreatedObjectUndo(model, UndoName);
            model.name = ModelChildName;

            // Os pés do modelo ficam na base da cápsula do CharacterController (a origem do Mixamo é nos pés).
            CharacterController body = player.GetComponent<CharacterController>();
            ApplyScale(player, body);
            float feet = body != null ? body.center.y - body.height * 0.5f : -BaseControllerHeight * 0.5f * PlayerScale;
            model.transform.localPosition = new Vector3(0f, feet, 0f);
            model.transform.localRotation = Quaternion.identity;
            model.transform.localScale = Vector3.one * PlayerScale;

            Animator animator = model.GetComponent<Animator>();
            if (animator == null) animator = model.AddComponent<Animator>();
            if (animator.avatar == null) animator.avatar = LoadAvatar(ModelPath);
            animator.runtimeAnimatorController = controller;
            animator.applyRootMotion = false;

            ConfigureRenderers(model, material);

            // Fica no objeto do Animator: o callback OnAnimatorIK só chega a ele.
            GetOrAdd<PlayerFootIK>(model.transform);
            // Mão até o objeto ao pegar do chão (IK na camada 0, só no agachar).
            GetOrAdd<PlayerHandReachIK>(model.transform);

            ApplyMovement(movement, walkSpeed, sprintSpeed, standingWindUp);
            ApplyRoll(movement, rollClip, roll);
            if (canSwim) ApplySwim(movement, swimIdlePose);

            PlayerAnimator playerAnimator = GetOrAdd<PlayerAnimator>(player);
            SerializedObject animatorSo = new SerializedObject(playerAnimator);
            animatorSo.FindProperty("animator").objectReferenceValue = animator;
            animatorSo.FindProperty("minCadence").floatValue = 0.45f;
            // O andar usa ritmo até MaxWalkCadence (a cena tinha 1,35: acima disso os pés deslizariam).
            animatorSo.FindProperty("maxCadence").floatValue = Mathf.Max(MaxWalkCadence, 1.35f);
            animatorSo.FindProperty("jumpLeavePhase").floatValue = jumpPhases.leave;
            animatorSo.FindProperty("jumpApexPhase").floatValue = jumpPhases.apex;
            animatorSo.FindProperty("jumpLandPhase").floatValue = jumpPhases.land;
            animatorSo.FindProperty("jumpClipLength").floatValue = jumpPhases.clipLength;
            animatorSo.FindProperty("standingClipLength").floatValue = standingJump != null ? standingPhases.clipLength : 0f;
            if (standingJump != null)
            {
                animatorSo.FindProperty("standingLeavePhase").floatValue = standingPhases.leave;
                animatorSo.FindProperty("standingApexPhase").floatValue = standingPhases.apex;
                animatorSo.FindProperty("standingLandPhase").floatValue = standingPhases.land;
            }
            animatorSo.FindProperty("walkNaturalSpeed").floatValue = walkNatural;
            animatorSo.FindProperty("runNaturalSpeed").floatValue = runNatural;
            animatorSo.FindProperty("fallPoseLift").floatValue = fallPoseLift;
            if (canSwim)
            {
                // A pose de nadar sobe o que falta para a cabeça ficar na mesma altura da de boiar (na superfície).
                animatorSo.FindProperty("swimForwardLift").floatValue = (swimIdlePose.head - swimForwardPose.head) * PlayerScale;
                animatorSo.FindProperty("swimIdlePivot").floatValue = swimIdlePose.hips * PlayerScale;
                animatorSo.FindProperty("swimForwardPivot").floatValue = swimForwardPose.hips * PlayerScale;
            }
            animatorSo.ApplyModifiedPropertiesWithoutUndo();

            // Sobrevivência: vida, energia, sede e fome (a tela é montada por código pelo SurvivalHud).
            GetOrAdd<PlayerStats>(player);

            PlayerActions playerActions = GetOrAdd<PlayerActions>(player);
            SerializedObject actionsSo = new SerializedObject(playerActions);
            actionsSo.FindProperty("animator").objectReferenceValue = animator;
            actionsSo.FindProperty("hookSeconds").floatValue = actionClips.hook.length / AttackSpeed(actionClips.hook, HookTargetSeconds);
            actionsSo.FindProperty("kickSeconds").floatValue = actionClips.kick.length / AttackSpeed(actionClips.kick, KickTargetSeconds);
            actionsSo.FindProperty("uppercutSeconds").floatValue = actionClips.uppercut.length / AttackSpeed(actionClips.uppercut, UppercutTargetSeconds);
            actionsSo.FindProperty("deathSeconds").floatValue = actionClips.death.length;
            actionsSo.FindProperty("crouchDownSeconds").floatValue = actionClips.crouchDown.length;
            // Onde cada mão fica no ponto mais baixo do agachar: o corpo se posiciona para ela cair no objeto (pegar do chão).
            actionsSo.FindProperty("pickupHandReachRight").vector2Value = MeasureStrikeReach(modelAsset, actionClips.crouchDown, "agachar (mão direita)",
                HumanBodyBones.RightHand, 1f, null, null, new Vector2(0.25f, 0.55f));
            actionsSo.FindProperty("pickupHandReachLeft").vector2Value = MeasureStrikeReach(modelAsset, actionClips.crouchDown, "agachar (mão esquerda)",
                HumanBodyBones.LeftHand, 1f, null, null, new Vector2(-0.25f, 0.55f));
            actionsSo.FindProperty("crouchUpSeconds").floatValue = actionClips.crouchUp.length;
            actionsSo.FindProperty("hookHitWindow").vector2Value = hookWindow;
            actionsSo.FindProperty("kickHitWindow").vector2Value = kickWindow;
            actionsSo.FindProperty("uppercutHitWindow").vector2Value = uppercutWindow;
            actionsSo.FindProperty("hookLimb").intValue = (int)hookLimb;
            actionsSo.FindProperty("kickLimb").intValue = (int)kickLimb;
            actionsSo.FindProperty("uppercutLimb").intValue = (int)uppercutLimb;
            actionsSo.FindProperty("uppercutTravelX").animationCurveValue = uppercutTravelX;
            actionsSo.FindProperty("uppercutTravelZ").animationCurveValue = uppercutTravelZ;
            actionsSo.FindProperty("stompSeconds").floatValue = actionClips.stomp != null ? actionClips.stomp.length / AttackSpeed(actionClips.stomp, StompTargetSeconds) : 0f;
            actionsSo.FindProperty("stompHitWindow").vector2Value = stompWindow;
            actionsSo.FindProperty("stompLimb").intValue = (int)stompLimb;
            actionsSo.FindProperty("stompTravelX").animationCurveValue = stompTravelX;
            actionsSo.FindProperty("stompTravelZ").animationCurveValue = stompTravelZ;
            actionsSo.FindProperty("hookReach").vector2Value = hookReach;
            actionsSo.FindProperty("kickReach").vector2Value = kickReach;
            actionsSo.FindProperty("uppercutReach").vector2Value = uppercutReach;
            actionsSo.FindProperty("stompReach").vector2Value = stompReach;
            if (axeAttacks != null)
            {
                SerializedProperty list = actionsSo.FindProperty("axeAttacks");
                list.arraySize = axeAttacks.Length;
                for (int i = 0; i < axeAttacks.Length; i++)
                {
                    SerializedProperty item = list.GetArrayElementAtIndex(i);
                    item.FindPropertyRelative("seconds").floatValue = axeAttacks[i].seconds;
                    item.FindPropertyRelative("hitWindow").vector2Value = axeAttacks[i].hitWindow;
                    item.FindPropertyRelative("damage").floatValue = axeAttacks[i].damage;
                    item.FindPropertyRelative("reach").vector2Value = axeAttacks[i].reach;
                    item.FindPropertyRelative("travelX").animationCurveValue = axeAttacks[i].travelX;
                    item.FindPropertyRelative("travelZ").animationCurveValue = axeAttacks[i].travelZ;
                }
            }
            actionsSo.FindProperty("hurtSeconds").floatValue = actionClips.hurt != null ? actionClips.hurt.length / HurtSpeed(actionClips.hurt) : 0f;
            actionsSo.FindProperty("hurtRecoverFraction").floatValue = HurtRecoverFraction;
            actionsSo.ApplyModifiedPropertiesWithoutUndo();

            GetOrAdd<SurvivalHud>(player);

            // Machado: prefab, sacar/guardar medidos no clipe.
            ApplyWeapon(player, animator, actionClips, holster);

            PlayerBodyVisibility visibility = GetOrAdd<PlayerBodyVisibility>(player);
            SerializedObject visibilitySo = new SerializedObject(visibility);
            visibilitySo.FindProperty("animator").objectReferenceValue = animator;
            visibilitySo.ApplyModifiedPropertiesWithoutUndo();

            // Capacete com lanterna (se os pacotes estiverem no projeto).
            HeadLampBuilder.Build();

            EditorSceneManager.MarkSceneDirty(player.gameObject.scene);
            Selection.activeGameObject = player.gameObject;
            Debug.Log($"Personagem do Player criado (escala {PlayerScale}x; andar {walkSpeed} m/s, correr {sprintSpeed} m/s). Salve a cena (Ctrl+S) e dê Play.");
        }

        // ---------------------------------------------------------------------------------------------------------------

        // O Player fica com escala 1 (o CharacterController e a câmera trabalham em metros do mundo e não escalam bem com o transform);
        // quem cresce é o filho "Model", a cápsula do CharacterController e as distâncias da câmera.
        private static void ApplyScale(Transform player, CharacterController body)
        {
            player.localScale = Vector3.one;

            if (body != null)
            {
                Undo.RecordObject(body, UndoName);
                body.height = BaseControllerHeight * PlayerScale;
                body.radius = BaseControllerRadius * PlayerScale;
                body.stepOffset = BaseStepOffset * PlayerScale;
                body.slopeLimit = WalkableSlopeLimit;
                body.skinWidth = BaseSkinWidth * PlayerScale;
                body.center = Vector3.zero;
                EditorUtility.SetDirty(body);
            }

            PlayerCameraController cameraController = Object.FindObjectOfType<PlayerCameraController>();
            if (cameraController == null)
            {
                Debug.LogWarning("PlayerCameraController não encontrado na cena: ajuste altura dos olhos e distância da câmera à mão.");
                return;
            }

            SerializedObject cameraSo = new SerializedObject(cameraController);
            cameraSo.FindProperty("eyeHeight").floatValue = BaseEyeHeight * PlayerScale;
            cameraSo.FindProperty("pivotHeight").floatValue = BasePivotHeight * PlayerScale;
            cameraSo.FindProperty("thirdPersonDistance").floatValue = BaseThirdPersonDistance * PlayerScale;
            cameraSo.FindProperty("collisionRadius").floatValue = BaseCameraCollisionRadius * PlayerScale;
            cameraSo.FindProperty("firstPersonForwardOffset").floatValue = BaseFirstPersonForwardOffset * PlayerScale;
            cameraSo.FindProperty("firstPersonMaxPitch").floatValue = FirstPersonMaxPitch;
            cameraSo.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(cameraController);
        }

        // timeScales: cada clipe anda numa velocidade natural um pouco diferente (o frente do andar vem de outra fonte); a escala de tempo de
        // cada filho iguala o passo dele ao do clipe "frente" para a mistura entre direções não deslizar mais numa que na outra.
        private static void AddDirectionalTree(BlendTree parent, string name, float threshold, AnimationClip[] clips, float[] timeScales)
        {
            BlendTree tree = parent.CreateBlendTreeChild(threshold);
            tree.name = name;
            tree.blendType = BlendTreeType.FreeformDirectional2D;
            tree.blendParameter = "MoveX";
            tree.blendParameterY = "MoveY";
            tree.useAutomaticThresholds = false;

            for (int i = 0; i < clips.Length; i++) tree.AddChild(clips[i], DirectionPositions[i]);

            ChildMotion[] children = tree.children;
            for (int i = 0; i < children.Length && i < timeScales.Length; i++) children[i].timeScale = timeScales[i];
            tree.children = children;
        }

        /// <summary>
        /// Prepara um clipe do Mixamo (Animations/Walking.fbx ou Running.fbx): Humanoid com o Avatar do Player, em loop (ou não, conforme o clipe), sem root motion
        /// empurrando o Player. Só reimporta se ainda não estiver assim. Devolve o clipe (null com erro no Console se não achar o arquivo).
        /// </summary>
        // bakeRootXZ: o deslocamento horizontal do clipe fica na pose (o corpo avança e recua, a cápsula do Player não sai do lugar). Sem isso ele
        // vira root motion, que o jogo não aplica, e simplesmente some.
        // ownAvatar: o arquivo cria o PRÓPRIO Avatar (o Humanoid converte para o esqueleto do Player). Para clipes cuja pose de referência do
        // esqueleto não bate com a do Player.fbx: copiar o Avatar dele dava "rig import warnings" (caso do Acertado.fbx do projeto antigo).
        private static AnimationClip EnsureMixamoClip(string path, bool loop, bool bakeRootXZ = false, bool ownAvatar = false)
        {
            ModelImporter importer = AssetImporter.GetAtPath(path) as ModelImporter;
            if (importer == null)
            {
                Debug.LogError($"'{path}' não encontrado. Baixe a animação (In Place, FBX for Unity) do Mixamo e salve nessa pasta.");
                return null;
            }

            Avatar avatar = LoadAvatar(ModelPath);
            if (avatar == null)
            {
                Debug.LogError($"Avatar do Player não encontrado em '{ModelPath}'. Espere a importação terminar e rode de novo.");
                return null;
            }

            bool avatarOk = importer.animationType == ModelImporterAnimationType.Human && (ownAvatar
                ? importer.avatarSetup == ModelImporterAvatarSetup.CreateFromThisModel
                : importer.avatarSetup == ModelImporterAvatarSetup.CopyFromOther && importer.sourceAvatar == avatar);
            if (!avatarOk)
            {
                importer.animationType = ModelImporterAnimationType.Human;
                importer.avatarSetup = ownAvatar ? ModelImporterAvatarSetup.CreateFromThisModel : ModelImporterAvatarSetup.CopyFromOther;
                importer.sourceAvatar = ownAvatar ? null : avatar;
                importer.importAnimation = true;
                importer.SaveAndReimport();
                importer = AssetImporter.GetAtPath(path) as ModelImporter;
            }

            ModelImporterClipAnimation[] clips = importer.clipAnimations;
            bool configured = clips != null && clips.Length > 0 && clips[0].loopTime == loop && clips[0].lockRootPositionXZ == bakeRootXZ;
            if (!configured)
            {
                clips = importer.defaultClipAnimations; // com os quadros reais do arquivo
                if (clips == null || clips.Length == 0)
                {
                    Debug.LogError($"'{path}' não tem animação. Baixe de novo do Mixamo (FBX for Unity, com ou sem pele, 30 fps).");
                    return null;
                }

                // Mesmos ajustes do Running do Mixamo: em loop, altura original, sem andar para o lado/frente pelo clipe.
                foreach (ModelImporterClipAnimation clip in clips)
                {
                    clip.loopTime = loop;
                    clip.lockRootRotation = true;
                    clip.lockRootHeightY = true;
                    clip.lockRootPositionXZ = bakeRootXZ;
                    clip.keepOriginalOrientation = !loop; // pulo (sem loop): como o Jump.fbx do projeto antigo
                    clip.keepOriginalPositionY = true;
                    clip.keepOriginalPositionXZ = bakeRootXZ;
                }

                importer.clipAnimations = clips;
                importer.SaveAndReimport();
            }

            AnimationClip walk = FindClip(path);
            if (walk == null) Debug.LogError($"Clipe de '{path}' não encontrado depois de reimportar. Rode o menu de novo.");
            return walk;
        }

        // Os 8 clipes de uma marcha (Walk ou Run) na ordem de DirectionNames; null (com erro no Console) se algum faltar.
        private static AnimationClip[] CollectDirectionalClips(string fbxPath, string gait)
        {
            AnimationClip[] clips = new AnimationClip[DirectionNames.Length];
            for (int i = 0; i < clips.Length; i++)
            {
                string clipName = $"Rig|{gait}_{DirectionNames[i]}_InPlace";
                clips[i] = FindClipByName(fbxPath, clipName);
                if (clips[i] == null)
                {
                    Debug.LogError($"Clipe '{clipName}' não encontrado em '{fbxPath}'. Espere a importação terminar e rode de novo.");
                    return null;
                }
            }

            return clips;
        }

        // Velocidades e pulo proporcionais à escala (mesmo tempo no ar) e andar/correr casados com o passo da animação.
        private static void ApplyMovement(PlayerMovement movement, float walkSpeed, float sprintSpeed, float standingWindUp)
        {
            SerializedObject so = new SerializedObject(movement);
            so.FindProperty("walkSpeed").floatValue = walkSpeed;
            so.FindProperty("sprintSpeed").floatValue = sprintSpeed;
            so.FindProperty("jumpHeight").floatValue = BaseJumpHeight * PlayerScale;
            so.FindProperty("gravity").floatValue = BaseGravity * PlayerScale;
            so.FindProperty("movingJumpHeight").floatValue = BaseMovingJumpHeight * PlayerScale;
            so.FindProperty("movingJumpGravity").floatValue = BaseMovingJumpGravity * PlayerScale;
            so.FindProperty("groundedStickVelocity").floatValue = BaseGroundedStick * PlayerScale;
            so.FindProperty("standingJumpWindUp").floatValue = standingWindUp;
            so.FindProperty("airAcceleration").floatValue = BaseAirAcceleration * PlayerScale;
            so.FindProperty("standingJumpForwardSpeed").floatValue = BaseStandingJumpForward * PlayerScale;
            so.FindProperty("movingJumpSpeedBoost").floatValue = MovingJumpSpeedBoost;
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(movement);
        }

        // Dados da rolagem no PlayerMovement (que move o corpo pela curva medida no clipe e diz ao PlayerAnimator em que ponto do clipe está).
        private static void ApplyRoll(PlayerMovement movement, AnimationClip rollClip, RollData roll)
        {
            SerializedObject so = new SerializedObject(movement);
            so.FindProperty("rollClipLength").floatValue = rollClip != null ? rollClip.length : 0f;

            if (rollClip != null)
            {
                so.FindProperty("rollImpactPhase").floatValue = roll.impact;
                so.FindProperty("rollExitPhase").floatValue = roll.exit;
                so.FindProperty("rollDistance").animationCurveValue = roll.distance ?? new AnimationCurve();
                so.FindProperty("rollNaturalSpeed").floatValue = Mathf.Max(0.1f, roll.naturalSpeed);
            }

            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(movement);
        }

        // Natação no PlayerMovement: boiando, os pés ficam abaixo da água o bastante para a cabeça (pose de boiar) ficar logo acima dela.
        private static void ApplySwim(PlayerMovement movement, SwimPose idlePose)
        {
            float floatDepth = Mathf.Max(0.5f, idlePose.head - BaseHeadAboveWater) * PlayerScale;

            SerializedObject so = new SerializedObject(movement);
            so.FindProperty("swimSpeed").floatValue = BaseSwimSpeed * PlayerScale;
            so.FindProperty("swimSprintSpeed").floatValue = BaseSwimSprintSpeed * PlayerScale;
            so.FindProperty("swimVerticalSpeed").floatValue = BaseSwimVerticalSpeed * PlayerScale;
            so.FindProperty("buoyancy").floatValue = BaseBuoyancy * PlayerScale;
            so.FindProperty("diveMinDepth").floatValue = Mathf.Max(BaseDiveMinDepth * PlayerScale, floatDepth + 1f);
            so.FindProperty("floatDepth").floatValue = floatDepth;
            so.FindProperty("wadeDepth").floatValue = BaseWadeDepth * PlayerScale;
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(movement);

            float exitDepth = Mathf.Max(BaseWadeDepth * PlayerScale, floatDepth + 0.1f);
            Debug.Log($"Natação: boiando os pés ficam {floatDepth:0.00} m abaixo da água; anda no fundo até {exitDepth:0.0} m de profundidade e nada a partir de {exitDepth + 0.3f:0.0} m; mergulho a partir de {Mathf.Max(BaseDiveMinDepth * PlayerScale, floatDepth + 1f):0.0} m.");
        }

        private struct SwimPose
        {
            public float head;
            public float hips;
        }

        // Altura média (m, escala 1, acima da origem do modelo) da cabeça e do quadril ao longo de um clipe de natação.
        private static SwimPose MeasureSwimPose(GameObject modelAsset, AnimationClip clip, string label)
        {
            SwimPose fallback = new SwimPose { head = 1.55f, hips = 0.95f };
            const int Samples = 30;

            GameObject temp = null;
            try
            {
                temp = (GameObject)Object.Instantiate(modelAsset);
                temp.hideFlags = HideFlags.HideAndDontSave;

                Animator probe = temp.GetComponent<Animator>();
                if (probe == null || !probe.isHuman) throw new System.InvalidOperationException("modelo sem Animator humanoide");

                Transform head = probe.GetBoneTransform(HumanBodyBones.Head);
                Transform hips = probe.GetBoneTransform(HumanBodyBones.Hips);
                if (head == null || hips == null) throw new System.InvalidOperationException("ossos não encontrados");

                SwimPose pose = default;
                for (int i = 0; i < Samples; i++)
                {
                    temp.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                    clip.SampleAnimation(temp, clip.length * i / Samples);
                    pose.head += temp.transform.InverseTransformPoint(head.position).y / Samples;
                    pose.hips += temp.transform.InverseTransformPoint(hips.position).y / Samples;
                }

                Debug.Log($"Natação ({label}): cabeça a {pose.head:0.00} m e quadril a {pose.hips:0.00} m da origem do modelo (escala 1).");
                return pose;
            }
            catch (System.Exception e)
            {
                Debug.LogWarning($"Não consegui medir a pose de {label} ({e.Message}); usando cabeça {fallback.head} m e quadril {fallback.hips} m.");
                return fallback;
            }
            finally
            {
                if (temp != null) Object.DestroyImmediate(temp);
            }
        }

        private static float RoundToHalf(float value) => Mathf.Round(value * 2f) * 0.5f;

        /// <summary>
        /// Velocidade natural (m/s, na escala 1 do modelo) da marcha: a do clipe "frente". Mede também os outros 7 e avisa no Console se
        /// algum anda para uma direção diferente da do nome (esquerda/direita trocadas, por exemplo). Se não der para medir, usa o valor típico.
        /// </summary>
        private static float MeasureLocomotion(GameObject modelAsset, AnimationClip[] clips, string label, float fallback, out float[] timeScales)
        {
            timeScales = new float[clips.Length];
            for (int i = 0; i < timeScales.Length; i++) timeScales[i] = 1f;

            Vector2[] velocities = MeasureBodyVelocities(modelAsset, clips);
            if (velocities == null || velocities[0].magnitude < 0.3f)
            {
                Debug.LogWarning($"Não consegui medir a velocidade natural de {label}; usando {fallback} m/s. Se os pés deslizarem, ajuste walkSpeed/sprintSpeed.");
                return fallback;
            }

            for (int i = 0; i < clips.Length; i++)
            {
                Vector2 measured = velocities[i];
                if (measured.magnitude < 0.2f) continue; // parado ou inconclusivo: não opina

                if (Vector2.Dot(measured.normalized, DirectionPositions[i]) < 0.5f)
                {
                    Debug.LogWarning($"'{clips[i].name}' parece ir para outra direção (medido x={measured.x:0.00}, z={measured.y:0.00} m/s; esperado {DirectionPositions[i]}). Confira o resultado em jogo.");
                }
            }

            float natural = velocities[0].magnitude;

            // Iguala o passo dos outros clipes ao do "frente" (limitado: um clipe muito diferente não é esticado além disso).
            for (int i = 1; i < clips.Length; i++)
            {
                if (velocities[i].magnitude >= 0.3f) timeScales[i] = Mathf.Clamp(natural / velocities[i].magnitude, 0.7f, 1.4f);
            }

            Debug.Log($"Natural de {label}: {natural:0.00} m/s no corpo em escala 1 ({natural * PlayerScale:0.0} m/s em escala {PlayerScale}).");
            return natural;
        }

        /// <summary>
        /// Amostra cada clipe num modelo temporário e, enquanto cada pé está apoiado (perto do ponto mais baixo dele), vê para onde ele recua
        /// em relação ao quadril: o oposto disso é a velocidade do corpo no espaço do modelo (x = direita, y = frente), em m/s (mediana).
        /// Devolve null se o modelo não puder ser medido; vetor zero para o clipe sem pé apoiado reconhecível.
        /// </summary>
        internal static Vector2[] MeasureBodyVelocities(GameObject modelAsset, AnimationClip[] clips)
        {
            const int Samples = 60;
            const float StanceHeight = 0.05f;

            GameObject temp = null;
            try
            {
                temp = (GameObject)Object.Instantiate(modelAsset);
                temp.hideFlags = HideFlags.HideAndDontSave;

                Animator probe = temp.GetComponent<Animator>();
                if (probe == null || !probe.isHuman) throw new System.InvalidOperationException("modelo sem Animator humanoide");

                Transform hips = probe.GetBoneTransform(HumanBodyBones.Hips);
                Transform leftFoot = probe.GetBoneTransform(HumanBodyBones.LeftFoot);
                Transform rightFoot = probe.GetBoneTransform(HumanBodyBones.RightFoot);
                if (hips == null || leftFoot == null || rightFoot == null) throw new System.InvalidOperationException("ossos não encontrados");

                Vector2[] result = new Vector2[clips.Length];
                for (int c = 0; c < clips.Length; c++)
                {
                    AnimationClip clip = clips[c];
                    float dt = clip.length / Samples;
                    Vector3[] left = new Vector3[Samples + 1];
                    Vector3[] right = new Vector3[Samples + 1];

                    for (int i = 0; i <= Samples; i++)
                    {
                        clip.SampleAnimation(temp, i * dt);
                        Vector3 hipsLocal = temp.transform.InverseTransformPoint(hips.position);
                        left[i] = RelativeToHips(temp.transform, leftFoot, hipsLocal);
                        right[i] = RelativeToHips(temp.transform, rightFoot, hipsLocal);
                    }

                    List<float> xs = new List<float>();
                    List<float> zs = new List<float>();
                    CollectStanceVelocities(left, dt, StanceHeight, xs, zs);
                    CollectStanceVelocities(right, dt, StanceHeight, xs, zs);

                    if (xs.Count < 6) continue;

                    xs.Sort();
                    zs.Sort();
                    result[c] = new Vector2(xs[xs.Count / 2], zs[zs.Count / 2]);
                }

                return result;
            }
            catch (System.Exception e)
            {
                Debug.LogWarning($"Medição das animações falhou: {e.Message}");
                return null;
            }
            finally
            {
                if (temp != null) Object.DestroyImmediate(temp);
            }
        }

        // Posição do pé no espaço do modelo, com o plano horizontal relativo ao quadril (o clipe pode ou não carregar root motion).
        private static Vector3 RelativeToHips(Transform model, Transform foot, Vector3 hipsLocal)
        {
            Vector3 local = model.InverseTransformPoint(foot.position);
            return new Vector3(local.x - hipsLocal.x, local.y, local.z - hipsLocal.z);
        }

        // Em cada intervalo com o pé baixo (apoiado), o recuo do pé é a velocidade do corpo no sentido contrário.
        private static void CollectStanceVelocities(Vector3[] foot, float dt, float stanceHeight, List<float> xs, List<float> zs)
        {
            float lowest = float.MaxValue;
            foreach (Vector3 p in foot) lowest = Mathf.Min(lowest, p.y);

            for (int i = 0; i + 1 < foot.Length; i++)
            {
                if (foot[i].y > lowest + stanceHeight || foot[i + 1].y > lowest + stanceHeight) continue;

                float vx = -(foot[i + 1].x - foot[i].x) / dt;
                float vz = -(foot[i + 1].z - foot[i].z) / dt;
                if (vx * vx + vz * vz < 0.04f) continue; // pé parado no clipe: sem informação

                xs.Add(vx);
                zs.Add(vz);
            }
        }

        private static Material EnsureMaterial()
        {
            Texture2D diffuse = AssetDatabase.LoadAssetAtPath<Texture2D>(DiffusePath);
            Texture2D normal = AssetDatabase.LoadAssetAtPath<Texture2D>(NormalPath);
            if (diffuse == null)
            {
                Debug.LogError($"Textura '{DiffusePath}' não encontrada.");
                return null;
            }

            Shader shader = Shader.Find("Universal Render Pipeline/Simple Lit");
            if (shader == null)
            {
                Debug.LogError("Shader 'Universal Render Pipeline/Simple Lit' não encontrado (o projeto usa URP?).");
                return null;
            }

            Material material = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
            if (material == null)
            {
                material = new Material(shader) { name = "Player" };
                AssetDatabase.CreateAsset(material, MaterialPath);
            }

            material.shader = shader;
            material.SetTexture("_BaseMap", diffuse);
            material.SetColor("_BaseColor", Color.white);

            // Pouco brilho: pele e roupa; o brilho forte do Simple Lit destoaria da neblina.
            material.SetColor("_SpecColor", new Color(0.05f, 0.05f, 0.05f, 1f));
            material.SetFloat("_Smoothness", 0.1f);

            if (normal != null)
            {
                material.SetTexture("_BumpMap", normal);
                material.EnableKeyword("_NORMALMAP");
            }

            EditorUtility.SetDirty(material);
            AssetDatabase.SaveAssets();
            return material;
        }

        private static List<AnimationClip> CollectIdleClips()
        {
            List<AnimationClip> clips = new List<AnimationClip>();

            AnimationClip own = FindClip(ModelPath);
            if (own == null)
            {
                Debug.LogError($"Idle do Player não encontrado em '{ModelPath}'. Espere a importação terminar e rode de novo.");
                return null;
            }

            clips.Add(own);

            foreach (string clipName in BurakIdleClips)
            {
                AnimationClip clip = FindClipByName(BurakIdlePath, clipName);
                if (clip == null)
                {
                    Debug.LogWarning($"Idle '{clipName}' não encontrado em '{BurakIdlePath}': fica de fora da alternância.");
                    continue;
                }

                clips.Add(clip);
            }

            if (clips.Count < 2) Debug.LogWarning("Só o idle do Player foi encontrado: não haverá alternância de idles.");
            return clips;
        }

        private static AnimatorController EnsureController(float walkSpeed, float sprintSpeed, List<AnimationClip> idles, AnimationClip[] walkClips, AnimationClip[] runClips, float[] walkScales, float[] runScales, JumpPhases jumpPhases, AnimationClip standingJump, JumpPhases standingPhases, ActionClips actionClips, AnimationClip rollClip, AnimationClip fallPose, AnimationClip swimIdle, AnimationClip swimForward)
        {
            AnimationClip idle = idles[0];
            AnimationClip jump = FindClip(JumpPath);
            if (idle == null || jump == null)
            {
                Debug.LogError($"Animações não encontradas (Idle em '{ModelPath}', Jump em '{JumpPath}'). Espere a importação terminar e rode de novo.");
                return null;
            }

            // Recria do zero: o controller é todo gerado aqui.
            if (AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath) != null) AssetDatabase.DeleteAsset(ControllerPath);
            AnimatorController controller = AnimatorController.CreateAnimatorControllerAtPath(ControllerPath);

            controller.AddParameter("Speed", AnimatorControllerParameterType.Float);
            // Posição na mistura de marcha: 0 idle, 1 andar, 2 correr (o PlayerAnimator calcula; qualquer movimento já chega em "andar").
            controller.AddParameter("Gait", AnimatorControllerParameterType.Float);
            // Direção do movimento em relação ao corpo (MoveX = direita, MoveY = frente), para a mistura de 8 direções.
            controller.AddParameter("MoveX", AnimatorControllerParameterType.Float);
            controller.AddParameter(new AnimatorControllerParameter { name = "MoveY", type = AnimatorControllerParameterType.Float, defaultFloat = 1f });
            controller.AddParameter(new AnimatorControllerParameter { name = "AnimSpeed", type = AnimatorControllerParameterType.Float, defaultFloat = 1f });
            controller.AddParameter(new AnimatorControllerParameter { name = "Grounded", type = AnimatorControllerParameterType.Bool, defaultBool = true });
            controller.AddParameter("Jump", AnimatorControllerParameterType.Trigger);
            // O pulo que saiu foi o PARADO (clipe que parte de um personagem parado) ou o andando/correndo.
            controller.AddParameter("StandingJump", AnimatorControllerParameterType.Bool);
            // Pousou (o PlayerAnimator liga ao tocar o chão depois de um pulo/queda e desliga ao voltar ao ar): o estado de ar sai na hora.
            controller.AddParameter("Landed", AnimatorControllerParameterType.Bool);
            // Ações que prendem o corpo (PlayerActions).
            controller.AddParameter("Hook", AnimatorControllerParameterType.Trigger);
            controller.AddParameter("Kick", AnimatorControllerParameterType.Trigger);
            controller.AddParameter("Uppercut", AnimatorControllerParameterType.Trigger);
            // Pisão contra a zumbi caída (só se o clipe existe: sem o parâmetro, o PlayerActions não pede o pisão).
            if (actionClips.stomp != null) controller.AddParameter("Stomp", AnimatorControllerParameterType.Trigger);
            // Golpes do machado e o ponto (0..1) do clipe de sacar/guardar (PlayerWeapon).
            if (actionClips.axe != null)
            {
                for (int i = 0; i < actionClips.axe.Length; i++) controller.AddParameter($"Axe{i + 1}", AnimatorControllerParameterType.Trigger);
            }

            if (actionClips.axeHolster != null) controller.AddParameter("UpperPhase", AnimatorControllerParameterType.Float);
            controller.AddParameter("Collect", AnimatorControllerParameterType.Trigger);
            controller.AddParameter("Die", AnimatorControllerParameterType.Trigger);
            // Golpe recebido (PlayerActions.ReceiveHit): reação curta, de qualquer estado em terra.
            controller.AddParameter("Hurt", AnimatorControllerParameterType.Trigger);
            // Algo nas costas (o machado guardado): o idle de olhar para os lados não entra (PlayerWeapon).
            controller.AddParameter("Carrying", AnimatorControllerParameterType.Bool);
            // Golpe em andamento (PlayerActions). Desligado no meio do golpe = recuperação cancelada pela manete: volta a andar.
            controller.AddParameter("Attacking", AnimatorControllerParameterType.Bool);
            // Pulo em movimento descendo (vai rolar ao tocar o chão), rolando no chão e o ponto (0..1) do clipe Falling To Roll (PlayerAnimator).
            controller.AddParameter("RollFall", AnimatorControllerParameterType.Bool);
            controller.AddParameter("Rolling", AnimatorControllerParameterType.Bool);
            controller.AddParameter("RollPhase", AnimatorControllerParameterType.Float);
            // Natação: na água, mistura boiar (0) -> nadar (1) e ritmo da braçada.
            controller.AddParameter("Swimming", AnimatorControllerParameterType.Bool);
            controller.AddParameter("SwimBlend", AnimatorControllerParameterType.Float);
            controller.AddParameter(new AnimatorControllerParameter { name = "SwimSpeed", type = AnimatorControllerParameterType.Float, defaultFloat = 1f });
            // Ponto (0..1) do clipe de pulo que o estado Air mostra; o PlayerAnimator o calcula pela velocidade vertical e, ao pousar, o leva até o fim.
            controller.AddParameter(new AnimatorControllerParameter { name = "AirPhase", type = AnimatorControllerParameterType.Float, defaultFloat = 0.3f });

            AnimatorStateMachine machine = controller.layers[0].stateMachine;

            // Locomoção: parado -> correndo pela velocidade; AnimSpeed ajusta a cadência dos passos.
            AnimatorState locomotion = controller.CreateBlendTreeInController("Locomotion", out BlendTree tree, 0);
            tree.blendType = BlendTreeType.Simple1D;
            tree.blendParameter = "Gait";
            tree.useAutomaticThresholds = false;
            // Raiz por velocidade: parado -> andar -> correr; cada faixa é uma mistura 2D de 8 direções (frente, diagonais, lados, trás).
            tree.AddChild(idle, 0f);
            AddDirectionalTree(tree, "Walk", 1f, walkClips, walkScales);
            AddDirectionalTree(tree, "Run", 2f, runClips, runScales);
            locomotion.speedParameterActive = true;
            locomotion.speedParameter = "AnimSpeed";
            machine.defaultState = locomotion;

            // No ar (pulo OU queda): UM estado que toca o clipe de pulo com o tempo vindo do parâmetro AirPhase (calculado pelo PlayerAnimator
            // pela velocidade vertical), sem relógio próprio. Assim pulo curto (subida), longo (descida) e queda de borda ficam coerentes.
            AnimatorState air = machine.AddState("Air");
            air.motion = jump;
            air.speed = 0f;
            air.timeParameterActive = true;
            air.timeParameter = "AirPhase";

            // Mesmo mecanismo para o pulo PARADO, com o clipe que parte de um personagem parado e as fases dele.
            AnimatorState airStanding = null;
            if (standingJump != null)
            {
                airStanding = machine.AddState("AirStanding");
                airStanding.motion = standingJump;
                airStanding.speed = 0f;
                airStanding.timeParameterActive = true;
                airStanding.timeParameter = "AirPhase";
            }

            // Pulo em movimento com rolagem: sobe no Air; do ápice até o chão fica na pose no ar (AirPose); ao tocar o chão entra a rolagem
            // (Falling To Roll a partir do impacto, tempo em RollPhase, o mesmo ponto que move o corpo). As saídas do Air vêm antes dos pousos
            // (a primeira transição válida é a usada). Sem a pose, a descida segue no Air.
            AnimatorState roll = null;
            AnimatorState airPose = null;
            if (rollClip != null)
            {
                roll = machine.AddState("Roll");
                roll.motion = rollClip;
                roll.speed = 0f;
                roll.timeParameterActive = true;
                roll.timeParameter = "RollPhase";

                if (fallPose != null)
                {
                    airPose = machine.AddState("AirPose");
                    airPose.motion = fallPose;
                    airPose.speed = 0f; // pose parada

                    AddBoolTransition(air, airPose, "RollFall", RollFallFade);
                    AddBoolTransition(airPose, roll, "Rolling", RollTouchFade);
                }

                AddBoolTransition(air, roll, "Rolling", RollTouchFade);
            }

            // Locomoção -> ar: gatilho de pulo (andando/correndo; ou parado se não há clipe de pulo parado) ou sem chão (queda de borda, que usa o do pulo andando).
            AddJumpTransitions(locomotion, air, airStanding);

            // Ações: antes da saída para o idle (a primeira transição que vale é a usada, e a ação zera o Speed no mesmo frame).
            ActionStates actionStates = BuildActionStates(machine, actionClips);
            AddActionTriggers(locomotion, actionStates);

            // Recuperação do golpe cancelada (PlayerActions): pulo pelo gatilho de sempre; manete inclinada = Attacking desligado no meio do golpe.
            foreach (AnimatorState attack in actionStates.Attacks)
            {
                AddJumpTransitions(attack, air, airStanding, AttackCancelFade);

                AnimatorStateTransition cancel = attack.AddTransition(locomotion);
                cancel.hasExitTime = false;
                cancel.hasFixedDuration = true;
                cancel.duration = AttackCancelFade;
                cancel.AddCondition(AnimatorConditionMode.IfNot, 0f, "Attacking");
                cancel.AddCondition(AnimatorConditionMode.Greater, MoveSpeed, "Speed");
            }

            AnimatorStateTransition toFall = locomotion.AddTransition(air);
            toFall.hasExitTime = false;
            toFall.duration = 0.1f;
            toFall.AddCondition(AnimatorConditionMode.IfNot, 0f, "Grounded");

            AnimatorState idleEntry = BuildIdleStates(machine, locomotion, air, airStanding, roll, idles, actionStates, actionClips);

            // Pousou sem rolar (trocou para a 1ª pessoa no ar, por exemplo): sai da pose no ar como de um pouso.
            if (airPose != null)
            {
                AddRollExit(airPose, locomotion).AddCondition(AnimatorConditionMode.Greater, MoveSpeed, "Speed");
                AddRollExit(airPose, idleEntry).AddCondition(AnimatorConditionMode.Less, StopSpeed, "Speed");
                AddRollExit(airPose, locomotion);
            }
            if (swimIdle != null && swimForward != null) BuildSwimState(controller, machine, locomotion, idleEntry, swimIdle, swimForward);

            // Camadas do machado (por cima da base): braço armado e sacar/guardar. Pesos controlados pelo PlayerWeapon (0 sem o machado).
            BuildWeaponLayers(controller, actionClips);

            // IK dos pés (PlayerFootIK): o callback OnAnimatorIK só roda com "IK Pass" ligado na camada.
            AnimatorControllerLayer[] layers = controller.layers;
            layers[0].iKPass = true;
            controller.layers = layers;

            EditorUtility.SetDirty(controller);
            AssetDatabase.SaveAssets();
            return controller;
        }

        // Idle: dois estados. Idle0 (o antigo) repete IdleLoops vezes e passa ao Idle1 (Bored, uma vez só), que volta ao Idle0, e assim por diante.
        // Tudo é nativo do Animator (tempo de estado com exit time), sem script e SEM memória: toda entrada em idle vem pelo Idle0, e o tempo
        // do estado recomeça do zero. Mexer-se, pular ou cair sai de qualquer um dos dois. Também liga os estados de ar (pulo/queda).
        // Devolve a entrada do idle (Idle0).
        private static AnimatorState BuildIdleStates(AnimatorStateMachine machine, AnimatorState locomotion, AnimatorState air, AnimatorState airStanding, AnimatorState roll, List<AnimationClip> idles, ActionStates actionStates, ActionClips actionClips)
        {
            AnimatorState[] states = new AnimatorState[idles.Count];
            for (int i = 0; i < idles.Count; i++)
            {
                states[i] = machine.AddState($"Idle{i}");
                states[i].motion = idles[i];
            }

            for (int i = 0; i < states.Length; i++)
            {
                AddActionTriggers(states[i], actionStates);

                // Saídas por movimento, pulo e queda primeiro: têm prioridade sobre o ciclo de idle.
                AnimatorStateTransition move = states[i].AddTransition(locomotion);
                move.hasExitTime = false;
                move.duration = 0.1f; // curto: um toque rápido na manete ainda mostra o passo
                move.AddCondition(AnimatorConditionMode.Greater, MoveSpeed, "Speed");

                AddJumpTransitions(states[i], air, airStanding);

                AnimatorStateTransition toFall = states[i].AddTransition(air);
                toFall.hasExitTime = false;
                toFall.duration = 0.1f;
                toFall.AddCondition(AnimatorConditionMode.IfNot, 0f, "Grounded");
            }

            // Ciclo: Idle0 -> Idle1 depois de IdleLoops voltas (o fade começa um pouco antes para o Bored entrar quando a 4ª volta acaba);
            // Idle1 -> Idle0 quando o Bored termina.
            if (states.Length > 1)
            {
                float length0 = Mathf.Max(0.1f, idles[0].length);
                AnimatorStateTransition toBored = states[0].AddTransition(states[1]);
                toBored.hasExitTime = true;
                toBored.exitTime = Mathf.Max(IdleLoops - 1f, IdleLoops - IdleFade / length0);
                toBored.hasFixedDuration = true;
                toBored.duration = IdleFade;
                toBored.interruptionSource = TransitionInterruptionSource.Source; // pular ou andar no meio do fade não espera ele terminar
                // Com algo nas COSTAS (o machado guardado) não entra o idle de olhar para os lados (pedido do usuário): fica no Idle0. Na mão, entra.
                toBored.AddCondition(AnimatorConditionMode.IfNot, 0f, "Carrying");

                float length1 = Mathf.Max(0.1f, idles[1].length);
                AnimatorStateTransition backToIdle = states[1].AddTransition(states[0]);
                backToIdle.hasExitTime = true;
                backToIdle.exitTime = Mathf.Clamp(1f - IdleFade / length1, 0.5f, 1f);
                backToIdle.hasFixedDuration = true;
                backToIdle.duration = IdleFade;
                backToIdle.interruptionSource = TransitionInterruptionSource.Source;
            }

            // Parar (locomoção -> idle): sempre pelo Idle0.
            AnimatorStateTransition stop = locomotion.AddTransition(states[0]);
            stop.hasExitTime = false;
            stop.duration = 0.12f; // curto: ao soltar a manete o idle entra rápido
            stop.interruptionSource = TransitionInterruptionSource.Source;
            stop.AddCondition(AnimatorConditionMode.Less, StopSpeed, "Speed");
            stop.AddCondition(AnimatorConditionMode.If, 0f, "Grounded");

            // Ar -> chão SEM ESPERA: no instante em que os pés tocam (Landed) vai para o que a manete pede: parado = idle, andando = andar,
            // correndo = correr (a mistura andar/correr já está na marcha e na direção certas, porque o PlayerAnimator as atualiza no ar).
            AddLandings(air, locomotion, states[0], StopSpeed, MoveSpeed);
            if (airStanding != null) AddLandings(airStanding, locomotion, states[0], StopSpeed, MoveSpeed);

            // De pé depois da rolagem: para o que a manete pede, com o resto do clipe tocando durante o fade (como no pouso).
            if (roll != null)
            {
                AddRollExit(roll, locomotion).AddCondition(AnimatorConditionMode.Greater, MoveSpeed, "Speed");
                AddRollExit(roll, states[0]).AddCondition(AnimatorConditionMode.Less, StopSpeed, "Speed");
                AddRollExit(roll, locomotion);
            }

            // Fim das ações: volta ao idle (se a manete estiver inclinada, o Idle0 sai logo para a locomoção).
            AddExit(actionStates.hook, states[0], actionClips.hook, true);
            AddExit(actionStates.kick, states[0], actionClips.kick, true);
            AddExit(actionStates.uppercut, states[0], actionClips.uppercut, true);
            if (actionStates.stomp != null) AddExit(actionStates.stomp, states[0], actionClips.stomp, true);
            if (actionStates.axe != null)
            {
                for (int i = 0; i < actionStates.axe.Length; i++) AddExit(actionStates.axe[i], states[0], actionClips.axe[i], true);
            }
            AddExit(actionStates.crouchUp, states[0], actionClips.crouchUp);
            if (actionStates.hurt != null)
            {
                // Recuperado (a partir de HurtRecoverFraction) com a manete inclinada: sai direto para a locomoção, sem esperar o fim do clipe.
                AnimatorStateTransition recover = actionStates.hurt.AddTransition(locomotion);
                recover.hasExitTime = true;
                recover.exitTime = HurtRecoverFraction;
                recover.hasFixedDuration = true;
                recover.duration = AttackCancelFade;
                recover.AddCondition(AnimatorConditionMode.Greater, MoveSpeed, "Speed");

                AddExit(actionStates.hurt, states[0], actionClips.hurt, true);
            }
            return states[0];
        }

        /// <summary>
        /// Natação: um estado com mistura 1D boiar -> nadar (SwimBlend) e ritmo SwimSpeed. Entra de QUALQUER estado assim que o Player está na
        /// água (pulando, caindo, andando, rolando); sai para o que a manete pede quando volta a pisar no fundo. Morrer na água desliga
        /// "Swimming" (PlayerAnimator), então a morte não é interrompida por esta entrada.
        /// </summary>
        private static void BuildSwimState(AnimatorController controller, AnimatorStateMachine machine, AnimatorState locomotion, AnimatorState idleEntry, AnimationClip swimIdle, AnimationClip swimForward)
        {
            AnimatorState swim = controller.CreateBlendTreeInController("Swim", out BlendTree tree, 0);
            tree.blendType = BlendTreeType.Simple1D;
            tree.blendParameter = "SwimBlend";
            tree.useAutomaticThresholds = false;
            tree.AddChild(swimIdle, 0f);
            tree.AddChild(swimForward, 1f);
            swim.speedParameterActive = true;
            swim.speedParameter = "SwimSpeed";

            AnimatorStateTransition enter = machine.AddAnyStateTransition(swim);
            enter.canTransitionToSelf = false;
            enter.hasExitTime = false;
            enter.hasFixedDuration = true;
            enter.duration = SwimFade;
            enter.AddCondition(AnimatorConditionMode.If, 0f, "Swimming");

            AnimatorStateTransition toMove = AddSwimExit(swim, locomotion);
            toMove.AddCondition(AnimatorConditionMode.Greater, MoveSpeed, "Speed");
            AnimatorStateTransition toIdle = AddSwimExit(swim, idleEntry);
            toIdle.AddCondition(AnimatorConditionMode.Less, StopSpeed, "Speed");
            AddSwimExit(swim, locomotion);
        }

        private static AnimatorStateTransition AddSwimExit(AnimatorState swim, AnimatorState to)
        {
            AnimatorStateTransition exit = swim.AddTransition(to);
            exit.hasExitTime = false;
            exit.hasFixedDuration = true;
            exit.duration = SwimFade;
            exit.AddCondition(AnimatorConditionMode.IfNot, 0f, "Swimming");
            return exit;
        }

        private struct ActionClips
        {
            public AnimationClip hook;
            public AnimationClip kick;
            public AnimationClip uppercut;
            public AnimationClip death;
            public AnimationClip crouchDown;
            public AnimationClip crouchUp;
            public AnimationClip hurt;
            public AnimationClip stomp;
            public AnimationClip[] axe;
            public AnimationClip axeIdle;
            public AnimationClip axeWalk;
            public AnimationClip axeRun;
            public AnimationClip axeHolster;
        }

        private struct ActionStates
        {
            public AnimatorState hook;
            public AnimatorState kick;
            public AnimatorState uppercut;
            public AnimatorState crouchDown;
            public AnimatorState crouchUp;
            public AnimatorState hurt;
            public AnimatorState stomp;
            public AnimatorState[] axe;

            // Os golpes (o pisão e os do machado só se existirem).
            public AnimatorState[] Attacks
            {
                get
                {
                    List<AnimatorState> all = new List<AnimatorState> { hook, kick, uppercut };
                    if (stomp != null) all.Add(stomp);
                    if (axe != null) all.AddRange(axe);
                    return all.ToArray();
                }
            }
        }

        private static ActionStates BuildActionStates(AnimatorStateMachine machine, ActionClips clips)
        {
            ActionStates states = new ActionStates
            {
                hook = AddClipState(machine, "Hook", clips.hook),
                kick = AddClipState(machine, "Kick", clips.kick),
                uppercut = AddClipState(machine, "Uppercut", clips.uppercut),
                crouchDown = AddClipState(machine, "CrouchDown", clips.crouchDown),
                crouchUp = AddClipState(machine, "CrouchUp", clips.crouchUp)
            };

            states.hook.speed = AttackSpeed(clips.hook, HookTargetSeconds);
            states.kick.speed = AttackSpeed(clips.kick, KickTargetSeconds);
            states.uppercut.speed = AttackSpeed(clips.uppercut, UppercutTargetSeconds);
            Debug.Log($"Golpes: gancho {clips.hook.length:0.00} s x{states.hook.speed:0.00}, chute {clips.kick.length:0.00} s x{states.kick.speed:0.00}, uppercut {clips.uppercut.length:0.00} s x{states.uppercut.speed:0.00}.");

            if (clips.stomp != null)
            {
                states.stomp = AddClipState(machine, "Stomp", clips.stomp);
                states.stomp.speed = AttackSpeed(clips.stomp, StompTargetSeconds);
                Debug.Log($"Pisão: {clips.stomp.length:0.00} s x{states.stomp.speed:0.00} ({clips.stomp.length / states.stomp.speed:0.00} s na tela).");

            }

            if (clips.axe != null)
            {
                states.axe = new AnimatorState[clips.axe.Length];
                for (int i = 0; i < clips.axe.Length; i++)
                {
                    states.axe[i] = AddClipState(machine, $"Axe{i + 1}", clips.axe[i]);
                    states.axe[i].speed = AttackSpeed(clips.axe[i], AxeTargetSeconds[i]);
                    Debug.Log($"Machado, golpe {i + 1} ({AxeAttackFiles[i]}): {clips.axe[i].length:0.00} s x{states.axe[i].speed:0.00} ({clips.axe[i].length / states.axe[i].speed:0.00} s na tela).");
                }
            }

            // Encadear golpes: de qualquer golpe a qualquer outro, direto, sem passar pelo idle (o gatilho tem o nome do estado). O pisão
            // também vai para ele mesmo (pisar de novo na caída).
            AnimatorState[] attacks = states.Attacks;
            foreach (AnimatorState from in attacks)
            {
                foreach (AnimatorState to in attacks)
                {
                    if (from == to && to != states.stomp) continue;
                    AddTrigger(from, to, to.name, AttackChainFade);
                }
            }

            // Durante o fade de um golpe para o seguinte, as saídas do golpe novo (pulo, cancelamento) já valem: o Animator nunca fica
            // esperando o fade terminar enquanto a física já pulou.
            foreach (AnimatorState attack in states.Attacks)
            {
                foreach (AnimatorStateTransition chain in attack.transitions) chain.interruptionSource = TransitionInterruptionSource.Destination;
            }

            AddExit(states.crouchDown, states.crouchUp, clips.crouchDown);

            // Morrer vale de qualquer estado e não tem saída: a pose final fica até a tela de morte.
            AnimatorState death = AddClipState(machine, "Death", clips.death);
            AnimatorStateTransition die = machine.AddAnyStateTransition(death);
            die.canTransitionToSelf = false;
            die.hasExitTime = false;
            die.duration = 0.15f;
            die.AddCondition(AnimatorConditionMode.If, 0f, "Die");

            // Golpe recebido: de qualquer estado (criada DEPOIS da morte, que tem prioridade), recomeça se vier outro golpe. O
            // PlayerActions não a pede no ar, rolando, nadando, morto nem no impacto do próprio golpe.
            if (clips.hurt != null)
            {
                states.hurt = AddClipState(machine, "Hurt", clips.hurt);
                states.hurt.speed = HurtSpeed(clips.hurt);

                AnimatorStateTransition hurt = machine.AddAnyStateTransition(states.hurt);
                hurt.canTransitionToSelf = true;
                hurt.hasExitTime = false;
                hurt.hasFixedDuration = true;
                hurt.duration = 0.08f;
                hurt.AddCondition(AnimatorConditionMode.If, 0f, "Hurt");
                Debug.Log($"Reação a golpe: {clips.hurt.length:0.00} s x{states.hurt.speed:0.00}.");
            }

            return states;
        }

        private static AnimatorState AddClipState(AnimatorStateMachine machine, string name, AnimationClip clip)
        {
            AnimatorState state = machine.AddState(name);
            state.motion = clip;
            return state;
        }

        private static void AddActionTriggers(AnimatorState from, ActionStates states)
        {
            foreach (AnimatorState attack in states.Attacks) AddTrigger(from, attack, attack.name);
            AddTrigger(from, states.crouchDown, "Collect");
        }

        private static float AttackSpeed(AnimationClip clip, float targetSeconds) => Mathf.Clamp(clip.length / targetSeconds, MinAttackSpeed, MaxAttackSpeed);

        private static float HurtSpeed(AnimationClip clip) => Mathf.Clamp(clip.length / HurtTargetSeconds, 1f, HurtMaxSpeed);

        private static void AddTrigger(AnimatorState from, AnimatorState to, string trigger, float duration = 0.1f)
        {
            AnimatorStateTransition transition = from.AddTransition(to);
            transition.hasExitTime = false;
            transition.hasFixedDuration = true;
            transition.duration = duration;
            transition.AddCondition(AnimatorConditionMode.If, 0f, trigger);
        }

        // Sai com um fade que termina junto com o clipe.
        // interruptible: o próximo golpe pode entrar no meio deste fade.
        private static void AddExit(AnimatorState from, AnimatorState to, AnimationClip clip, bool interruptible = false)
        {
            const float Fade = 0.15f;

            AnimatorStateTransition exit = from.AddTransition(to);
            exit.hasExitTime = true;
            exit.exitTime = Mathf.Clamp(1f - Fade / Mathf.Max(0.1f, clip.length / Mathf.Max(0.01f, from.speed)), 0.5f, 1f);
            exit.hasFixedDuration = true;
            exit.duration = Fade;
            if (interruptible) exit.interruptionSource = TransitionInterruptionSource.Source;
        }

        // Pousos que não rolam (o Air -> Roll vem antes e, por garantia, os pousos exigem "Rolling" desligado).
        private static void AddLandings(AnimatorState airState, AnimatorState locomotion, AnimatorState idleEntry, float stopSpeed, float moveSpeed)
        {
            AnimatorStateTransition toIdle = airState.AddTransition(idleEntry);
            toIdle.hasExitTime = false;
            toIdle.duration = LandingFade;
            toIdle.AddCondition(AnimatorConditionMode.If, 0f, "Landed");
            toIdle.AddCondition(AnimatorConditionMode.IfNot, 0f, "Rolling");
            toIdle.AddCondition(AnimatorConditionMode.Less, stopSpeed, "Speed");

            AnimatorStateTransition toMove = airState.AddTransition(locomotion);
            toMove.hasExitTime = false;
            toMove.duration = LandingFade;
            toMove.AddCondition(AnimatorConditionMode.If, 0f, "Landed");
            toMove.AddCondition(AnimatorConditionMode.IfNot, 0f, "Rolling");
            toMove.AddCondition(AnimatorConditionMode.Greater, moveSpeed, "Speed");

            // Velocidade entre os dois limites (um instante de hesitação da manete): também sai, para a locomoção.
            AnimatorStateTransition any = airState.AddTransition(locomotion);
            any.hasExitTime = false;
            any.duration = LandingFade;
            any.AddCondition(AnimatorConditionMode.If, 0f, "Landed");
            any.AddCondition(AnimatorConditionMode.IfNot, 0f, "Rolling");
        }

        private static void AddBoolTransition(AnimatorState from, AnimatorState to, string parameter, float duration)
        {
            AnimatorStateTransition transition = from.AddTransition(to);
            transition.hasExitTime = false;
            transition.hasFixedDuration = true;
            transition.duration = duration;
            transition.AddCondition(AnimatorConditionMode.If, 0f, parameter);
        }

        // Saída da rolagem: só com o corpo no chão e de pé (nem descendo, nem rolando).
        private static AnimatorStateTransition AddRollExit(AnimatorState roll, AnimatorState to)
        {
            AnimatorStateTransition exit = roll.AddTransition(to);
            exit.hasExitTime = false;
            exit.hasFixedDuration = true;
            exit.duration = LandingFade;
            exit.AddCondition(AnimatorConditionMode.IfNot, 0f, "RollFall");
            exit.AddCondition(AnimatorConditionMode.IfNot, 0f, "Rolling");
            return exit;
        }

        // Transições de "pulo pedido" a partir de um estado: com clipe de pulo parado, o gatilho vai para o estado certo conforme StandingJump
        // (parado = AirStanding, andando/correndo = Air); sem ele, sempre Air.
        // fade > 0: duração única para os dois (saída de um golpe); senão, a de cada pulo.
        private static void AddJumpTransitions(AnimatorState from, AnimatorState air, AnimatorState airStanding, float fade = 0f)
        {
            AnimatorStateTransition toMoving = from.AddTransition(air);
            toMoving.hasExitTime = false;
            toMoving.hasFixedDuration = true;
            toMoving.duration = fade > 0f ? fade : MovingJumpEntryFade;
            toMoving.AddCondition(AnimatorConditionMode.If, 0f, "Jump");
            if (airStanding != null) toMoving.AddCondition(AnimatorConditionMode.IfNot, 0f, "StandingJump");

            if (airStanding == null) return;

            AnimatorStateTransition toStanding = from.AddTransition(airStanding);
            toStanding.hasExitTime = false;
            toStanding.hasFixedDuration = true;
            toStanding.duration = fade > 0f ? fade : StandingJumpEntryFade;
            toStanding.AddCondition(AnimatorConditionMode.If, 0f, "Jump");
            toStanding.AddCondition(AnimatorConditionMode.If, 0f, "StandingJump");
        }

        private struct JumpPhases
        {
            public float leave;
            public float apex;
            public float land;
            public float clipLength;
        }

        /// <summary>
        /// Acha no clipe de pulo (em fração 0..1) quando os pés saem do chão, quando estão mais altos e quando voltam a tocar, olhando a altura do
        /// pé mais baixo num modelo temporário. Se não der para medir, usa valores típicos de um pulo do Mixamo.
        /// </summary>
        private static JumpPhases MeasureJumpPhases(GameObject modelAsset, AnimationClip clip)
        {
            JumpPhases fallback = new JumpPhases { leave = 0.3f, apex = 0.5f, land = 0.75f, clipLength = clip != null ? clip.length : 0.87f };
            if (clip == null) return fallback;

            const int Samples = 60;
            const float AirHeight = 0.06f; // m na escala 1: pé mais baixo acima disto = no ar

            GameObject temp = null;
            try
            {
                temp = (GameObject)Object.Instantiate(modelAsset);
                temp.hideFlags = HideFlags.HideAndDontSave;

                Animator probe = temp.GetComponent<Animator>();
                if (probe == null || !probe.isHuman) throw new System.InvalidOperationException("modelo sem Animator humanoide");

                Transform left = probe.GetBoneTransform(HumanBodyBones.LeftFoot);
                Transform right = probe.GetBoneTransform(HumanBodyBones.RightFoot);
                if (left == null || right == null) throw new System.InvalidOperationException("ossos dos pés não encontrados");

                float[] height = new float[Samples + 1];
                float ground = float.MaxValue;
                int apexIndex = 0;

                for (int i = 0; i <= Samples; i++)
                {
                    clip.SampleAnimation(temp, clip.length * i / Samples);
                    height[i] = Mathf.Min(left.position.y, right.position.y);
                    ground = Mathf.Min(ground, height[i]);
                }

                for (int i = 1; i <= Samples; i++)
                {
                    if (height[i] > height[apexIndex]) apexIndex = i;
                }

                int leaveIndex = -1;
                for (int i = 0; i <= Samples; i++)
                {
                    if (height[i] > ground + AirHeight)
                    {
                        leaveIndex = i;
                        break;
                    }
                }

                int landIndex = -1;
                for (int i = apexIndex; i <= Samples; i++)
                {
                    if (height[i] <= ground + AirHeight)
                    {
                        landIndex = i;
                        break;
                    }
                }

                if (leaveIndex < 0 || apexIndex <= leaveIndex || landIndex <= apexIndex) throw new System.InvalidOperationException($"pulo sem fase de ar reconhecível (saída {leaveIndex}, ápice {apexIndex}, pouso {landIndex})");

                JumpPhases phases = new JumpPhases
                {
                    leave = (float)leaveIndex / Samples,
                    apex = (float)apexIndex / Samples,
                    land = (float)landIndex / Samples,
                    clipLength = clip.length
                };

                Debug.Log($"Clipe de pulo ({clip.length:0.00} s): pés saem em {phases.leave:0.00}, ponto mais alto em {phases.apex:0.00}, tocam o chão em {phases.land:0.00}.");
                return phases;
            }
            catch (System.Exception e)
            {
                Debug.LogWarning($"Não consegui medir as fases do pulo ({e.Message}); usando valores típicos (saída 0,30 / ápice 0,50 / pouso 0,75).");
                return fallback;
            }
            finally
            {
                if (temp != null) Object.DestroyImmediate(temp);
            }
        }

        /// <summary>
        /// Janela do impacto de um golpe (fração 0..1 do clipe): o trecho em que a mão ou o pé que golpeia (o mais rápido em relação ao
        /// quadril) passa de 50% da velocidade de pico até cair abaixo de 35% dela. Depois disso o golpe está voltando: é a recuperação.
        /// </summary>
        // feetOnly: só os pés contam (pisão: os braços balançam, mas quem golpeia é o pé).
        private static Vector2 MeasureStrikeWindow(GameObject modelAsset, AnimationClip clip, string label, Vector2 fallback, HumanBodyBones fallbackLimb, out HumanBodyBones strikingLimb, bool feetOnly = false)
        {
            strikingLimb = fallbackLimb;
            const int Samples = 90;
            HumanBodyBones[] limbs = feetOnly
                ? new[] { HumanBodyBones.LeftFoot, HumanBodyBones.RightFoot }
                : new[] { HumanBodyBones.LeftHand, HumanBodyBones.RightHand, HumanBodyBones.LeftFoot, HumanBodyBones.RightFoot };
            string[] limbNames = feetOnly ? new[] { "pé esquerdo", "pé direito" } : new[] { "mão esquerda", "mão direita", "pé esquerdo", "pé direito" };

            GameObject temp = null;
            try
            {
                temp = (GameObject)Object.Instantiate(modelAsset);
                temp.hideFlags = HideFlags.HideAndDontSave;

                Animator probe = temp.GetComponent<Animator>();
                if (probe == null || !probe.isHuman) throw new System.InvalidOperationException("modelo sem Animator humanoide");

                Transform hips = probe.GetBoneTransform(HumanBodyBones.Hips);
                Transform[] bones = new Transform[limbs.Length];
                for (int b = 0; b < limbs.Length; b++)
                {
                    bones[b] = probe.GetBoneTransform(limbs[b]);
                    if (bones[b] == null || hips == null) throw new System.InvalidOperationException("ossos não encontrados");
                }

                Vector3[,] position = new Vector3[limbs.Length, Samples + 1];
                for (int i = 0; i <= Samples; i++)
                {
                    temp.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                    clip.SampleAnimation(temp, clip.length * i / Samples);
                    Vector3 hipsLocal = temp.transform.InverseTransformPoint(hips.position);
                    for (int b = 0; b < limbs.Length; b++) position[b, i] = temp.transform.InverseTransformPoint(bones[b].position) - hipsLocal;
                }

                float dt = clip.length / Samples;
                float Speed(int bone, int i) => (position[bone, i] - position[bone, i - 1]).magnitude / dt;

                int limb = -1;
                int peak = -1;
                float peakSpeed = 0f;
                for (int b = 0; b < limbs.Length; b++)
                {
                    for (int i = 1; i <= Samples; i++)
                    {
                        float speed = Speed(b, i);
                        if (speed <= peakSpeed) continue;
                        peakSpeed = speed;
                        peak = i;
                        limb = b;
                    }
                }

                if (peakSpeed < 1f) throw new System.InvalidOperationException($"sem movimento rápido de mão ou pé (pico {peakSpeed:0.0} m/s)");

                int start = peak;
                while (start > 1 && Speed(limb, start - 1) >= 0.5f * peakSpeed) start--;

                int end = peak;
                while (end < Samples && Speed(limb, end + 1) >= 0.35f * peakSpeed) end++;

                Vector2 window = new Vector2((start - 1f) / Samples, (float)end / Samples);
                strikingLimb = limbs[limb];
                Debug.Log($"Golpe {label}: impacto de {window.x:0.00} a {window.y:0.00} do clipe ({limbNames[limb]}, pico {peakSpeed:0.0} m/s na escala 1); recuperação cancelável a partir de {window.y:0.00}.");
                return window;
            }
            catch (System.Exception e)
            {
                Debug.LogWarning($"Não consegui medir o impacto do {label} ({e.Message}); usando {fallback.x:0.00} a {fallback.y:0.00}.");
                return fallback;
            }
            finally
            {
                if (temp != null) Object.DestroyImmediate(temp);
            }
        }

        /// <summary>
        /// Alcance de um golpe: onde o membro que golpeia está no ponto <paramref name="phase"/> do clipe, em relação ao Player no COMEÇO do
        /// golpe (x = direita, y = frente; m na escala do Player). Inclui o avanço do próprio clipe: se a pose já anda (deslocamento na
        /// pose, como o gancho), vale a pose; se o avanço virou curva que move a cápsula (uppercut, pisão), soma a curva. Qual dos dois vale
        /// é decidido comparando o quanto o quadril anda na pose com o fim da curva (o Console mostra).
        /// </summary>
        private static Vector2 MeasureStrikeReach(GameObject modelAsset, AnimationClip clip, string label, HumanBodyBones limb, float phase,
            AnimationCurve travelX, AnimationCurve travelZ, Vector2 fallback)
        {
            GameObject temp = null;
            try
            {
                temp = (GameObject)Object.Instantiate(modelAsset);
                temp.hideFlags = HideFlags.HideAndDontSave;

                Animator probe = temp.GetComponent<Animator>();
                if (probe == null || !probe.isHuman) throw new System.InvalidOperationException("modelo sem Animator humanoide");

                Transform hips = probe.GetBoneTransform(HumanBodyBones.Hips);
                Transform bone = probe.GetBoneTransform(limb);
                if (hips == null || bone == null) throw new System.InvalidOperationException("ossos não encontrados");

                Vector3 Sample(float t, Transform target)
                {
                    temp.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                    clip.SampleAnimation(temp, Mathf.Clamp01(t) * clip.length);
                    return temp.transform.InverseTransformPoint(target.position);
                }

                Vector3 hipsStart = Sample(0f, hips);
                Vector3 hipsEnd = Sample(1f, hips);
                Vector3 limbAt = Sample(phase, bone);

                bool hasCurve = travelX != null && travelZ != null && travelX.length >= 2 && travelZ.length >= 2;
                Vector2 curveEnd = hasCurve ? new Vector2(travelX.Evaluate(1f), travelZ.Evaluate(1f)) : Vector2.zero;
                Vector2 poseEnd = new Vector2(hipsEnd.x - hipsStart.x, hipsEnd.z - hipsStart.z) * PlayerScale;

                // A curva só soma se a pose NÃO anda junto (senão o avanço contaria duas vezes).
                bool addCurve = hasCurve && curveEnd.magnitude > 0.05f && (poseEnd - curveEnd).magnitude > 0.5f * curveEnd.magnitude;
                Vector2 reach = new Vector2(limbAt.x, limbAt.z) * PlayerScale;
                if (addCurve) reach += new Vector2(travelX.Evaluate(phase), travelZ.Evaluate(phase));

                if (reach.y < 0.2f) throw new System.InvalidOperationException($"membro atrás do corpo no impacto ({reach.y:0.00} m)");

                Debug.Log($"Golpe {label}: alcance no impacto ({phase:0.00} do clipe) = {reach.x:0.00} m para o lado, {reach.y:0.00} m à frente" +
                          $" ({(addCurve ? "pose + avanço da curva" : "pose")}).");
                return reach;
            }
            catch (System.Exception e)
            {
                Debug.LogWarning($"Não consegui medir o alcance do {label} ({e.Message}); usando {fallback.x:0.00} / {fallback.y:0.00} m.");
                return fallback;
            }
            finally
            {
                if (temp != null) Object.DestroyImmediate(temp);
            }
        }


        // ---------------------------------------------------------------------------------------------------------------
        // Machado
        // ---------------------------------------------------------------------------------------------------------------

        // Clipes do pacote do machado (esqueleto do Player sem malha: o Avatar do Player serve). Faltando arquivos, o machado fica sem a parte.
        private static void LoadAxeClips(ref ActionClips clips)
        {
            if (!AssetDatabase.IsValidFolder(AxePackFolder))
            {
                Debug.LogWarning($"'{AxePackFolder}' não encontrado: sem golpes e poses do machado.");
                return;
            }

            AnimationClip Load(string file, bool loop)
            {
                string path = $"{AxePackFolder}/{file}.fbx";
                if (AssetImporter.GetAtPath(path) == null)
                {
                    Debug.LogWarning($"Machado: '{path}' não encontrado.");
                    return null;
                }

                return EnsureMixamoClip(path, loop);
            }

            AnimationClip[] attacks = new AnimationClip[AxeAttackFiles.Length];
            bool all = true;
            for (int i = 0; i < attacks.Length; i++)
            {
                attacks[i] = Load(AxeAttackFiles[i], false);
                all &= attacks[i] != null;
            }

            clips.axe = all ? attacks : null;
            clips.axeIdle = Load(AxeIdleFile, true);
            clips.axeWalk = Load(AxeWalkFile, true);
            clips.axeRun = Load(AxeRunFile, true);
            clips.axeHolster = Load(AxeHolsterFile, false);
        }

        private static PlayerActions.MeleeAttack[] MeasureAxeAttacks(GameObject modelAsset, AnimationClip[] clips)
        {
            PlayerActions.MeleeAttack[] result = new PlayerActions.MeleeAttack[clips.Length];
            for (int i = 0; i < clips.Length; i++)
            {
                string label = $"machado {i + 1}";
                Vector2 window = MeasureStrikeWindow(modelAsset, clips[i], label, new Vector2(0.3f, 0.5f), HumanBodyBones.RightHand, out HumanBodyBones limb);
                if (limb != HumanBodyBones.RightHand) Debug.Log($"Golpe {label}: o membro mais rápido não é a mão direita ({limb}); o acerto segue a lâmina do machado mesmo assim.");

                MeasureActionTravel(modelAsset, clips[i], label, out AnimationCurve travelX, out AnimationCurve travelZ);
                Vector2 reach = MeasureStrikeReach(modelAsset, clips[i], label, HumanBodyBones.RightHand, (window.x + window.y) * 0.5f, travelX, travelZ, new Vector2(0.3f, 1.2f));

                result[i] = new PlayerActions.MeleeAttack
                {
                    seconds = clips[i].length / AttackSpeed(clips[i], AxeTargetSeconds[i]),
                    hitWindow = window,
                    damage = AxeDamage[i],
                    reach = reach,
                    travelX = travelX,
                    travelZ = travelZ
                };
            }

            return result;
        }

        private struct HolsterData
        {
            public bool measured;
            public float release;
            public Vector3 handPosition;
            public Quaternion handRotation;
        }

        /// <summary>
        /// Guardar o machado (Standing Disarm Over Shoulder): o ponto em que a mão o deixa nas costas = a mão PARADA mais atrás do corpo
        /// (no meio do clipe), e a pose da mão nesse ponto no osso das costas (UpperChest; sem ele, Chest/Spine), na escala 1. O machado
        /// guardado fica exatamente ali, e ao sacar (clipe de trás para frente) a mão o pega no mesmo ponto.
        /// </summary>
        private static HolsterData MeasureHolster(GameObject modelAsset, AnimationClip clip)
        {
            const int Samples = 90;
            HolsterData fallback = new HolsterData { measured = false, release = 0.55f, handRotation = Quaternion.identity };

            GameObject temp = null;
            try
            {
                temp = (GameObject)Object.Instantiate(modelAsset);
                temp.hideFlags = HideFlags.HideAndDontSave;

                Animator probe = temp.GetComponent<Animator>();
                if (probe == null || !probe.isHuman) throw new System.InvalidOperationException("modelo sem Animator humanoide");

                Transform hand = probe.GetBoneTransform(HumanBodyBones.RightHand);
                Transform back = probe.GetBoneTransform(HumanBodyBones.UpperChest);
                if (back == null) back = probe.GetBoneTransform(HumanBodyBones.Chest);
                if (back == null) back = probe.GetBoneTransform(HumanBodyBones.Spine);
                if (hand == null || back == null) throw new System.InvalidOperationException("ossos não encontrados");

                Vector3[] local = new Vector3[Samples + 1];
                float[] behind = new float[Samples + 1];
                for (int i = 0; i <= Samples; i++)
                {
                    temp.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                    clip.SampleAnimation(temp, clip.length * i / Samples);
                    local[i] = Quaternion.Inverse(back.rotation) * (hand.position - back.position);
                    behind[i] = temp.transform.InverseTransformDirection(hand.position - back.position).z;
                }

                int from = Mathf.RoundToInt(Samples * 0.2f), to = Mathf.RoundToInt(Samples * 0.85f);
                float zMin = float.MaxValue, zMax = float.MinValue;
                for (int i = from; i <= to; i++)
                {
                    zMin = Mathf.Min(zMin, behind[i]);
                    zMax = Mathf.Max(zMax, behind[i]);
                }

                float limit = zMin + 0.25f * (zMax - zMin);
                int best = -1;
                float bestSpeed = float.MaxValue;
                for (int i = Mathf.Max(1, from); i <= Mathf.Min(Samples - 1, to); i++)
                {
                    if (behind[i] > limit) continue;
                    float speed = (local[i + 1] - local[i - 1]).magnitude;
                    if (speed >= bestSpeed) continue;
                    bestSpeed = speed;
                    best = i;
                }

                if (best < 0) throw new System.InvalidOperationException("a mão não passa atrás do corpo");

                temp.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                clip.SampleAnimation(temp, clip.length * best / Samples);

                HolsterData data = new HolsterData
                {
                    measured = true,
                    release = (float)best / Samples,
                    handPosition = Quaternion.Inverse(back.rotation) * (hand.position - back.position),
                    handRotation = Quaternion.Inverse(back.rotation) * hand.rotation
                };

                Debug.Log($"Machado, guardar/sacar ({clip.length:0.00} s): a mão deixa/pega o machado nas costas em {data.release:0.00} do clipe " +
                          $"(mão {behind[best] * PlayerScale:0.00} m atrás do peito).");
                return data;
            }
            catch (System.Exception e)
            {
                Debug.LogWarning($"Não consegui medir o ponto de guardar o machado ({e.Message}); usando 0,55 do clipe e uma posição aproximada nas costas.");
                return fallback;
            }
            finally
            {
                if (temp != null) Object.DestroyImmediate(temp);
            }
        }

        private static AvatarMask EnsureMask(string path, params AvatarMaskBodyPart[] parts)
        {
            AvatarMask mask = AssetDatabase.LoadAssetAtPath<AvatarMask>(path);
            bool created = mask == null;
            if (created) mask = new AvatarMask();

            for (int i = 0; i < (int)AvatarMaskBodyPart.LastBodyPart; i++) mask.SetHumanoidBodyPartActive((AvatarMaskBodyPart)i, false);
            foreach (AvatarMaskBodyPart part in parts) mask.SetHumanoidBodyPartActive(part, true);

            if (created) AssetDatabase.CreateAsset(mask, path);
            else EditorUtility.SetDirty(mask);
            return mask;
        }

        private static int AddOverrideLayer(AnimatorController controller, string name, AvatarMask mask)
        {
            controller.AddLayer(name);
            AnimatorControllerLayer[] layers = controller.layers;
            int index = layers.Length - 1;
            layers[index].defaultWeight = 0f;
            layers[index].avatarMask = mask;
            layers[index].blendingMode = AnimatorLayerBlendingMode.Override;
            controller.layers = layers;
            return index;
        }

        /// <summary>
        /// Camadas do machado. "ArmedArm" (só braço e mão direitos): segura o machado parado, andando e correndo (mistura pela marcha, no
        /// ritmo dos passos), por cima da locomoção de sempre; as pernas e o braço esquerdo seguem a base. "UpperBody" (tronco, cabeça e
        /// braços): sacar e guardar, com o ponto do clipe vindo de UpperPhase (sacar = de trás para frente), então dá para andar enquanto
        /// isso. A ordem importa: a de cima sobrepõe a de baixo.
        /// </summary>
        private static void BuildWeaponLayers(AnimatorController controller, ActionClips clips)
        {
            if (clips.axeIdle != null && clips.axeWalk != null && clips.axeRun != null)
            {
                AvatarMask arm = EnsureMask(ArmMaskPath, AvatarMaskBodyPart.RightArm, AvatarMaskBodyPart.RightFingers);
                int index = AddOverrideLayer(controller, PlayerWeapon.ArmLayerName, arm);

                AnimatorState carry = controller.CreateBlendTreeInController("ArmedCarry", out BlendTree tree, index);
                tree.blendType = BlendTreeType.Simple1D;
                tree.blendParameter = "Gait";
                tree.useAutomaticThresholds = false;
                tree.AddChild(clips.axeIdle, 0f);
                tree.AddChild(clips.axeWalk, 1f);
                tree.AddChild(clips.axeRun, 2f);
                carry.speedParameterActive = true;
                carry.speedParameter = "AnimSpeed";
            }
            else if (clips.axe != null)
            {
                Debug.LogWarning("Machado: faltam as poses parado/andando/correndo; armado, o braço segue a locomoção normal.");
            }

            if (clips.axeHolster != null)
            {
                AvatarMask upper = EnsureMask(UpperMaskPath, AvatarMaskBodyPart.Body, AvatarMaskBodyPart.Head, AvatarMaskBodyPart.LeftArm,
                    AvatarMaskBodyPart.RightArm, AvatarMaskBodyPart.LeftFingers, AvatarMaskBodyPart.RightFingers);
                int index = AddOverrideLayer(controller, PlayerWeapon.UpperLayerName, upper);

                AnimatorState action = controller.layers[index].stateMachine.AddState("UpperAction");
                action.motion = clips.axeHolster;
                action.timeParameterActive = true;
                action.timeParameter = "UpperPhase";
            }
        }

        private static void ApplyWeapon(Transform player, Animator animator, ActionClips clips, HolsterData holster)
        {
            GameObject axePrefab = AxeBuilder.Build();
            if (axePrefab == null)
            {
                Debug.LogWarning("Machado: prefab não criado; o Player fica sem arma.");
                return;
            }

            PlayerWeapon weapon = GetOrAdd<PlayerWeapon>(player);
            SerializedObject so = new SerializedObject(weapon);
            so.FindProperty("animator").objectReferenceValue = animator;
            so.FindProperty("axePrefab").objectReferenceValue = axePrefab;
            if (clips.axeHolster != null)
            {
                float speed = Mathf.Clamp(clips.axeHolster.length / HolsterTargetSeconds, MinAttackSpeed, MaxAttackSpeed);
                so.FindProperty("holsterSeconds").floatValue = clips.axeHolster.length / speed;
            }

            so.FindProperty("gripOffset").vector3Value = AxeGripOffset;
            so.FindProperty("gripEuler").vector3Value = AxeGripEuler;
            so.FindProperty("holsterOffset").vector3Value = AxeHolsterOffset;
            so.FindProperty("holsterEuler").vector3Value = AxeHolsterEuler;
            so.FindProperty("holsterReleasePhase").floatValue = holster.measured ? holster.release : 0.55f;
            so.FindProperty("hasHolsterPose").boolValue = holster.measured;
            if (holster.measured)
            {
                so.FindProperty("holsterHandPosition").vector3Value = holster.handPosition;
                so.FindProperty("holsterHandRotation").quaternionValue = holster.handRotation;
            }

            so.ApplyModifiedPropertiesWithoutUndo();
        }


        private struct RollData
        {
            public float impact;
            public float exit;
            public AnimationCurve distance;
            public float naturalSpeed;
        }

        /// <summary>
        /// Mede o Falling To Roll: quando o corpo toca o chão (pés que estavam no ar chegam ao chão; sem isso, a descida mais rápida do
        /// quadril), quando fica de pé de novo (quadril volta a 85% da altura final depois do ponto mais baixo) e quantos metros o corpo
        /// avança ao longo do clipe (curva RootT do humanoide = centro do corpo, em unidades do avatar). Tudo já na escala do Player.
        /// </summary>
        private static RollData MeasureRoll(GameObject modelAsset, AnimationClip clip)
        {
            RollData fallback = new RollData { impact = 0.25f, exit = 0.85f, distance = null, naturalSpeed = 4f };
            const int Samples = 90;

            GameObject temp = null;
            try
            {
                temp = (GameObject)Object.Instantiate(modelAsset);
                temp.hideFlags = HideFlags.HideAndDontSave;

                Animator probe = temp.GetComponent<Animator>();
                if (probe == null || !probe.isHuman) throw new System.InvalidOperationException("modelo sem Animator humanoide");

                Transform hips = probe.GetBoneTransform(HumanBodyBones.Hips);
                Transform left = probe.GetBoneTransform(HumanBodyBones.LeftFoot);
                Transform right = probe.GetBoneTransform(HumanBodyBones.RightFoot);
                if (hips == null || left == null || right == null) throw new System.InvalidOperationException("ossos não encontrados");

                float[] hipsY = new float[Samples + 1];
                float[] feetY = new float[Samples + 1];
                for (int i = 0; i <= Samples; i++)
                {
                    temp.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                    clip.SampleAnimation(temp, clip.length * i / Samples);
                    hipsY[i] = temp.transform.InverseTransformPoint(hips.position).y;
                    feetY[i] = Mathf.Min(temp.transform.InverseTransformPoint(left.position).y, temp.transform.InverseTransformPoint(right.position).y);
                }

                // Chão = pé mais baixo no fim do clipe (de pé).
                float ground = float.MaxValue;
                for (int i = Mathf.FloorToInt(Samples * 0.85f); i <= Samples; i++) ground = Mathf.Min(ground, feetY[i]);

                int impact = -1;
                bool wasAir = false;
                for (int i = 0; i <= Samples / 2; i++)
                {
                    if (feetY[i] > ground + 0.15f) wasAir = true;
                    else if (wasAir && feetY[i] <= ground + 0.06f)
                    {
                        impact = i;
                        break;
                    }
                }

                string impactSource = "pés";
                if (impact < 0)
                {
                    impactSource = "quadril";
                    impact = 1;
                    for (int i = 2; i <= Samples / 2; i++)
                    {
                        if (hipsY[i] - hipsY[i - 1] < hipsY[impact] - hipsY[impact - 1]) impact = i;
                    }
                }

                int lowest = impact;
                for (int i = impact; i <= Samples; i++)
                {
                    if (hipsY[i] < hipsY[lowest]) lowest = i;
                }

                float standY = hipsY[Samples];
                int exit = Samples;
                for (int i = lowest; i <= Samples; i++)
                {
                    if (hipsY[i] >= hipsY[lowest] + 0.85f * (standY - hipsY[lowest]))
                    {
                        exit = i;
                        break;
                    }
                }

                RollData data = new RollData
                {
                    impact = (float)impact / Samples,
                    exit = Mathf.Clamp((float)exit / Samples, (float)impact / Samples + 0.1f, 0.97f)
                };


                data.distance = MeasureRollDistance(clip, probe, data, out data.naturalSpeed, out float angle);
                if (data.distance == null)
                {
                    data.naturalSpeed = fallback.naturalSpeed;
                    Debug.LogWarning("Falling To Roll parece In Place (o corpo não avança no clipe): a rolagem vai usar o embalo do pouso. Para ela acompanhar a animação, baixe do Mixamo SEM marcar \"In Place\".");
                }
                else if (angle > 30f)
                {
                    Debug.LogWarning($"Falling To Roll avança {angle:0} graus para o lado da frente do personagem: a rolagem vai na direção do corpo e pode parecer torta.");
                }

                Debug.Log($"Falling To Roll ({clip.length:0.00} s): toca o chão em {data.impact:0.00} (por {impactSource}), fica de pé em {data.exit:0.00}; " +
                          $"rolagem a {data.naturalSpeed:0.0} m/s no ritmo do clipe (escala {PlayerScale}).");
                return data;
            }
            catch (System.Exception e)
            {
                Debug.LogWarning($"Não consegui medir o Falling To Roll ({e.Message}); usando toque 0,25, de pé 0,85 e o embalo do pouso.");
                return fallback;
            }
            finally
            {
                if (temp != null) Object.DestroyImmediate(temp);
            }
        }

        /// <summary>
        /// Deslocamento do corpo ao longo de um golpe (curva RootT do humanoide = centro do corpo): x = para a direita, z = para a frente do
        /// personagem no início do clipe, em metros na escala do Player, em função do ponto do clipe (0 a 1), a partir do início. O
        /// PlayerActions move a cápsula por essa curva no ponto em que a animação está. Curvas vazias = clipe sem deslocamento.
        /// </summary>
        private static void MeasureActionTravel(GameObject modelAsset, AnimationClip clip, string label, out AnimationCurve travelX, out AnimationCurve travelZ)
        {
            const int Samples = 60;
            travelX = new AnimationCurve();
            travelZ = new AnimationCurve();

            AnimationCurve rootX = AnimationUtility.GetEditorCurve(clip, EditorCurveBinding.FloatCurve(string.Empty, typeof(Animator), "RootT.x"));
            AnimationCurve rootZ = AnimationUtility.GetEditorCurve(clip, EditorCurveBinding.FloatCurve(string.Empty, typeof(Animator), "RootT.z"));
            if (rootX == null || rootZ == null || clip.length <= 0.01f)
            {
                Debug.LogWarning($"Golpe {label}: sem curva de deslocamento no clipe; o corpo fica no lugar.");
                return;
            }

            // Unidades do avatar -> metros na escala 1 (como na rolagem).
            float humanScale = 1f;
            GameObject temp = null;
            try
            {
                temp = (GameObject)Object.Instantiate(modelAsset);
                temp.hideFlags = HideFlags.HideAndDontSave;
                Animator probe = temp.GetComponent<Animator>();
                if (probe != null && probe.isHuman) humanScale = probe.humanScale;
            }
            finally
            {
                if (temp != null) Object.DestroyImmediate(temp);
            }

            if (humanScale < 0.5f || humanScale > 2f) humanScale = 1f;

            float scale = humanScale * PlayerScale;
            float x0 = rootX.Evaluate(0f);
            float z0 = rootZ.Evaluate(0f);
            Keyframe[] keysX = new Keyframe[Samples + 1];
            Keyframe[] keysZ = new Keyframe[Samples + 1];
            float farthest = 0f;
            for (int i = 0; i <= Samples; i++)
            {
                float phase = (float)i / Samples;
                float t = phase * clip.length;
                keysX[i] = new Keyframe(phase, (rootX.Evaluate(t) - x0) * scale);
                keysZ[i] = new Keyframe(phase, (rootZ.Evaluate(t) - z0) * scale);
                farthest = Mathf.Max(farthest, new Vector2(keysX[i].value, keysZ[i].value).magnitude);
            }

            // Tangentes lineares: entre amostras o avanço é constante, sem "ondas" da interpolação.
            SetLinearTangents(keysX);
            SetLinearTangents(keysZ);
            travelX = new AnimationCurve(keysX);
            travelZ = new AnimationCurve(keysZ);

            Vector2 end = new Vector2(keysX[Samples].value, keysZ[Samples].value);
            Debug.Log($"Golpe {label}: o corpo vai até {farthest:0.00} m do ponto de partida e termina a {end.magnitude:0.00} m " +
                      $"({end.y:0.00} m para a frente, {end.x:0.00} m para o lado); a cápsula do Player acompanha (sem voltar ao início).");
        }

        private static void SetLinearTangents(Keyframe[] keys)
        {
            for (int i = 0; i < keys.Length; i++)
            {
                float slopeIn = i > 0 ? (keys[i].value - keys[i - 1].value) / (keys[i].time - keys[i - 1].time) : 0f;
                float slopeOut = i < keys.Length - 1 ? (keys[i + 1].value - keys[i].value) / (keys[i + 1].time - keys[i].time) : 0f;
                keys[i].inTangent = slopeIn;
                keys[i].outTangent = slopeOut;
            }
        }

        // Altura (m, escala 1, acima da origem do modelo) do quadril num ponto (0..1) de um clipe. 1 m se não der para medir.
        private static float MeasureHips(GameObject modelAsset, AnimationClip clip, float phase)
        {
            if (clip == null) return 1f;

            GameObject temp = null;
            try
            {
                temp = (GameObject)Object.Instantiate(modelAsset);
                temp.hideFlags = HideFlags.HideAndDontSave;

                Animator probe = temp.GetComponent<Animator>();
                Transform hips = probe != null && probe.isHuman ? probe.GetBoneTransform(HumanBodyBones.Hips) : null;
                if (hips == null) throw new System.InvalidOperationException("quadril não encontrado");

                temp.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                clip.SampleAnimation(temp, clip.length * phase);
                return temp.transform.InverseTransformPoint(hips.position).y;
            }
            catch (System.Exception e)
            {
                Debug.LogWarning($"Não consegui medir o quadril em '{clip.name}' ({e.Message}).");
                return 1f;
            }
            finally
            {
                if (temp != null) Object.DestroyImmediate(temp);
            }
        }

        // Curva (ponto 0..1 do clipe -> metros para a frente, já na escala do Player, nunca recuando) a partir da posição do centro do corpo
        // (RootT) no clipe. Null se o corpo não avança (clipe In Place) ou se o clipe não tem essas curvas.
        private static AnimationCurve MeasureRollDistance(AnimationClip clip, Animator probe, RollData data, out float naturalSpeed, out float angle)
        {
            const int Samples = 90;
            naturalSpeed = 0f;
            angle = 0f;

            AnimationCurve rootX = AnimationUtility.GetEditorCurve(clip, EditorCurveBinding.FloatCurve(string.Empty, typeof(Animator), "RootT.x"));
            AnimationCurve rootZ = AnimationUtility.GetEditorCurve(clip, EditorCurveBinding.FloatCurve(string.Empty, typeof(Animator), "RootT.z"));
            if (rootX == null || rootZ == null) return null;

            // Unidades do avatar -> metros na escala 1. Um valor fora do comum indica avatar ainda não inicializado: vale 1.
            float humanScale = probe.humanScale;
            if (humanScale < 0.5f || humanScale > 2f) humanScale = 1f;

            Vector2 At(float phase) => new Vector2(rootX.Evaluate(phase * clip.length), rootZ.Evaluate(phase * clip.length));

            Vector2 travel = At(data.exit) - At(data.impact);
            if (travel.magnitude * humanScale < 0.15f) return null;

            Vector2 direction = travel.normalized;
            angle = Vector2.Angle(direction, Vector2.up);

            Vector2 origin = At(0f);
            Keyframe[] keys = new Keyframe[Samples + 1];
            float previous = 0f;
            for (int i = 0; i <= Samples; i++)
            {
                float phase = (float)i / Samples;
                float meters = Vector2.Dot(At(phase) - origin, direction) * humanScale * PlayerScale;
                previous = Mathf.Max(previous, meters);
                keys[i] = new Keyframe(phase, previous);
            }

            // Tangentes lineares: entre amostras o avanço é constante, sem "ondas" da interpolação.
            for (int i = 0; i <= Samples; i++)
            {
                float slopeIn = i > 0 ? (keys[i].value - keys[i - 1].value) / (keys[i].time - keys[i - 1].time) : 0f;
                float slopeOut = i < Samples ? (keys[i + 1].value - keys[i].value) / (keys[i + 1].time - keys[i].time) : 0f;
                keys[i].inTangent = slopeIn;
                keys[i].outTangent = slopeOut;
            }

            AnimationCurve curve = new AnimationCurve(keys);
            float rolled = curve.Evaluate(data.exit) - curve.Evaluate(data.impact);
            naturalSpeed = rolled / Mathf.Max(0.05f, (data.exit - data.impact) * clip.length);
            return curve;
        }

        private static AnimationClip FindClipByName(string fbxPath, string clipName)
        {
            foreach (Object asset in AssetDatabase.LoadAllAssetsAtPath(fbxPath))
            {
                if (asset is AnimationClip clip && clip.name == clipName) return clip;
            }

            return null;
        }

        private static AnimationClip FindClip(string fbxPath)
        {
            foreach (Object asset in AssetDatabase.LoadAllAssetsAtPath(fbxPath))
            {
                // O FBX também traz clipes "__preview__" internos do Unity.
                if (asset is AnimationClip clip && !clip.name.StartsWith("__preview__")) return clip;
            }

            return null;
        }

        private static Avatar LoadAvatar(string fbxPath)
        {
            foreach (Object asset in AssetDatabase.LoadAllAssetsAtPath(fbxPath))
            {
                if (asset is Avatar avatar) return avatar;
            }

            return null;
        }

        // A cápsula do Player tinha malha e renderizador só para aparecer; o CharacterController continua.
        private static void RemoveCapsuleVisual(Transform player)
        {
            MeshRenderer meshRenderer = player.GetComponent<MeshRenderer>();
            if (meshRenderer != null) Undo.DestroyObjectImmediate(meshRenderer);

            MeshFilter meshFilter = player.GetComponent<MeshFilter>();
            if (meshFilter != null) Undo.DestroyObjectImmediate(meshFilter);
        }

        // O modelo tem uma malha por peça (corpo, olhos, cílios, cabelo, roupas) e todas usam o mesmo material (atlas único).
        private static void ConfigureRenderers(GameObject model, Material material)
        {
            List<SkinnedMeshRenderer> renderers = new List<SkinnedMeshRenderer>(model.GetComponentsInChildren<SkinnedMeshRenderer>(true));

            foreach (SkinnedMeshRenderer renderer in renderers)
            {
                Material[] materials = new Material[Mathf.Max(1, renderer.sharedMaterials.Length)];
                for (int i = 0; i < materials.Length; i++) materials[i] = material;

                renderer.sharedMaterials = materials;
                renderer.updateWhenOffscreen = false;
                renderer.skinnedMotionVectors = false;
                renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
                renderer.receiveShadows = true;
                renderer.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
                renderer.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
            }

            Debug.Log($"Modelo do Player: {renderers.Count} malha(s) com o material do personagem.");
        }

        private static T GetOrAdd<T>(Transform target) where T : Component
        {
            T component = target.GetComponent<T>();
            return component != null ? component : Undo.AddComponent<T>(target.gameObject);
        }
    }
}
