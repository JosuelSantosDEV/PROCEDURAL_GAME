using PROCEDURAL_GAME.World;
using UnityEngine;
using UnityEngine.Rendering;

namespace PROCEDURAL_GAME.Player
{
    /// <summary>
    /// Machado do Player (1ª arma). Depois de pego no chão (botão PEGAR), fica NA MÃO (armado) ou NAS COSTAS (guardado); o botão Arma
    /// saca e guarda. Sacar e guardar usam o MESMO clipe (Mixamo "Standing Disarm Over Shoulder"): guardar toca para a frente, sacar toca
    /// de trás para frente, na camada "UpperBody" (tronco e braços: as pernas continuam andando). O ponto do clipe vem do parâmetro
    /// UpperPhase, calculado aqui (sem relógio do Animator), e no ponto MEDIDO em que a mão chega às costas (<see cref="holsterReleasePhase"/>,
    /// gravado pelo menu Setup Player Model) o machado troca de apoio (mão <-> costas), com uma mistura curta para não pular.
    /// Armado, a camada "ArmedArm" (só o braço e a mão direitos) segura o machado andando/correndo; golpes, coleta, reação, rolagem e
    /// natação desligam essa camada (o clipe deles mexe o braço). O machado não é filho de osso: a pose dele no mundo é calculada a cada
    /// LateUpdate a partir do osso (sem problemas de escala da hierarquia).
    /// </summary>
    // Depois do Animator (LateUpdate) e antes do PlayerActions (106), que usa a lâmina para acertar.
    [DefaultExecutionOrder(104)]
    [RequireComponent(typeof(PlayerMovement), typeof(PlayerInputReader))]
    public class PlayerWeapon : MonoBehaviour
    {
        public const string ArmLayerName = "ArmedArm";
        public const string UpperLayerName = "UpperBody";
        public const string BladeBaseName = "BladeBase";
        public const string BladeTipName = "BladeTip";

        private static readonly int UpperPhaseId = Animator.StringToHash("UpperPhase");
        private static readonly int CarryingId = Animator.StringToHash("Carrying");

        private enum Anchor
        {
            Ground,
            Hand,
            Back
        }

        [Tooltip("Animator do modelo. Se vazio, procura nos filhos.")]
        [SerializeField] private Animator animator;

        [Tooltip("Prefab do machado (Assets/Project/Weapons/Axe/Axe.prefab, criado pelo menu Setup Player Model / Weapons > Setup Axe).")]
        [SerializeField] private GameObject axePrefab;

        [Header("Sacar e guardar (gravado pelo menu Setup Player Model)")]
        [Tooltip("Duração (s) de sacar ou guardar na tela.")]
        [SerializeField, Min(0.1f)] private float holsterSeconds = 1.2f;

        [Tooltip("Ponto do clipe de guardar (0 a 1) em que a mão deixa o machado nas costas; ao sacar (clipe de trás para frente), é onde a mão o pega.")]
        [SerializeField, Range(0f, 1f)] private float holsterReleasePhase = 0.55f;

        [Tooltip("Pose da mão direita no osso das costas nesse ponto (m na escala 1 do modelo): o machado guardado fica exatamente onde a mão o deixa.")]
        [SerializeField] private Vector3 holsterHandPosition = new Vector3(0.05f, 0.15f, -0.12f);

        [SerializeField] private Quaternion holsterHandRotation = Quaternion.identity;

        [Tooltip("O menu mediu a pose acima (sem isso, o machado guardado usa uma posição aproximada nas costas).")]
        [SerializeField] private bool hasHolsterPose;

        [Header("Empunhadura (a base é medida nos nós dos dedos; isto é o ajuste fino, calibrável no painel DEV)")]
        [Tooltip("Deslocamento (m na escala 1) nos eixos do machado: x = lado, y = do cabo para a cabeça, z = para o gume.")]
        [SerializeField] private Vector3 gripOffset = new Vector3(-0.04f, 0f, 0.03f);

        [Tooltip("Giro extra (graus) nos eixos do machado. y = 180 vira o gume para o outro lado.")]
        [SerializeField] private Vector3 gripEuler = new Vector3(5f, 0f, 0f);

        [Header("Nas costas (ajuste fino; DEV calibra)")]
        [Tooltip("Deslocamento do machado guardado (m na escala 1) nos eixos do CORPO: x = direita, y = cima, z = frente.")]
        [SerializeField] private Vector3 holsterOffset = new Vector3(0.02f, 0.08f, -0.18f);

        [Tooltip("Giro extra do machado guardado (graus), nos eixos do machado.")]
        [SerializeField] private Vector3 holsterEuler = new Vector3(0f, -45f, 25f);

        [Header("Transições")]
        [SerializeField, Min(0.01f)] private float armLayerFade = 0.15f;
        [SerializeField, Min(0.01f)] private float upperLayerFade = 0.12f;

        [Tooltip("Tempo (s) da mistura quando o machado troca de apoio (mão <-> costas, chão -> mão): o que sobra da diferença entre as duas poses some sem salto.")]
        [SerializeField, Min(0f)] private float anchorBlendSeconds = 0.12f;

        [Header("Machado no chão")]
        [Tooltip("Põe um machado caído no chão perto do início (até existir a missão 'arma').")]
        [SerializeField] private bool placeAxeNearStart = true;

        [Tooltip("Onde (x, z do mundo) o machado fica caído. O início do Player é perto de (0, 0), numa área sem árvores.")]
        [SerializeField] private Vector2 startAxePosition = new Vector2(4f, 9f);

        [Tooltip("Distância (m, no plano) para o botão virar PEGAR.")]
        [SerializeField, Min(0.5f)] private float pickupReach = 3f;

        [Tooltip("Raio (m na escala 1) da lâmina para acertar: o golpe varre esta esfera entre a base e a ponta da cabeça do machado.")]
        [SerializeField, Min(0.01f)] private float bladeRadius = 0.12f;

        private PlayerMovement movement;
        private PlayerInputReader input;
        private WorldGenerator world;
        private Transform hand;
        private Transform back;
        private float modelScale = 1f;
        private int armLayer = -1;
        private int upperLayer = -1;
        private bool hasUpperPhase;
        private bool hasCarrying;

        // Base da empunhadura (no espaço da mão, m na escala 1), medida nos nós dos dedos.
        private Vector3 gripBasePosition;
        private Quaternion gripBaseRotation = Quaternion.identity;

        private GameObject axe;
        private Renderer[] axeRenderers = System.Array.Empty<Renderer>();
        private Transform bladeBase;
        private Transform bladeTip;
        private Anchor anchor = Anchor.Ground;
        private Vector3 groundPosition;
        private Quaternion groundRotation;

        // Troca de apoio: pose de onde o machado saiu, misturada até a do apoio novo.
        private Vector3 blendFromPosition;
        private Quaternion blendFromRotation;
        private float blendTime = -1f;

        // Sacar/guardar em curso.
        private bool transitioning;
        private bool drawing;
        private float transitionTime;

        private float armWeight;
        private float upperWeight;
        private bool shadowsOnly;

        /// <summary>Já pegou o machado.</summary>
        public bool HasAxe { get; private set; }

        /// <summary>Machado na mão e pronto (golpes de machado).</summary>
        public bool IsArmed => HasAxe && anchor == Anchor.Hand && !transitioning;

        /// <summary>Sacando ou guardando: não ataca até terminar.</summary>
        public bool IsBusy => transitioning;

        /// <summary>Onde o machado está caído no chão (pegar: o Player vira e leva a mão até ele).</summary>
        public Vector3 GroundPosition => groundPosition;

        /// <summary>Perto do machado caído (o botão de interação vira PEGAR).</summary>
        public bool CanPickUp => !HasAxe && axe != null && anchor == Anchor.Ground && FlatDistance(groundPosition, transform.position) <= pickupReach;

        /// <summary>Base e ponta da lâmina (no mundo, nesta pose) e o raio do acerto (m).</summary>
        public Vector3 BladeBase => bladeBase != null ? bladeBase.position : transform.position;
        public Vector3 BladeTip => bladeTip != null ? bladeTip.position : transform.position;
        public float BladeRadius => bladeRadius * modelScale;

        public Vector3 GripOffset
        {
            get => gripOffset;
            set => gripOffset = value;
        }

        public Vector3 GripEuler
        {
            get => gripEuler;
            set => gripEuler = value;
        }

        public Vector3 HolsterOffset
        {
            get => holsterOffset;
            set => holsterOffset = value;
        }

        public Vector3 HolsterEuler
        {
            get => holsterEuler;
            set => holsterEuler = value;
        }

        private void Awake()
        {
            movement = GetComponent<PlayerMovement>();
            input = GetComponent<PlayerInputReader>();
            if (animator == null) animator = GetComponentInChildren<Animator>();
            if (animator == null || !animator.isHuman) return;

            modelScale = Mathf.Max(0.01f, animator.transform.lossyScale.x);
            hand = animator.GetBoneTransform(HumanBodyBones.RightHand);
            back = animator.GetBoneTransform(HumanBodyBones.UpperChest);
            if (back == null) back = animator.GetBoneTransform(HumanBodyBones.Chest);
            if (back == null) back = animator.GetBoneTransform(HumanBodyBones.Spine);

            armLayer = animator.GetLayerIndex(ArmLayerName);
            upperLayer = animator.GetLayerIndex(UpperLayerName);
            hasUpperPhase = PlayerAnimator.HasParameter(animator, UpperPhaseId);
            hasCarrying = PlayerAnimator.HasParameter(animator, CarryingId);
            MeasureGripBase();
        }

        private void Start()
        {
            world = FindObjectOfType<WorldGenerator>();
            input.ShowWeapon(false, false);
            if (placeAxeNearStart && axePrefab != null && world != null && !HasAxe) PlaceOnGround(startAxePosition);
        }

        /// <summary>
        /// Base da empunhadura: o cabo passa pela linha dos nós dos dedos (do mínimo ao indicador = para a cabeça do machado), o gume
        /// aponta para onde os nós dos dedos apontam e o ponto de pegada fica no meio da palma. Medido uma vez: os nós dos dedos não mudam
        /// de lugar em relação à mão quando os dedos dobram.
        /// </summary>
        private void MeasureGripBase()
        {
            if (hand == null) return;

            Transform index = animator.GetBoneTransform(HumanBodyBones.RightIndexProximal);
            Transform little = animator.GetBoneTransform(HumanBodyBones.RightLittleProximal);
            Transform middle = animator.GetBoneTransform(HumanBodyBones.RightMiddleProximal);
            if (index == null || little == null || middle == null) return;

            Vector3 up = (index.position - little.position).normalized;
            Vector3 fingers = middle.position - hand.position;
            Vector3 forward = Vector3.ProjectOnPlane(fingers, up).normalized;
            if (up.sqrMagnitude < 0.5f || forward.sqrMagnitude < 0.5f) return;

            Vector3 grip = Vector3.Lerp(hand.position, middle.position, 0.55f);
            Quaternion inverse = Quaternion.Inverse(hand.rotation);
            gripBasePosition = inverse * (grip - hand.position) / modelScale;
            gripBaseRotation = inverse * Quaternion.LookRotation(forward, up);
        }

        private void Update()
        {
            // Machado nas costas: o idle de olhar para os lados (Bored) não entra. Na mão, entra normalmente (pedido do usuário).
            if (hasCarrying) animator.SetBool(CarryingId, HasAxe && anchor == Anchor.Back);
            if (!HasAxe || hand == null) return;

            // Na água o machado vai para as costas (sem animação): nadar com ele na mão não fica bom.
            if (movement.IsSwimming && (anchor == Anchor.Hand || transitioning))
            {
                transitioning = false;
                SetAnchor(Anchor.Back, false);
            }

            if (input.WeaponPressed) Toggle();

            UpdateTransition();
            UpdateLayers();
            input.ShowWeapon(anchor == Anchor.Hand, HasAxe);
        }

        private void LateUpdate()
        {
            if (axe == null) return;

            GetAnchorPose(anchor, out Vector3 position, out Quaternion rotation);

            if (blendTime >= 0f && anchorBlendSeconds > 0f)
            {
                blendTime += Time.deltaTime;
                float t = Mathf.SmoothStep(0f, 1f, blendTime / anchorBlendSeconds);
                position = Vector3.Lerp(blendFromPosition, position, t);
                rotation = Quaternion.Slerp(blendFromRotation, rotation, t);
                if (t >= 1f) blendTime = -1f;
            }

            axe.transform.SetPositionAndRotation(position, rotation);

            // 1ª pessoa: guardado nas costas, o cabo entraria na frente da câmera (perto do pescoço): fica só a sombra.
            bool hide = movement.FaceCamera && anchor == Anchor.Back;
            if (hide != shadowsOnly)
            {
                shadowsOnly = hide;
                foreach (Renderer r in axeRenderers) r.shadowCastingMode = hide ? ShadowCastingMode.ShadowsOnly : ShadowCastingMode.On;
            }
        }

        /// <summary>Saca (guardado) ou guarda (na mão). Não vale preso a uma ação, nadando ou rolando.</summary>
        public void Toggle()
        {
            if (!HasAxe || transitioning || movement.ActionLocked || movement.IsSwimming || movement.IsRolling) return;
            if (upperLayer < 0 || !hasUpperPhase)
            {
                // Sem a camada (controller antigo): troca na hora.
                SetAnchor(anchor == Anchor.Hand ? Anchor.Back : Anchor.Hand, true);
                return;
            }

            drawing = anchor != Anchor.Hand;
            transitioning = true;
            transitionTime = 0f;
            animator.SetFloat(UpperPhaseId, drawing ? 1f : 0f);
        }

        /// <summary>Pega o machado do chão: vai para a mão (armado), misturando da pose do chão.</summary>
        public void PickUp()
        {
            if (HasAxe || axe == null) return;

            HasAxe = true;
            SetAnchor(Anchor.Hand, true);
        }

        /// <summary>Ferramenta DEV / missões: dá o machado já guardado nas costas.</summary>
        public void GiveAxe()
        {
            if (HasAxe) return;
            if (axe == null) CreateAxe();
            if (axe == null) return;

            HasAxe = true;
            SetAnchor(Anchor.Back, false);
        }

        private void UpdateTransition()
        {
            if (!transitioning) return;

            transitionTime += Time.deltaTime;
            float progress = Mathf.Clamp01(transitionTime / holsterSeconds);
            float phase = drawing ? 1f - progress : progress;
            animator.SetFloat(UpperPhaseId, phase);

            // No ponto medido em que a mão está nas costas: guardando, solta; sacando, pega.
            if (drawing && anchor == Anchor.Back && phase <= holsterReleasePhase) SetAnchor(Anchor.Hand, true);
            else if (!drawing && anchor == Anchor.Hand && phase >= holsterReleasePhase) SetAnchor(Anchor.Back, true);

            if (progress >= 1f) transitioning = false;
        }

        private void UpdateLayers()
        {
            bool free = !movement.ActionLocked && !movement.IsRolling && !movement.IsSwimming;
            float armTarget = anchor == Anchor.Hand && free ? 1f : 0f;
            float upperTarget = transitioning && free ? 1f : 0f;

            armWeight = Mathf.MoveTowards(armWeight, armTarget, Time.deltaTime / armLayerFade);
            upperWeight = Mathf.MoveTowards(upperWeight, upperTarget, Time.deltaTime / upperLayerFade);
            if (armLayer >= 0) animator.SetLayerWeight(armLayer, armWeight);
            if (upperLayer >= 0) animator.SetLayerWeight(upperLayer, upperWeight);
        }

        private void SetAnchor(Anchor next, bool blend)
        {
            if (axe == null) return;

            if (blend && anchorBlendSeconds > 0f)
            {
                blendFromPosition = axe.transform.position;
                blendFromRotation = axe.transform.rotation;
                blendTime = 0f;
            }
            else
            {
                blendTime = -1f;
            }

            anchor = next;
        }

        // Pose do machado no mundo para cada apoio (o osso desta pose + a empunhadura, na escala do modelo).
        private void GetAnchorPose(Anchor which, out Vector3 position, out Quaternion rotation)
        {
            Quaternion grip = gripBaseRotation * Quaternion.Euler(gripEuler);
            Vector3 gripPosition = gripBasePosition + grip * gripOffset;

            switch (which)
            {
                case Anchor.Hand when hand != null:
                    position = hand.position + hand.rotation * (gripPosition * modelScale);
                    rotation = hand.rotation * grip;
                    return;

                case Anchor.Back when back != null:
                    if (hasHolsterPose)
                    {
                        // A mão no ponto medido do clipe + a empunhadura: o machado guardado fica onde a mão o deixou.
                        Vector3 local = holsterHandPosition + holsterHandRotation * gripPosition;
                        position = back.position + back.rotation * (local * modelScale);
                        rotation = back.rotation * holsterHandRotation * grip;
                    }
                    else
                    {
                        position = back.position + back.rotation * (new Vector3(0.05f, 0.1f, -0.15f) * modelScale);
                        rotation = back.rotation * Quaternion.Euler(0f, 0f, 160f);
                    }

                    // Ajuste fino: posição nos eixos do corpo, giro nos do machado.
                    position += transform.rotation * (holsterOffset * modelScale);
                    rotation *= Quaternion.Euler(holsterEuler);
                    return;

                default:
                    position = groundPosition;
                    rotation = groundRotation;
                    return;
            }
        }

        private void PlaceOnGround(Vector2 point)
        {
            CreateAxe();
            if (axe == null) return;

            // Deitado de lado (a face da cabeça no chão), um pouco acima do relevo.
            float height = world.GetHeight(point.x, point.y);
            groundPosition = new Vector3(point.x, height + 0.04f * modelScale, point.y);
            groundRotation = Quaternion.Euler(0f, 35f, 0f) * Quaternion.FromToRotation(Vector3.right, Vector3.up);
            anchor = Anchor.Ground;
            axe.transform.SetPositionAndRotation(groundPosition, groundRotation);
        }

        private void CreateAxe()
        {
            if (axe != null || axePrefab == null) return;

            axe = Instantiate(axePrefab, transform);
            axe.name = "Axe";
            axe.transform.localScale = Vector3.one * modelScale / Mathf.Max(0.0001f, transform.lossyScale.x);
            axeRenderers = axe.GetComponentsInChildren<Renderer>();
            bladeBase = axe.transform.Find(BladeBaseName);
            bladeTip = axe.transform.Find(BladeTipName);

            // Os golpes acertam pela lâmina (PlayerActions); o machado não colide com nada.
            foreach (Collider c in axe.GetComponentsInChildren<Collider>()) Destroy(c);
        }

        private static float FlatDistance(Vector3 a, Vector3 b)
        {
            a.y = 0f;
            b.y = 0f;
            return Vector3.Distance(a, b);
        }
    }
}
