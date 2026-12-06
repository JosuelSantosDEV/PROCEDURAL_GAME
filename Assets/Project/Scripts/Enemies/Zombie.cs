using System;
using PROCEDURAL_GAME.Core;
using PROCEDURAL_GAME.Effects;
using PROCEDURAL_GAME.Player;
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
    /// COMBATE (fase 3): tem <see cref="maxHealth"/> de vida; cada golpe do jogador (<see cref="ReceiveHit"/>) tira dano e faz ela reagir,
    /// sempre (só dois acertos a menos de <see cref="staggerCooldown"/> contam como uma reação). Os tapas do ataque acertam o jogador nas janelas medidas no clipe pelo menu (no ponto em que a animação está), se os nós dos dedos
    /// chegar perto do corpo dele (<see cref="swipeContactDistance"/>): dá para esquivar se afastando.
    /// DEVORAR (quando o tapa dela mata o jogador): termina o golpe, anda devagar até um ponto AO LADO do tronco do corpo caído (linha
    /// quadril-cabeça, do lado mais perto dela, recalculado enquanto o corpo cai), vira de frente para o peito e abaixa para devorar. Sem
    /// conseguir chegar em <see cref="feedTimeout"/>, devora de onde está (nunca trava).
    /// GIRO NO LUGAR: parada (ou com a direção pedida de lado/atrás), vira com os clipes Left/Right Turn no ritmo do giro do código.
    /// REAÇÕES INTERCALADAS: a cada reação alterna entre a reação curta e a QUEDA para trás (Roll Kicking → Stand Up).
    /// VIDA EXTRA: algumas zumbis (o EnemySpawner sorteia) "morrem", ficam caídas uns segundos e se levantam (Zombie Stand Up 2) com
    /// parte da vida. ENCAIXE NO CHÃO: no máximo <see cref="groundMaxSink"/> para dentro e o mínimo possível acima (ver FitToGround).
    /// PASSAGEM ENTRE POSES: clipes baixados com orientações diferentes (cair, levantar, morrer) fariam o corpo girar no fade; o menu mede
    /// o giro de cada passagem (<see cref="poseHandoffs"/>) e o objeto gira junto na hora da passagem (ver UpdatePoseHandoff); do chão
    /// para um levantar a passagem é corte seco e o objeto também é DESLOCADO para a pose nova ficar onde a antiga estava.
    /// ATAQUE: interrompido se o jogador sai do alcance antes de ser acertado (volta a perseguir); golpe recebido antes de ela acertar
    /// sempre interrompe o ataque com a reação.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class Zombie : MonoBehaviour, IHittable, IAimTarget
    {
        /// <summary>Um tapa do ataque: trecho do clipe (0 a 1) e qual mão.</summary>
        [Serializable]
        public struct Swipe
        {
            public float start;
            public float end;
            public bool rightHand;
        }

        /// <summary>
        /// Passagem entre duas poses (estados do Animator): o corpo gira <see cref="yaw"/> graus nessa hora, para a pose seguinte começar
        /// virada para onde a anterior terminou. Medido pelo menu Setup Mulher Zumbi.
        /// </summary>
        [Serializable]
        public struct PoseHandoff
        {
            public string from;
            public string to;
            public float yaw;
        }

        public enum State
        {
            Walking,
            Screaming,
            Attacking,
            Hit,
            Devouring,
            Dead,
            GoingToFeed,
            KnockedDown,
            FakeDead,
            Reviving
        }

        /// <summary>
        /// Ossos que podem encostar no chão, na ORDEM de <see cref="contactClearances"/> (o menu mede a altura de cada um quando encosta).
        /// </summary>
        public static readonly HumanBodyBones[] ContactBoneIds =
        {
            HumanBodyBones.LeftHand, HumanBodyBones.RightHand, HumanBodyBones.LeftFoot, HumanBodyBones.RightFoot,
            HumanBodyBones.LeftToes, HumanBodyBones.RightToes, HumanBodyBones.LeftLowerLeg, HumanBodyBones.RightLowerLeg,
            HumanBodyBones.LeftLowerArm, HumanBodyBones.RightLowerArm, HumanBodyBones.Hips, HumanBodyBones.Chest, HumanBodyBones.Head
        };

        private static readonly int AttackId = Animator.StringToHash("Attack");
        private static readonly int HitId = Animator.StringToHash("Hit");
        private static readonly int DieId = Animator.StringToHash("Die");
        private static readonly int DevourId = Animator.StringToHash("Devour");
        private static readonly int WalkSpeedId = Animator.StringToHash("WalkSpeed");
        private static readonly int GaitId = Animator.StringToHash("Gait");
        private static readonly int ScreamId = Animator.StringToHash("Scream");
        private static readonly int RunVariantId = Animator.StringToHash("RunVariant");
        private static readonly int TurnId = Animator.StringToHash("Turn");
        private static readonly int TurnRateId = Animator.StringToHash("TurnRate");
        private static readonly int MovingId = Animator.StringToHash("Moving");
        private static readonly int IdleStateHash = Animator.StringToHash("Idle");
        private static readonly int KnockDownId = Animator.StringToHash("KnockDown");
        private static readonly int ReviveId = Animator.StringToHash("Revive");
        private static readonly int StopAttackId = Animator.StringToHash("StopAttack");
        private static readonly int DieDownId = Animator.StringToHash("DieDown");
        private static readonly int StompedId = Animator.StringToHash("Stomped");
        private static readonly int AttackStateHash = Animator.StringToHash("Attack");

        // Estados de levantar do chão (EnemyBuilder: a passagem do chão para eles é sempre corte seco, com o corpo realinhado).
        private static readonly int GetUpStateHash = Animator.StringToHash("GetUp");
        private static readonly int ReviveStateHash = Animator.StringToHash("Revive");
        private static readonly int WalkStateHash = Animator.StringToHash("Walk");
        private static readonly int TurnLeftStateHash = Animator.StringToHash("TurnLeft");
        private static readonly int TurnRightStateHash = Animator.StringToHash("TurnRight");
        private static readonly int HitStateHash = Animator.StringToHash("Hit");
        private static readonly int ScreamStateHash = Animator.StringToHash("Scream");
        private static readonly int KnockDownStateHash = Animator.StringToHash("KnockDown");
        private static readonly int DeathStateHash = Animator.StringToHash("Death");
        private static readonly int DeadKnockStateHash = Animator.StringToHash("DeadKnock");
        private static readonly int DeadGetUpStateHash = Animator.StringToHash("DeadGetUp");
        private static readonly int DeadReviveStateHash = Animator.StringToHash("DeadRevive");
        private static readonly int KneelStateHash = Animator.StringToHash("KneelToDevour");
        private static readonly int DevourStateHash = Animator.StringToHash("Devour");

        // Vigia do Animator (ver WatchAnimator): tempo que o Animator pode ficar num estado que não combina com o do corpo antes de ser
        // corrigido; quanto depois do fim um clipe de ação sem loop pode ficar parado no último quadro; quanto o corpo espera, além do
        // relógio, o Animator terminar de levantar.
        private const float AnimatorMismatchGrace = 0.6f;
        private const float StuckAtEndSeconds = 0.3f;
        private const float DownHoldMaxSeconds = 1.5f;

        // Maior deslocamento (m) aceito no realinhamento de uma passagem entre poses: acima disso a medida está errada (não mexe).
        private const float MaxHandoffShift = 4f;

        // Fade (s) do "desabar" (golpe fatal levantando), igual ao EnemyBuilder.CollapseFade.
        private const float CollapseFade = 0.4f;

        // Na queda, vira para quem bateu em no máximo este tempo (s) (antes o giro era instantâneo).
        private const float KnockdownFaceSeconds = 0.15f;

        // Batidas que o capsule cast guarda por consulta.
        private const int HitBufferSize = 12;

        // Uma superfície com normal mais "para cima" que isto é chão (rampa do terreno), não parede.
        private const float GroundNormalY = 0.6f;

        // Folga entre o corpo e o obstáculo ao deslizar.
        private const float Skin = 0.05f;

        [SerializeField] private Animator animator;

        [Tooltip("Velocidade com que o corpo vira andando, atacando e gritando (graus por segundo). Era 120; mais rápida a pedido do usuário (ela demorava para virar e atacar).")]
        [SerializeField] private float turnSpeed = 200f;

        [Tooltip("Giro no lugar (graus/s) desejado. A animação de giro acompanha: o corpo gira = giro natural do clipe × o ritmo dela, limitado por 'Max Turn Animation Rate' (pés sem deslizar).")]
        [SerializeField] private float turnInPlaceSpeed = 190f;

        [Tooltip("Ritmo máximo da animação de giro (1 = a do clipe).")]
        [SerializeField, Range(1f, 3f)] private float maxTurnAnimationRate = 2.2f;

        [Header("Passo")]
        [Tooltip("Velocidade natural do clipe de andar na escala do prefab (m/s): andando nela, os pés não deslizam. Gravada pelo menu Setup Mulher Zumbi (medida nos pés).")]
        [SerializeField] private float naturalWalkSpeed = 2.4f;

        [Tooltip("Deslocamento do ANDAR em relação ao natural do clipe, com o MESMO ritmo de passos (pedido do usuário em 2026-12-06: andar 25% mais lento, a animação na velocidade de antes). Multiplica a base das velocidades de andar do cérebro (vagar, perseguir, ir devorar) e a natural usada no ritmo, então a razão (o ritmo) não muda. Não mexe na corrida.")]
        [SerializeField, Range(0.3f, 1.5f)] private float walkStrideScale = 0.75f;

        [Tooltip("Velocidade natural do clipe de CORRER na escala do prefab (m/s), medida pelo menu. 0 = sem clipe de corrida (ela só anda).")]
        [SerializeField] private float naturalRunSpeed = 0f;

        [Tooltip("Velocidade natural da SEGUNDA corrida (Running Crawl), medida pelo menu. 0 = só uma corrida. As arrancadas alternam entre as duas.")]
        [SerializeField] private float naturalRunSpeedAlt = 0f;

        [Tooltip("Corrida = natural do clipe × isto (pedido do usuário: 50% mais rápida). A animação acelera junto (ritmo = velocidade ÷ natural).")]
        [SerializeField] private float runSpeedMultiplier = 1.5f;

        [Tooltip("Teto da corrida (m/s): abaixo da corrida do jogador (8,5 m/s desde 2026-11-17), para ele sempre conseguir fugir correndo, gastando energia.")]
        [SerializeField] private float maxRunSpeed = 8f;

        [Tooltip("Limites do ritmo da animação em relação ao natural (abaixo/acima disso os pés deslizam um pouco, mas a pose não fica ridícula).")]
        [SerializeField] private Vector2 walkAnimationRange = new Vector2(0.45f, 2f);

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
        [SerializeField] private float attackStopDistance = 1.15f;

        [Tooltip("Atacando, se o jogador ainda não foi acertado e passa desta distância (m, centro a centro) fora de um tapa, ela interrompe o ataque e volta a persegui-lo.")]
        [SerializeField] private float attackAbortDistance = 3.4f;

        [Tooltip("Depois do último tapa (errado), interrompe o resto do ataque se o jogador estiver além desta distância (m, centro a centro).")]
        [SerializeField] private float attackTailAbortDistance = 1.9f;

        [Tooltip("Ponto mais distante que a mão alcança num tapa (x = lado, y = frente; m, a partir do centro dela no início do ataque, já com o avanço do próprio clipe). Medido no clipe pelo menu Setup Mulher Zumbi. Define de que distância ela começa a atacar (AttackStartDistance): antes era um valor fixo de 2,8 m e o 1º golpe saía longe e errava.")]
        [SerializeField] private Vector2 attackReachPoint = new Vector2(0f, 1.3f);

        [Tooltip("Fração da distância de contato usada como folga: ela começa o ataque com a mão alcançando o corpo do jogador com esta sobra (o tapa conta até 'Swipe Contact Distance').")]
        [SerializeField, Range(0f, 1f)] private float attackReachMargin = 0.5f;

        [Tooltip("Até o último tapa, se o jogador está além da distância de ataque (deu um passo para trás), ela avança até esta velocidade (m/s) para a mão continuar alcançando. Fugir de verdade ainda esquiva (o ataque é interrompido).")]
        [SerializeField, Min(0f)] private float attackLungeSpeed = 2.5f;

        [Header("Combate")]
        [Tooltip("Vida, em unidades de dano dos golpes do jogador (gancho e direto 1, chute 1,5): 4,5 = 4 a 5 golpes.")]
        [SerializeField, Min(0.1f)] private float maxHealth = 4.5f;

        [Tooltip("Intervalo mínimo (s) entre duas reações: dois acertos quase juntos contam como uma reação só. Fora isso, TODO golpe faz ela reagir (a 'armadura' depois de 3 reações seguidas saiu a pedido do usuário: como num golpe real).")]
        [SerializeField, Min(0f)] private float staggerCooldown = 0.35f;

        [Tooltip("Recuo (m) ao reagir a um golpe, na direção oposta ao jogador: o choque do golpe. Começa no mesmo frame do acerto.")]
        [SerializeField, Min(0f)] private float knockbackDistance = 1.6f;

        [Tooltip("Tempo (s) do recuo. A velocidade cai com o quadrado do tempo que falta: quase todo o recuo acontece no começo, como um empurrão, e ela sai do caminho do golpe enquanto o braço/machado termina o movimento.")]
        [SerializeField, Min(0.05f)] private float knockbackSeconds = 0.25f;

        [Tooltip("Golpe que não a faz reagir (logo depois de outra reação) ainda a empurra esta fração do recuo.")]
        [SerializeField, Range(0f, 1f)] private float smallKnockbackFraction = 0.35f;

        [Tooltip("Tranco do tronco (graus, somando coluna, peito e cabeça) para longe do golpe, aplicado por código NO MESMO FRAME do acerto, por cima da animação: o corpo sente o golpe na hora, antes de o Animator trocar para a reação.")]
        [SerializeField, Range(0f, 45f)] private float flinchAngle = 20f;

        [Tooltip("Duração (s) do tranco do tronco: chega ao máximo quase na hora e volta suave.")]
        [SerializeField, Min(0.05f)] private float flinchSeconds = 0.3f;

        [Header("Rosto no chão (morta de bruços)")]
        [Tooltip("Morta (ou fingindo) com o rosto virado para baixo e a pose já assentada: pescoço, peito e coluna giram por cima da pose (IK) para o rosto encostar no chão (nas poses paradas do chão a cabeça ficava um pouco erguida).")]
        [SerializeField] private bool faceToGround = true;

        [Tooltip("Quanto o rosto precisa apontar para baixo para valer (produto escalar da frente do rosto com 'para baixo': 0 = horizontal, 1 = reto para baixo).")]
        [SerializeField, Range(-0.5f, 1f)] private float faceDownMinDot = 0.3f;

        [Tooltip("Pontos do rosto em relação ao osso da cabeça (m na escala 1; x = acima, y = à frente): nariz, testa e queixo. O mais baixo é o que encosta no chão.")]
        [SerializeField] private Vector2 faceNoseOffset = new Vector2(0.05f, 0.12f);
        [SerializeField] private Vector2 faceForeheadOffset = new Vector2(0.13f, 0.10f);
        [SerializeField] private Vector2 faceChinOffset = new Vector2(-0.03f, 0.09f);

        [Tooltip("Folga (m) entre o ponto do rosto mais baixo e o chão (negativo = um pouco dentro).")]
        [SerializeField] private float faceGroundClearance = 0f;

        [Tooltip("Giro máximo (graus) de cada osso para baixar o rosto: pescoço, peito e coluna.")]
        [SerializeField] private Vector3 faceMaxAngles = new Vector3(45f, 20f, 10f);

        [Tooltip("Tempo (s) para o rosto descer até o chão depois de a pose assentar (o corpo 'relaxa').")]
        [SerializeField, Min(0.05f)] private float faceGroundSeconds = 0.5f;

        [Tooltip("Dano de cada tapa, como fração da vida do jogador (0,2 = 5 tapas para matar).")]
        [SerializeField, Range(0f, 1f)] private float swipeDamage = 0.2f;

        [Tooltip("Máximo de acertos num mesmo ataque. 1 = um golpe tira no máximo uma vez (antes, golpes com as duas mãos acertavam várias vezes no mesmo movimento).")]
        [SerializeField, Min(1)] private int maxHitsPerAttack = 1;

        [Tooltip("Distância (m) dos nós dos dedos dela à superfície do CORPO do jogador (tronco e cabeça medidos nos ossos, não a cápsula de colisão) para o tapa contar. Antes era 0,6 m da cápsula (raio 0,6): o golpe contava com a mão ainda a ~1 m do corpo, e o sangue/reação vinham antes do impacto.")]
        [SerializeField, Min(0.01f)] private float swipeContactDistance = 0.12f;

        [Tooltip("Raio do tronco do jogador como fração da distância quadril -> cabeça (0,3 ≈ 33 cm na escala 2x).")]
        [SerializeField, Range(0.1f, 0.6f)] private float targetTorsoRadiusFraction = 0.3f;

        [Tooltip("O tronco vai do quadril até acima do osso da cabeça esta fração da distância quadril -> cabeça (topo da cabeça).")]
        [SerializeField, Range(0f, 0.6f)] private float targetHeadTopFraction = 0.3f;

        [Tooltip("Entrada no estado de ataque (s): o ataque é tocado direto (CrossFade), sem depender de gatilho e transições.")]
        [SerializeField, Min(0f)] private float attackEntryFade = 0.15f;

        [Tooltip("Tapas do ataque (trecho do clipe e mão), medidos pelo menu Setup Mulher Zumbi.")]
        [SerializeField] private Swipe[] attackSwipes =
        {
            new Swipe { start = 0.097f, end = 0.142f, rightHand = false },
            new Swipe { start = 0.302f, end = 0.346f, rightHand = true }
        };

        [Tooltip("Duração do clipe de ataque NA TELA (s, já com a aceleração do estado): as janelas dos tapas são frações dele (só se o Animator não informar o ponto do estado).")]
        [SerializeField, Min(0.1f)] private float attackClipSeconds = 3.5f;

        [Header("Devorar o jogador")]
        [Tooltip("Distância (m) do peito do corpo caído até onde ela se posiciona, de lado, antes de abaixar (o abaixar ainda a aproxima um pouco).")]
        [SerializeField, Min(0.3f)] private float feedDistance = 1.3f;

        [Tooltip("Velocidade da caminhada até o corpo (fração do andar natural): lenta, sem pressa.")]
        [SerializeField, Range(0.3f, 1.5f)] private float feedApproachSpeed = 0.8f;

        [Tooltip("Sem chegar ao lado do corpo neste tempo (s), devora de onde está.")]
        [SerializeField, Min(1f)] private float feedTimeout = 6f;

        [Header("Ajuste ao relevo (mãos e pés fora do chão)")]
        [Tooltip("Máximo (m) que a parte do corpo que encosta no chão pode ficar DENTRO dele (pedido do usuário: 5 cm). Passou disso, o corpo sobe na hora.")]
        [SerializeField, Min(0f)] private float groundMaxSink = 0.05f;

        [Tooltip("Afundamento buscado (m): um pouco dentro, para nunca parecer que flutua.")]
        [SerializeField, Min(0f)] private float groundTargetSink = 0.02f;

        [Tooltip("Quanto o corpo pode DESCER (m) em relação à raiz para encostar no chão (pés que ficariam no ar em descidas).")]
        [SerializeField, Min(0f)] private float groundMaxDrop = 0.4f;

        [Tooltip("Altura de cada osso de contato quando encosta no chão (m, já na escala do prefab), na ordem de ContactBoneIds. Medida pelo menu nas animações (o osso do pé fica no tornozelo, não na sola). Vazio = 0.")]
        [SerializeField] private float[] contactClearances = Array.Empty<float>();

        [Tooltip("Quanto o corpo pode subir (m) para nada ficar dentro do chão: em pé (pouco: só pés em rampa) e deitado/rastejando (mais).")]
        [SerializeField] private Vector2 groundLiftRange = new Vector2(0.25f, 0.9f);

        [Tooltip("Inclinação máxima (graus) do corpo acompanhando o relevo, só quando ele está horizontal (rastejando, caído).")]
        [SerializeField, Range(0f, 60f)] private float groundTiltMaxAngle = 40f;

        [Tooltip("Meia distância (m) dos pontos do chão usados para medir a inclinação do relevo sob o corpo.")]
        [SerializeField, Min(0.2f)] private float groundProbeDistance = 1.2f;

        [Tooltip("Velocidade da suavização da inclinação e da subida (maior = acompanha mais rápido).")]
        [SerializeField, Min(0.5f)] private float groundFitSpeed = 10f;

        [Header("Giro no lugar (Left/Right Turn)")]
        [Tooltip("Graus por segundo que os clipes de giro viram na velocidade normal, medidos pelo menu. 0 = sem clipes (vira sem animação, como antes).")]
        [SerializeField] private float naturalTurnRate = 0f;

        [Tooltip("Parada: vira no lugar (com a animação) quando o alvo passa deste ângulo (graus).")]
        [SerializeField, Range(5f, 90f)] private float turnInPlaceStartAngle = 25f;

        [Tooltip("Andando: se a direção pedida passa deste ângulo (de lado/atrás), para e vira no lugar em vez de andar em círculo.")]
        [SerializeField, Range(30f, 170f)] private float turnWhileMovingMaxAngle = 75f;

        [Tooltip("O giro no lugar termina quando faltam menos que isto (graus).")]
        [SerializeField, Range(1f, 20f)] private float turnInPlaceStopAngle = 5f;

        [Header("Queda (Roll Kicking + Stand Up), intercalada com a reação curta")]
        [Tooltip("Alterna as reações: uma reação curta, uma queda para trás, e assim por diante.")]
        [SerializeField] private bool alternateKnockdown = true;

        [Tooltip("Duração da queda + levantar (s), gravada pelo menu. 0 = sem os clipes (só a reação curta).")]
        [SerializeField] private float knockdownSeconds = 0f;

        [Tooltip("Empurrão por código na queda (fração do recuo normal). O menu grava 0 quando o próprio clipe já leva o corpo para trás.")]
        [SerializeField, Range(0f, 1f)] private float knockdownPushFraction = 1f;

        [Tooltip("Duração (s) só da queda (Roll Kicking), gravada pelo menu: golpe fatal no meio dela espera ela chegar ao chão.")]
        [SerializeField] private float knockdownFallSeconds = 0f;

        [Header("Passagens entre poses (gravadas pelo menu)")]
        [Tooltip("Giro do corpo (graus) em cada passagem entre estados do Animator em que as poses foram baixadas viradas de jeitos diferentes.")]
        [SerializeField] private PoseHandoff[] poseHandoffs = Array.Empty<PoseHandoff>();

        [Header("Vida extra (morre, fica caída e se levanta)")]
        [Tooltip("Esta zumbi tem uma vida extra (o EnemySpawner sorteia por vaga; a ferramenta DEV liga).")]
        [SerializeField] private bool hasExtraLife = false;

        [Tooltip("Duração (s) do levantar da queda (Stand Up) a partir do ponto deitado em que ele entra, gravada pelo menu: tempo de cada nova tentativa de se erguer depois de um golpe no chão (ou da vida extra com ela caída).")]
        [SerializeField, Min(0f)] private float getUpSeconds = 0f;

        [Tooltip("Golpe com ela no chão (pisão): fade (s) de volta à pose deitada do começo do levantar; depois ela tenta se erguer de novo.")]
        [SerializeField, Min(0.05f)] private float stompedFade = 0.25f;

        [Header("Levantando (queda e vida extra)")]
        [Tooltip("Ponto (0 a 1) do levantar da queda a partir do qual ela já está de pé o bastante: golpes tocam a reação curta e o golpe fatal, a morte de pé. Antes disso só tiram vida. Medido pelo menu (1 = nunca).")]
        [SerializeField, Range(0f, 1f)] private float getUpRisenPhase = 1f;

        [Tooltip("O mesmo para o levantar da vida extra (Zombie Stand Up 2).")]
        [SerializeField, Range(0f, 1f)] private float reviveRisenPhase = 1f;

        [Tooltip("Para onde a reação curta olha no começo (graus, espaço do modelo), medido pelo menu: na passagem do levantar para ela o corpo gira o necessário.")]
        [SerializeField] private float hitStartYaw = 0f;

        [Tooltip("Para onde a animação de morte olha no começo (graus, espaço do modelo), medido pelo menu.")]
        [SerializeField] private float deathStartYaw = 0f;

        [Tooltip("Tempo (s) caída, depois do fim da animação de morte, antes de se levantar (sorteado entre x e y).")]
        [SerializeField] private Vector2 fakeDeathSeconds = new Vector2(2.5f, 4.5f);

        [Tooltip("Vida com que ela volta (fração da vida cheia).")]
        [SerializeField, Range(0.1f, 1f)] private float reviveHealthFraction = 0.6f;

        [Tooltip("Duração do levantar (Zombie Stand Up 2), gravada pelo menu. 0 = sem o clipe (sem vida extra).")]
        [SerializeField] private float reviveSeconds = 0f;

        [Tooltip("Duração da animação de morte (s), gravada pelo menu.")]
        [SerializeField] private float deathSeconds = 3f;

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

        // Combate: vida, quando pode reagir de novo, início do ataque em curso e tapas já resolvidos (bit por tapa).
        private float health;
        private float staggerReadyAt;
        private Vector3 knockbackVelocity;
        private float knockbackTimer;
        private int resolvedSwipes;
        private int hitsThisAttack;
        private Transform leftHand;
        private Transform rightHand;
        // Ponto de contato de cada mão (nós dos dedos; sem eles, o pulso) e onde estava no frame anterior (o tapa varre o caminho entre os dois).
        private Transform leftKnuckles;
        private Transform rightKnuckles;
        private Vector3 previousLeftContact;
        private Vector3 previousRightContact;
        private bool hasPreviousContact;
        // Ossos do corpo do jogador (tronco e cabeça) para o contato dos tapas.
        private Transform targetHips;
        private Transform targetHead;

        // Ajuste ao relevo: o objeto do modelo (filho com o Animator), sua posição original, ossos que tocam o chão, um renderizador para
        // saber se está na tela, e a inclinação/subida atuais (suavizadas).
        private Transform model;
        private Vector3 modelBasePosition;
        private Transform hipsBone;
        private Transform headBone;
        private Transform spineBone;
        private Transform chestBone;

        // Tranco do tronco no acerto: eixo do giro (horizontal), força 0 a 1, quando começou e o último frame aplicado.
        private Vector3 flinchAxis;
        private float flinchStrength;
        private float flinchStartedAt = -1f;
        private int flinchFrame = -1;

        // Rosto no chão: pescoço, pontos do rosto e frente do rosto no espaço do osso da cabeça (calculados no Awake, na pose do prefab, em
        // que o rosto olha para a frente do modelo) e o peso atual (0 a 1).
        private Transform neckBone;
        private readonly Vector3[] faceLocalPoints = new Vector3[3];
        private Vector3 faceLocalForward;
        private bool hasFacePoints;
        private float faceGroundWeight;
        private readonly Quaternion[] faceChainOriginal = new Quaternion[3];
        private readonly Transform[] faceChain = new Transform[3];
        private Transform[] contactBones = Array.Empty<Transform>();   // mesma ordem de ContactBoneIds (null = osso que o avatar não tem)
        private Renderer visibilityRenderer;
        private Quaternion groundTilt = Quaternion.identity;
        private float groundLift;
        private PlayerActions targetActions;
        private PlayerStats targetStats;
        private CharacterController targetBody;

        // Devorar: pedido (o golpe que matou ainda está terminando), tempo indo até o corpo, tempo virando, lado escolhido, ossos do corpo
        // caído e o colisor do jogador (ignorado no caminho até o corpo: a cápsula dele continua em pé onde ele estava).
        private bool feedPending;
        private float feedTimer;
        private float feedTurnTimer;
        private int feedSide;
        private Transform corpseHips;
        private Transform corpseHead;
        private Collider ignoredCollider;

        // Chegou ao ponto ao lado do corpo (m) e ângulo (graus) de frente para o peito que já basta para abaixar.
        private const float FeedArriveDistance = 0.4f;
        private const float FeedFaceAngle = 10f;
        private const float FeedTurnMaxSeconds = 2f;

        // Pedido do cérebro: direção (horizontal, normalizada ou zero) e velocidade (m/s); e para onde olhar quando parado.
        private Vector3 moveDirection;
        private float requestedSpeed;
        private Vector3? lookPoint;
        private float currentSpeed;
        private float speedVelocity;
        private bool requestedRun;
        private int runVariant;
        private float gait;

        // Giro no lugar: em curso e para que lado (−1 esquerda, +1 direita) a animação está.
        private bool turningInPlace;
        private float shownTurn;

        // Próxima reação é a queda (alterna).
        private bool nextStaggerIsKnockdown;

        // Queda: para onde virar (de frente para quem bateu) e até quando.
        private Quaternion knockdownFacing;
        private float knockdownFaceUntil;

        // Ataque interrompido (o cérebro lê e apaga: pode atacar de novo logo).
        private bool attackCancelled;

        // Passagens entre poses: hashes (de, para) de poseHandoffs, estado "assentado" (o último cuja pose define o giro do objeto), giro
        // aplicado pelo fade em curso e o giro do modelo em relação ao objeto (compensa o fade).
        private int[] handoffFrom = Array.Empty<int>();
        private int[] handoffTo = Array.Empty<int>();
        private int settledStateHash;
        private float fadeYaw;
        private float poseYaw;
        private bool hasDieDown;

        // Golpe no chão: o controller tem o gatilho "Stomped" (volta à pose deitada e recomeça o levantar) e, no próximo fade do levantar
        // para ele mesmo, o corpo fica preso no lugar.
        private bool hasStomped;
        private bool repinOnTransition;

        // Lados do corpo (para onde a pose está virada, medido ao vivo na passagem do levantar para a reação ou a morte de pé).
        private Transform leftUpperLeg;
        private Transform rightUpperLeg;
        private Transform leftUpperArm;
        private Transform rightUpperArm;

        // Centro do corpo na tela no fim do frame anterior (média dos ossos de contato, mundo) e o frame em que foi medido: no corte seco
        // entre poses, a pose nova é levada até ele (sem o "teleporte" do corpo).
        private Vector3 lastBodyCentroid;
        private int lastBodyCentroidFrame = -1;

        // Fade do chão para um levantar (queda -> Stand Up; morta/caída -> Zombie Stand Up 2): o centro do corpo fica PRESO onde a pose
        // antiga estava; poseShift (mundo, horizontal) desloca o modelo para isso e, no fim do fade, passa para o objeto.
        private bool pinning;
        private bool pinHasCentroid;

        // Vigia do Animator: estado do corpo observado, há quanto tempo o Animator não combina com ele, se o Animator já chegou ao estado
        // certo, quanto o corpo já esperou o levantar terminar, e se os gatilhos velhos já foram limpos andando.
        private State watchedState;
        private float mismatchTime;
        private bool sawActiveState;
        private float downHoldTime;
        private bool triggersCleared;
        private int[] triggerHashes = Array.Empty<int>();

        // Parada (Zombie Idle): o controller tem o parâmetro "Moving" e o estado "Idle". Sem eles, parada = pose do andar congelada.
        private bool hasMoving;
        private int restStateHash = WalkStateHash;
        private Vector3 pinCentroid;
        private Vector3 poseShift;

        public State Current { get; private set; } = State.Walking;

        public bool IsDead => Current == State.Dead;

        /// <summary>Velocidade natural de andar (m/s): o cérebro escolhe as velocidades como frações dela.</summary>
        public float NaturalWalkSpeed => WalkBaseSpeed;

        // Base das velocidades de andar (e da natural usada no ritmo): o clipe × walkStrideScale.
        private float WalkBaseSpeed => naturalWalkSpeed * walkStrideScale;

        /// <summary>Tem clipe de corrida.</summary>
        public bool CanRun => naturalRunSpeed > 0.1f;

        /// <summary>Velocidade de corrida (m/s): a natural do clipe × multiplicador, limitada pelo teto.</summary>
        public float RunSpeed => CanRun ? Mathf.Min(CurrentRunNatural * runSpeedMultiplier, maxRunSpeed) : WalkBaseSpeed;

        /// <summary>Tem duas corridas (alternadas a cada arrancada).</summary>
        public bool HasRunVariants => CanRun && naturalRunSpeedAlt > 0.1f;

        // Natural da corrida escolhida para a arrancada atual.
        private float CurrentRunNatural => runVariant == 1 && naturalRunSpeedAlt > 0.1f ? naturalRunSpeedAlt : naturalRunSpeed;

        /// <summary>
        /// Troca para a outra corrida (chamado no início de cada arrancada, ainda andando: a mistura de corrida está em zero, então a troca não
        /// aparece). Com uma só corrida, não faz nada.
        /// </summary>
        public void ChooseNextRunVariant()
        {
            if (!HasRunVariants || animator == null) return;

            runVariant = 1 - runVariant;
            animator.SetFloat(RunVariantId, runVariant);
        }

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
            health = maxHealth;

            if (animator != null && animator.isHuman)
            {
                leftHand = animator.GetBoneTransform(HumanBodyBones.LeftHand);
                rightHand = animator.GetBoneTransform(HumanBodyBones.RightHand);
                leftKnuckles = animator.GetBoneTransform(HumanBodyBones.LeftMiddleProximal);
                rightKnuckles = animator.GetBoneTransform(HumanBodyBones.RightMiddleProximal);
                if (leftKnuckles == null) leftKnuckles = leftHand;
                if (rightKnuckles == null) rightKnuckles = rightHand;
                hipsBone = animator.GetBoneTransform(HumanBodyBones.Hips);
                headBone = animator.GetBoneTransform(HumanBodyBones.Head);
                spineBone = animator.GetBoneTransform(HumanBodyBones.Spine);
                chestBone = animator.GetBoneTransform(HumanBodyBones.UpperChest);
                if (chestBone == null) chestBone = animator.GetBoneTransform(HumanBodyBones.Chest);
                leftUpperLeg = animator.GetBoneTransform(HumanBodyBones.LeftUpperLeg);
                rightUpperLeg = animator.GetBoneTransform(HumanBodyBones.RightUpperLeg);
                leftUpperArm = animator.GetBoneTransform(HumanBodyBones.LeftUpperArm);
                rightUpperArm = animator.GetBoneTransform(HumanBodyBones.RightUpperArm);
                neckBone = animator.GetBoneTransform(HumanBodyBones.Neck);

                // Mesma ordem de ContactBoneIds (e de contactClearances): um osso ausente fica nulo, sem deslocar os outros.
                contactBones = new Transform[ContactBoneIds.Length];
                for (int i = 0; i < ContactBoneIds.Length; i++) contactBones[i] = animator.GetBoneTransform(ContactBoneIds[i]);
            }

            if (animator != null)
            {
                model = animator.transform;
                modelBasePosition = model.localPosition;
                SetUpFacePoints();
                visibilityRenderer = animator.GetComponentInChildren<SkinnedMeshRenderer>();
                hasDieDown = HasParameter(animator, DieDownId);
                hasStomped = HasParameter(animator, StompedId);
                hasMoving = HasParameter(animator, MovingId);
                if (hasMoving && animator.HasState(0, IdleStateHash)) restStateHash = IdleStateHash;

                // Gatilhos que existem no controller (para limpar só esses, sem avisos de parâmetro inexistente).
                if (animator.runtimeAnimatorController != null)
                {
                    var triggers = new System.Collections.Generic.List<int>();
                    foreach (AnimatorControllerParameter parameter in animator.parameters)
                    {
                        if (parameter.type == AnimatorControllerParameterType.Trigger) triggers.Add(parameter.nameHash);
                    }

                    triggerHashes = triggers.ToArray();
                }
            }

            handoffFrom = new int[poseHandoffs.Length];
            handoffTo = new int[poseHandoffs.Length];
            for (int i = 0; i < poseHandoffs.Length; i++)
            {
                handoffFrom[i] = Animator.StringToHash(poseHandoffs[i].from);
                handoffTo[i] = Animator.StringToHash(poseHandoffs[i].to);
            }
        }

        private void OnEnable()
        {
            AimTargets.Register(this);
        }

        private void OnDisable()
        {
            AimTargets.Unregister(this);
            SetIgnorePlayer(false);
        }

        // ---- Alvo da mira assistida do jogador (IAimTarget) ----

        // Raio do tronco/pernas deitados, em fração do raio da cápsula de pé.
        private const float LyingBodyRadiusFraction = 0.6f;

        /// <summary>Viva e acertável (morta ou "fingindo de morta" não conta: os golpes não pegam).</summary>
        public bool IsAimable => isActiveAndEnabled && Current != State.Dead && Current != State.FakeDead;

        /// <summary>No chão de verdade (caindo, deitada ou levantando ainda baixa): o golpe do jogador contra ela é o pisão.</summary>
        public bool IsLyingDown => IsLying;

        /// <summary>De pé: o meio do corpo; caída: o tronco (entre o quadril e a cabeça, mais perto do quadril).</summary>
        public Vector3 AimPoint
        {
            get
            {
                if (IsLying && hipsBone != null && headBone != null) return Vector3.Lerp(hipsBone.position, headBone.position, 0.35f);
                return transform.position + Vector3.up * (Height * 0.55f);
            }
        }

        public float AimRadius => IsLying ? 0f : Radius;

        public IHittable Hittable => this;

        public Transform Root => transform;

        /// <summary>
        /// Distância à superfície do corpo: de pé, a cápsula; caída, o menor entre o tronco (quadril -> cabeça) e as pernas (quadril -> meio
        /// dos pés), deitados, com raio <see cref="LyingBodyRadiusFraction"/> da cápsula.
        /// </summary>
        public float DistanceToBody(Vector3 point)
        {
            if (IsLying && hipsBone != null && headBone != null)
            {
                float radius = Radius * LyingBodyRadiusFraction;
                float distance = DistanceToSegment(point, hipsBone.position, headBone.position);

                Transform leftFoot = contactBones.Length > 2 ? contactBones[2] : null;
                Transform rightFoot = contactBones.Length > 3 ? contactBones[3] : null;
                if (leftFoot != null && rightFoot != null)
                {
                    distance = Mathf.Min(distance, DistanceToSegment(point, hipsBone.position, (leftFoot.position + rightFoot.position) * 0.5f));
                }

                return distance - radius;
            }

            float half = Mathf.Max(0f, Height * 0.5f - Radius);
            Vector3 center = transform.position + Vector3.up * (Height * 0.5f);
            float along = Mathf.Clamp(point.y - center.y, -half, half);
            return Vector3.Distance(point, center + Vector3.up * along) - Radius;
        }

        private static float DistanceToSegment(Vector3 point, Vector3 a, Vector3 b)
        {
            Vector3 ab = b - a;
            float t = ab.sqrMagnitude > 1e-6f ? Mathf.Clamp01(Vector3.Dot(point - a, ab) / ab.sqrMagnitude) : 0f;
            return Vector3.Distance(point, a + ab * t);
        }

        // Caída, a cápsula de pé (que fica na raiz, longe do corpo deitado) não segura o jogador: ele chega ao corpo para o pisão.
        private bool ignoringPlayer;

        private void UpdatePlayerCollision()
        {
            SetIgnorePlayer(IsLying && body != null && body.enabled);
        }

        private void SetIgnorePlayer(bool ignore)
        {
            if (ignore == ignoringPlayer) return;

            // Colisor desligado (ou objeto inativo): o Unity já esquece o "ignorar"; só se chama com os dois ativos.
            bool active = body != null && targetBody != null && body.enabled && body.gameObject.activeInHierarchy && targetBody.enabled;
            if (active) Physics.IgnoreCollision(targetBody, body, ignore);
            ignoringPlayer = ignore && active;
        }

        private static bool HasParameter(Animator target, int hash)
        {
            if (target.runtimeAnimatorController == null) return false;
            foreach (AnimatorControllerParameter parameter in target.parameters)
            {
                if (parameter.nameHash == hash) return true;
            }

            return false;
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

            if (target != null)
            {
                targetActions = target.GetComponent<PlayerActions>();
                targetStats = target.GetComponent<PlayerStats>();
                targetBody = target.GetComponent<CharacterController>();

                Animator targetAnimator = target.GetComponentInChildren<Animator>();
                if (targetAnimator != null && targetAnimator.isHuman)
                {
                    targetHips = targetAnimator.GetBoneTransform(HumanBodyBones.Hips);
                    targetHead = targetAnimator.GetBoneTransform(HumanBodyBones.Head);
                }
            }
        }

        // Depois do Animator: as mãos já estão na pose deste frame.
        private void LateUpdate()
        {
            WatchAnimator(Time.deltaTime);
            UpdatePoseHandoff();
            FitToGround(Time.deltaTime);
            UpdatePin();
            RememberBodyCentroid();
            if (Current == State.Attacking) UpdateSwipes();
            UpdatePlayerCollision();
            ApplyFlinch();
            UpdateFaceToGround(Time.deltaTime);
        }

        // Pontos do rosto no espaço do osso da cabeça, a partir da pose do prefab (de pé, rosto para a frente do modelo).
        private void SetUpFacePoints()
        {
            hasFacePoints = false;
            if (headBone == null || model == null) return;

            float scale = model.lossyScale.y;
            Vector3 head = headBone.position;
            Vector3 Point(Vector2 offset) => headBone.InverseTransformPoint(head + (model.up * offset.x + model.forward * offset.y) * scale);

            faceLocalPoints[0] = Point(faceNoseOffset);
            faceLocalPoints[1] = Point(faceForeheadOffset);
            faceLocalPoints[2] = Point(faceChinOffset);
            faceLocalForward = headBone.InverseTransformDirection(model.forward);
            hasFacePoints = faceLocalForward.sqrMagnitude > 1e-6f;

            faceChain[0] = neckBone;
            faceChain[1] = chestBone;
            faceChain[2] = spineBone;
        }

        // Ponto do rosto mais baixo agora (mundo).
        private Vector3 LowestFacePoint()
        {
            Vector3 lowest = headBone.TransformPoint(faceLocalPoints[0]);
            for (int i = 1; i < faceLocalPoints.Length; i++)
            {
                Vector3 p = headBone.TransformPoint(faceLocalPoints[i]);
                if (p.y < lowest.y) lowest = p;
            }
            return lowest;
        }

        // A pose de morte já assentou: pose parada do chão, ou o fim do clipe de morte (sem fade em curso).
        private bool IsDeathPoseSettled()
        {
            if (animator == null || animator.IsInTransition(0)) return false;
            AnimatorStateInfo info = animator.GetCurrentAnimatorStateInfo(0);
            int hash = info.shortNameHash;
            if (hash == DeadKnockStateHash || hash == DeadGetUpStateHash || hash == DeadReviveStateHash) return true;
            return hash == DeathStateHash && info.normalizedTime >= 0.98f;
        }

        /// <summary>
        /// Morta de bruços (pedido do usuário): a pose parada do chão deixava o rosto um pouco erguido. Depois do Animator (e do encaixe no
        /// relevo), gira pescoço, peito e coluna (CCD, com limite por osso) para o ponto mais baixo do rosto encostar no chão sob ele; o peso
        /// sobe em faceGroundSeconds (o corpo "relaxa") e cai rápido ao levantar (vida extra). Só na tela; ~4 GetHeight por frame.
        /// </summary>
        private void UpdateFaceToGround(float dt)
        {
            if (!faceToGround || !hasFacePoints || world == null || headBone == null) return;

            bool wanted = (Current == State.Dead || Current == State.FakeDead) && IsDeathPoseSettled();
            if (wanted)
            {
                Vector3 faceForward = headBone.TransformDirection(faceLocalForward).normalized;
                wanted = Vector3.Dot(faceForward, Vector3.down) >= faceDownMinDot;
            }

            float rate = wanted ? 1f / faceGroundSeconds : 5f;
            faceGroundWeight = Mathf.MoveTowards(faceGroundWeight, wanted ? 1f : 0f, rate * Mathf.Max(0f, dt));
            if (faceGroundWeight <= 0f || !IsVisible) return;

            for (int i = 0; i < faceChain.Length; i++)
            {
                if (faceChain[i] != null) faceChainOriginal[i] = faceChain[i].localRotation;
            }

            // CCD: do pescoço para a coluna, algumas voltas; cada osso gira no máximo o seu limite (somado nas voltas).
            Vector3 used = Vector3.zero;
            for (int iteration = 0; iteration < 3; iteration++)
            {
                for (int i = 0; i < faceChain.Length; i++)
                {
                    Transform bone = faceChain[i];
                    if (bone == null) continue;

                    Vector3 face = LowestFacePoint();
                    float target = world.GetHeight(face.x, face.z) + faceGroundClearance;
                    if (Mathf.Abs(face.y - target) < 0.004f) break;

                    Vector3 pivot = bone.position;
                    Vector3 from = face - pivot;
                    Vector3 to = new Vector3(face.x, target, face.z) - pivot;
                    if (from.sqrMagnitude < 1e-6f || to.sqrMagnitude < 1e-6f) continue;

                    Quaternion step = Quaternion.FromToRotation(from, to);
                    step.ToAngleAxis(out float angle, out Vector3 axis);
                    if (angle > 180f) angle -= 360f;
                    float left = Mathf.Max(0f, faceMaxAngles[i] - used[i]);
                    float applied = Mathf.Clamp(angle, -left, left);
                    if (Mathf.Abs(applied) < 0.01f) continue;

                    used[i] += Mathf.Abs(applied);
                    bone.rotation = Quaternion.AngleAxis(applied, axis) * bone.rotation;
                }
            }

            if (faceGroundWeight >= 1f) return;
            for (int i = 0; i < faceChain.Length; i++)
            {
                Transform bone = faceChain[i];
                if (bone != null) bone.localRotation = Quaternion.Slerp(faceChainOriginal[i], bone.localRotation, faceGroundWeight);
            }
        }

        /// <summary>
        /// Começa o tranco do tronco para longe do golpe e já o aplica neste frame: o golpe do jogador é resolvido no LateUpdate dele, depois
        /// do desta zumbi, então sem isso o corpo só reagiria no frame seguinte (e a reação animada, um pouco depois).
        /// </summary>
        private void StartFlinch(Vector3 away, float strength)
        {
            if (flinchAngle <= 0f || strength <= 0f) return;

            Vector3 axis = Vector3.Cross(Vector3.up, away);
            if (axis.sqrMagnitude < 1e-4f) return;

            flinchAxis = axis.normalized;
            flinchStrength = Mathf.Clamp01(strength);
            flinchStartedAt = Time.time;
            flinchFrame = -1;
            ApplyFlinch();
        }

        // Gira coluna, peito e cabeça em volta do eixo horizontal (o topo do corpo vai para longe do golpe), por cima da pose do Animator.
        // Uma vez por frame. Chega a 75% na hora, ao máximo em 0,04 s e volta suave até flinchSeconds.
        private void ApplyFlinch()
        {
            if (flinchStartedAt < 0f || flinchFrame == Time.frameCount) return;

            float age = Time.time - flinchStartedAt;
            if (age >= flinchSeconds || IsLying || Current == State.Dead && age > 0.15f)
            {
                flinchStartedAt = -1f;
                return;
            }
            if (!IsVisible) return;

            const float Rise = 0.04f;
            float envelope;
            if (age < Rise)
            {
                envelope = Mathf.Lerp(0.75f, 1f, age / Rise);
            }
            else
            {
                float k = 1f - (age - Rise) / Mathf.Max(0.01f, flinchSeconds - Rise);
                envelope = k * k * (3f - 2f * k);
            }

            float angle = flinchAngle * flinchStrength * envelope;
            Rotate(spineBone, angle * 0.35f);
            Rotate(chestBone, angle * 0.35f);
            Rotate(headBone, angle * 0.3f);
            flinchFrame = Time.frameCount;

            void Rotate(Transform bone, float degrees)
            {
                if (bone != null) bone.rotation = Quaternion.AngleAxis(degrees, flinchAxis) * bone.rotation;
            }
        }

        /// <summary>
        /// Passagem entre poses baixadas viradas de jeitos diferentes (ex.: fim da queda -> começo do levantar): o OBJETO gira o ângulo
        /// medido pelo menu e o modelo gira ao contrário a parte da pose antiga que ainda está na mistura, então o corpo na tela continua
        /// virado para o mesmo lado durante todo o fade e a pose nova segue dali. Passagens muito viradas são corte seco (fade 0 no
        /// controller): o giro acontece no mesmo frame da troca. Roda depois do Animator (as poses deste frame já estão nos ossos).
        /// </summary>
        private void UpdatePoseHandoff()
        {
            poseYaw = 0f;
            if (animator == null || handoffFrom.Length == 0) return;

            int current = animator.GetCurrentAnimatorStateInfo(0).shortNameHash;
            if (animator.IsInTransition(0))
            {
                int next = animator.GetNextAnimatorStateInfo(0).shortNameHash;

                // Golpe no chão: fade do levantar para o começo dele mesmo (o estado não muda, então o bloco abaixo não percebe): o corpo
                // fica preso onde estava enquanto volta à pose deitada.
                if (repinOnTransition && next == current && (next == GetUpStateHash || next == ReviveStateHash))
                {
                    repinOnTransition = false;
                    EndPin();
                    StartPin();
                }

                if (settledStateHash != next)
                {
                    // Começo do fade: gira o objeto uma vez; a pose nova passa a ser a referência.
                    EndPin();
                    fadeYaw = FindHandoff(current, next);

                    // Do levantar (já de pé o bastante) para a reação curta ou a morte de pé: o giro vem da pose de AGORA (o levantar vai
                    // virando o corpo; uma medida fixa só valeria para um ponto do clipe).
                    if ((current == GetUpStateHash || current == ReviveStateHash) && (next == HitStateHash || next == DeathStateHash) &&
                        TryGetLiveFacingYaw(out float facing))
                    {
                        fadeYaw = Mathf.DeltaAngle(next == HitStateHash ? hitStartYaw : deathStartYaw, facing);
                    }

                    if (fadeYaw != 0f) transform.rotation = Quaternion.AngleAxis(fadeYaw, Vector3.up) * transform.rotation;
                    settledStateHash = next;

                    // Do chão para um levantar: além do giro, a POSIÇÃO do corpo fica presa durante o fade (as duas poses deitadas ficam em
                    // lugares diferentes em relação à origem do objeto; sem isso o corpo escorregaria pelo chão).
                    if (next == GetUpStateHash || next == ReviveStateHash) StartPin();
                }

                // A pose antiga (virada fadeYaw a mais no espaço do modelo) ainda pesa (1 - w): o modelo compensa essa parte.
                float weight = Mathf.Clamp01(animator.GetAnimatorTransitionInfo(0).normalizedTime);
                poseYaw = -fadeYaw * (1f - weight);
                return;
            }

            fadeYaw = 0f;
            EndPin();
            if (settledStateHash == current) return;

            // Troca sem fade (corte seco) ou um estado novo: gira no mesmo frame da troca e, numa passagem medida (ou do chão para um
            // levantar), leva a pose nova até onde a antiga estava. Só girar não bastava: as poses deitadas do fim de um clipe e do começo
            // do outro ficam em lugares diferentes em relação à origem do objeto (o centro de massa de cada pose), e o corpo "pulava"
            // para trás antes de se erguer (About/deslocamento.png).
            if (settledStateHash != 0)
            {
                bool measured = TryFindHandoff(settledStateHash, current, out float yaw);
                if (yaw != 0f) transform.rotation = Quaternion.AngleAxis(yaw, Vector3.up) * transform.rotation;
                if (measured || current == GetUpStateHash || current == ReviveStateHash) AlignBodyToPreviousFrame();
            }

            settledStateHash = current;
        }

        // Prende o centro do corpo onde estava no frame anterior (a pose antiga pura); sem essa medida, no 1º frame do fade.
        private void StartPin()
        {
            pinning = true;
            poseShift = Vector3.zero;
            pinHasCentroid = lastBodyCentroidFrame == Time.frameCount - 1;
            pinCentroid = lastBodyCentroid;
        }

        /// <summary>
        /// Durante o fade do chão para um levantar (depois do encaixe no chão): desloca o modelo para o centro do corpo continuar onde a pose
        /// antiga estava. O começo do levantar quase não anda na horizontal, então o que se perde é imperceptível; o resto do clipe segue
        /// normalmente depois do fade. Fora da tela os ossos não são atualizados: não mexe.
        /// </summary>
        private void UpdatePin()
        {
            if (!pinning || model == null || !IsVisible || !TryGetBodyCentroid(out Vector3 centroid)) return;

            if (!pinHasCentroid)
            {
                pinCentroid = centroid;
                pinHasCentroid = true;
                return;
            }

            Vector3 delta = pinCentroid - centroid;
            delta.y = 0f;
            Vector3 shift = Vector3.ClampMagnitude(poseShift + delta, MaxHandoffShift);
            model.position += shift - poseShift;
            poseShift = shift;
        }

        // Fim do fade: o deslocamento do modelo passa para o objeto (o corpo na tela não se mexe; colisão e cérebro ficam no lugar certo).
        private void EndPin()
        {
            if (!pinning) return;
            pinning = false;

            Vector3 shift = poseShift;
            poseShift = Vector3.zero;
            shift.y = 0f;
            if (model != null) model.position -= shift;
            if (shift.sqrMagnitude < 1e-8f) return;

            Vector3 next = transform.position + shift;
            if (IsWater(next.x, next.z) && !IsWater(transform.position.x, transform.position.z)) return;
            if (world != null) next.y = world.GetHeight(next.x, next.z);
            transform.position = next;
        }

        private float FindHandoff(int from, int to) => TryFindHandoff(from, to, out float yaw) ? yaw : 0f;

        private bool TryFindHandoff(int from, int to, out float yaw)
        {
            for (int i = 0; i < handoffFrom.Length; i++)
            {
                if (handoffFrom[i] == from && handoffTo[i] == to)
                {
                    yaw = poseHandoffs[i].yaw;
                    return true;
                }
            }

            yaw = 0f;
            return false;
        }

        /// <summary>
        /// Corte seco entre poses: desloca o objeto (só na horizontal) para o centro do corpo da pose nova, já girada, coincidir com o do
        /// frame anterior. Medido nos ossos da tela, então vale para qualquer par de clipes, sem depender de como cada um foi baixado.
        /// Precisa do frame anterior medido (fora da tela os ossos não são atualizados: aí não mexe, ninguém vê).
        /// </summary>
        private void AlignBodyToPreviousFrame()
        {
            if (lastBodyCentroidFrame != Time.frameCount - 1 || !TryGetBodyCentroid(out Vector3 now)) return;

            Vector3 offset = lastBodyCentroid - now;
            offset.y = 0f;
            float shift = offset.sqrMagnitude;
            if (shift < 1e-6f || shift > MaxHandoffShift * MaxHandoffShift) return;

            Vector3 next = transform.position + offset;
            if (IsWater(next.x, next.z) && !IsWater(transform.position.x, transform.position.z)) return;
            if (world != null) next.y = world.GetHeight(next.x, next.z);
            transform.position = next;
        }

        // Guarda o centro do corpo deste frame (depois do encaixe no chão) para a próxima passagem entre poses. Só com o corpo na tela.
        private void RememberBodyCentroid()
        {
            if (!IsVisible || !TryGetBodyCentroid(out Vector3 centroid)) return;

            lastBodyCentroid = centroid;
            lastBodyCentroidFrame = Time.frameCount;
        }

        // Média das posições dos ossos de contato (mãos, pés, joelhos, quadril, peito, cabeça...): o "centro" visível do corpo.
        private bool TryGetBodyCentroid(out Vector3 centroid)
        {
            centroid = Vector3.zero;
            if (contactBones == null) return false;

            int count = 0;
            for (int i = 0; i < contactBones.Length; i++)
            {
                if (contactBones[i] == null) continue;
                centroid += contactBones[i].position;
                count++;
            }

            if (count == 0) return false;
            centroid /= count;
            return true;
        }

        /// <summary>
        /// Depois da animação, encaixa o corpo no relevo: (1) quanto mais HORIZONTAL o tronco (rastejando, caída, abaixada), mais o modelo
        /// inclina para acompanhar a rampa sob ele (em pé fica reto); (2) sobe o modelo o necessário para nenhuma mão, pé, joelho, cotovelo,
        /// quadril ou cabeça ficar abaixo do chão (a raiz fica na altura do terreno no ponto dos pés; em rampa o resto entrava no relevo).
        /// Suavizado; fora da tela não calcula (o último ajuste fica).
        /// </summary>
        private void FitToGround(float dt)
        {
            if (model == null) return;
            Quaternion poseTurn = Quaternion.Euler(0f, poseYaw, 0f);

            if (world == null || dt <= 0f || hipsBone == null || headBone == null || (visibilityRenderer != null && !visibilityRenderer.isVisible))
            {
                // Fora da tela (ou sem mundo): sem encaixe no relevo, mas a compensação da passagem entre poses continua.
                model.rotation = groundTilt * transform.rotation * poseTurn;
                model.localPosition = modelBasePosition + Vector3.up * groundLift;
                model.position += poseShift;
                return;
            }

            // Tronco no espaço do modelo (não depende da inclinação aplicada): 0° = em pé, 90° = deitado.
            Vector3 spine = model.InverseTransformDirection(headBone.position - hipsBone.position);
            float torsoAngle = Vector3.Angle(Vector3.up, spine);
            float horizontal = Mathf.Clamp01((torsoAngle - 20f) / 50f);

            // Inclinação do relevo sob o corpo, por 4 pontos à frente/atrás e aos lados.
            Vector3 position = transform.position;
            Vector3 forward = transform.forward;
            forward.y = 0f;
            forward = forward.sqrMagnitude > 0.0001f ? forward.normalized : Vector3.forward;
            Vector3 right = Vector3.Cross(Vector3.up, forward);

            float d = groundProbeDistance;
            float front = world.GetHeight(position.x + forward.x * d, position.z + forward.z * d);
            float back = world.GetHeight(position.x - forward.x * d, position.z - forward.z * d);
            float rightH = world.GetHeight(position.x + right.x * d, position.z + right.z * d);
            float leftH = world.GetHeight(position.x - right.x * d, position.z - right.z * d);

            Vector3 slopeForward = forward * (2f * d) + Vector3.up * (front - back);
            Vector3 slopeRight = right * (2f * d) + Vector3.up * (rightH - leftH);
            Vector3 normal = Vector3.Cross(slopeForward, slopeRight).normalized;
            if (normal.y < 0f) normal = -normal;

            Quaternion fullTilt = Quaternion.FromToRotation(Vector3.up, normal);
            float angle = Quaternion.Angle(Quaternion.identity, fullTilt);
            if (angle > groundTiltMaxAngle) fullTilt = Quaternion.Slerp(Quaternion.identity, fullTilt, groundTiltMaxAngle / angle);

            float blend = 1f - Mathf.Exp(-groundFitSpeed * dt);
            groundTilt = Quaternion.Slerp(groundTilt, Quaternion.Slerp(Quaternion.identity, fullTilt, horizontal), blend);

            model.rotation = groundTilt * transform.rotation * poseTurn;
            model.localPosition = modelBasePosition + Vector3.up * groundLift;
            model.position += poseShift;

            // Folga da parte do corpo MAIS BAIXA em relação ao chão sob ela: altura do osso − a altura que ele tem quando encosta (medida
            // nas animações: o osso do pé é o tornozelo, não a sola) − o chão ali. Negativa = dentro do chão.
            float minGap = float.MaxValue;
            for (int i = 0; i < contactBones.Length; i++)
            {
                Transform bone = contactBones[i];
                if (bone == null) continue;

                Vector3 p = bone.position;
                float clearance = i < contactClearances.Length ? contactClearances[i] : 0f;
                minGap = Mathf.Min(minGap, p.y - clearance - world.GetHeight(p.x, p.z));
            }

            if (minGap == float.MaxValue) return;

            // Busca a parte mais baixa um pouco DENTRO do chão (nunca flutuando): sobe ou DESCE o corpo para isso.
            float maxUp = Mathf.Lerp(groundLiftRange.x, groundLiftRange.y, horizontal);
            float desired = Mathf.Clamp(groundLift - (minGap + groundTargetSink), -groundMaxDrop, maxUp);

            // Sobe rápido; desce mais devagar: na corrida há instantes com os dois pés no ar, e descer o corpo neles faria ele "afundar".
            float rate = desired > groundLift ? groundFitSpeed * 3f : groundFitSpeed * 0.4f;
            float lift = Mathf.Lerp(groundLift, desired, 1f - Mathf.Exp(-rate * dt));

            // Limite duro: nada além de 'groundMaxSink' para dentro do chão, sem esperar a suavização.
            float gapAfter = minGap + (lift - groundLift);
            if (gapAfter < -groundMaxSink) lift += -groundMaxSink - gapAfter;

            groundLift = Mathf.Min(lift, maxUp);
            model.localPosition = modelBasePosition + Vector3.up * groundLift;
            model.position += poseShift;
        }

        /// <summary>
        /// Em cada janela de tapa (no ponto em que a ANIMAÇÃO de ataque está), se os nós dos dedos daquela mão, no caminho entre o frame
        /// anterior e este, chegarem a <see cref="swipeContactDistance"/> da superfície do corpo do jogador (tronco e cabeça), ele toma o
        /// golpe. Cada tapa conta uma vez; passada a janela sem encostar, errou. Sem a animação de ataque tocando, nada acerta.
        /// </summary>
        private void UpdateSwipes()
        {
            Vector3 leftContact = leftKnuckles != null ? leftKnuckles.position : Vector3.zero;
            Vector3 rightContact = rightKnuckles != null ? rightKnuckles.position : Vector3.zero;
            Vector3 leftFrom = hasPreviousContact ? previousLeftContact : leftContact;
            Vector3 rightFrom = hasPreviousContact ? previousRightContact : rightContact;
            previousLeftContact = leftContact;
            previousRightContact = rightContact;
            hasPreviousContact = true;

            if (attackSwipes == null || targetActions == null || targetBody == null) return;
            if (targetStats != null && targetStats.IsDead) return;
            if (hitsThisAttack >= maxHitsPerAttack) return;

            float phase = AttackPhase();
            if (phase < 0f) return;

            for (int i = 0; i < attackSwipes.Length && i < 31; i++)
            {
                int bit = 1 << i;
                if ((resolvedSwipes & bit) != 0) continue;

                Swipe swipe = attackSwipes[i];
                if (phase < swipe.start) continue;
                if (phase > swipe.end)
                {
                    resolvedSwipes |= bit;
                    continue;
                }

                Transform hand = swipe.rightHand ? rightKnuckles : leftKnuckles;
                if (hand == null) continue;
                Vector3 from = swipe.rightHand ? rightFrom : leftFrom;
                Vector3 to = swipe.rightHand ? rightContact : leftContact;
                if (SweepDistanceToTargetBody(from, to) > swipeContactDistance) continue;

                resolvedSwipes |= bit;
                hitsThisAttack++;
                targetActions.ReceiveHit(swipeDamage, this);

                // Este tapa matou: depois do golpe, vai devorar o corpo.
                if (targetStats != null && targetStats.IsDead)
                {
                    BeginFeeding();
                    return;
                }
            }
        }

        /// <summary>
        /// Ponto do clipe de ataque (0 a 1) pelo PRÓPRIO estado do Animator (atual, ou destino do fade de entrada): tapas e interrupção
        /// andam junto com a animação, mesmo acelerada. Fora do estado de ataque: −1 (antes era pelo relógio, e um ataque cuja animação não
        /// entrava acertava mesmo assim: dano e sangue sem golpe na tela).
        /// </summary>
        private float AttackPhase()
        {
            if (animator != null)
            {
                AnimatorStateInfo current = animator.GetCurrentAnimatorStateInfo(0);
                bool inTransition = animator.IsInTransition(0);

                if (inTransition)
                {
                    AnimatorStateInfo next = animator.GetNextAnimatorStateInfo(0);
                    if (next.shortNameHash == AttackStateHash) return next.normalizedTime;
                }
                else if (current.shortNameHash == AttackStateHash)
                {
                    return current.normalizedTime;
                }
            }

            return -1f;
        }

        /// <summary>
        /// O jogador escapou do ataque: ainda não foi acertado, não há um tapa acontecendo agora e ele está fora do alcance (longe para os
        /// tapas que faltam; ou, depois do último tapa, fora de encostar). Ela para o ataque e volta a persegui-lo.
        /// </summary>
        private bool ShouldAbortAttack()
        {
            if (target == null || hitsThisAttack > 0 || attackSwipes == null || attackSwipes.Length == 0) return false;

            float phase = AttackPhase();
            bool remaining = false;
            foreach (Swipe swipe in attackSwipes)
            {
                if (phase >= swipe.start && phase <= swipe.end) return false; // tapa em curso: compromisso
                if (phase < swipe.start) remaining = true;
            }

            float distance = HorizontalDistance(transform.position, target.position);
            float abort = remaining ? Mathf.Max(attackAbortDistance, AttackStartDistance + 0.8f) : attackTailAbortDistance;
            return distance > abort;
        }

        /// <summary>
        /// Distância horizontal (m, centro a centro) da qual o ataque acerta o jogador parado: o ponto que a mão alcança (medido no clipe)
        /// mais o raio do corpo dele, com folga dentro do raio do tapa. O cérebro só ataca a esta distância ou menos.
        /// </summary>
        public float AttackStartDistance
        {
            get
            {
                float reach = TargetBodyRadius + swipeContactDistance * attackReachMargin;
                float side = Mathf.Min(Mathf.Abs(attackReachPoint.x), reach * 0.9f);
                float distance = attackReachPoint.y + Mathf.Sqrt(reach * reach - side * side);
                return Mathf.Max(attackStopDistance + 0.2f, distance);
            }
        }

        // Raio (m) do tronco do jogador (medido nos ossos; sem eles, o da cápsula).
        private float TargetBodyRadius => targetHips != null && targetHead != null
            ? Vector3.Distance(targetHips.position, targetHead.position) * targetTorsoRadiusFraction
            : TargetRadius;

        // Raio (m) do corpo do jogador (CharacterController, na escala do objeto).
        private float TargetRadius
        {
            get
            {
                if (targetBody == null) return 0.6f;
                Vector3 scale = targetBody.transform.lossyScale;
                return targetBody.radius * Mathf.Max(scale.x, scale.z);
            }
        }

        /// <summary>
        /// Atacando, até o fim do último tapa e sem ter acertado: se o jogador está além de <see cref="AttackStartDistance"/> (um passo
        /// para trás, ou ela começou um pouco longe), avança até ela, no máximo a <see cref="attackLungeSpeed"/>, colidindo e sem entrar na
        /// água. Soma ao avanço do próprio clipe (root motion), que já para encostado no jogador.
        /// </summary>
        private void UpdateAttackLunge(float dt)
        {
            if (target == null || hitsThisAttack > 0 || attackSwipes == null || attackSwipes.Length == 0 || dt <= 0f) return;

            float lastEnd = 0f;
            foreach (Swipe swipe in attackSwipes) lastEnd = Mathf.Max(lastEnd, swipe.end);
            if (AttackPhase() > lastEnd) return;

            Vector3 toTarget = target.position - transform.position;
            toTarget.y = 0f;
            float excess = toTarget.magnitude - AttackStartDistance;
            if (excess <= 0.01f) return;

            MoveHorizontally(toTarget.normalized * Mathf.Min(excess, attackLungeSpeed * dt));
        }

        private void CancelAttack()
        {
            if (animator != null)
            {
                animator.ResetTrigger(AttackId);
                animator.SetTrigger(StopAttackId);
            }

            Current = State.Walking;
            stateTimer = 0f;
            attackCancelled = true;
        }

        /// <summary>O ataque foi interrompido desde a última leitura (o cérebro pode atacar de novo logo). Apaga ao ler.</summary>
        public bool ConsumeAttackCancelled()
        {
            bool value = attackCancelled;
            attackCancelled = false;
            return value;
        }

        // Menor distância do caminho da mão (do frame anterior a este, 5 pontos) à superfície do corpo do jogador; negativa = dentro.
        private float SweepDistanceToTargetBody(Vector3 from, Vector3 to)
        {
            float best = float.MaxValue;
            for (int i = 0; i <= 4; i++) best = Mathf.Min(best, DistanceToTargetBody(Vector3.Lerp(from, to, i / 4f)));
            return best;
        }

        // Distância de um ponto à SUPERFÍCIE do corpo do jogador: tronco e cabeça (segmento do quadril ao topo da cabeça, nos ossos da
        // pose atual); sem os ossos, a cápsula do CharacterController. Negativa = dentro.
        private float DistanceToTargetBody(Vector3 point)
        {
            if (targetHips != null && targetHead != null)
            {
                Vector3 hips = targetHips.position;
                Vector3 spine = targetHead.position - hips;
                Vector3 top = targetHead.position + spine * targetHeadTopFraction;
                return DistanceToSegment(point, hips, top) - spine.magnitude * targetTorsoRadiusFraction;
            }

            return DistanceToCapsule(point);
        }

        // Distância de um ponto à SUPERFÍCIE da cápsula do jogador (CharacterController); negativa = dentro.
        private float DistanceToCapsule(Vector3 point)
        {
            Transform t = targetBody.transform;
            Vector3 center = t.TransformPoint(targetBody.center);
            float scale = Mathf.Max(t.lossyScale.x, t.lossyScale.z);
            float radius = targetBody.radius * scale;
            float half = Mathf.Max(0f, targetBody.height * t.lossyScale.y * 0.5f - radius);

            Vector3 axis = t.up;
            float along = Mathf.Clamp(Vector3.Dot(point - center, axis), -half, half);
            return Vector3.Distance(point, center + axis * along) - radius;
        }

        /// <summary>
        /// Golpe do jogador: tira vida; sem vida, morre. Reage (animação de golpe recebido, interrompe ataque e grito) só se a última reação
        /// foi há mais de <see cref="staggerCooldown"/>; senão só perde vida. Sempre a deixa alerta.
        /// </summary>
        public bool ReceiveHit(float damage, Vector3 attackerPosition)
        {
            // Morta ou "fingindo de morta" (caída esperando levantar): o corpo nem colide, mas por garantia não conta.
            if (Current == State.Dead || Current == State.FakeDead) return false;

            health -= damage;
            WasHit = true;

            Vector3 away = transform.position - attackerPosition;
            away.y = 0f;
            away = away.sqrMagnitude > 0.0001f ? away.normalized : -transform.forward;

            // Caída de verdade (na queda, ou levantando mas ainda baixa) x já de pé o bastante no levantar.
            bool lying = IsLying;
            bool rising = IsDown && !lying;

            // De pé: o tronco sente o golpe já neste frame (por cima da animação, até a reação entrar). Golpe "pequeno" (logo depois de
            // outra reação, sem trocar de animação) também balança, um pouco menos.
            if (!lying) StartFlinch(away, health <= 0f || Current == State.Attacking || CanStagger() ? 1f : 0.7f);

            if (health <= 0f)
            {
                // No chão não é empurrada: fica caída onde está (e desaba até a pose de morte). De pé no levantar morre de pé.
                if (!lying) StartKnockback(away, 1f);
                if (hasExtraLife && reviveSeconds > 0.05f) FakeDie();
                else Die();
                return true;
            }

            // No chão (pedido do usuário): o golpe não é ignorado: levantando, ela volta à pose deitada e tenta se erguer de novo, até
            // morrer ou conseguir. Caindo (queda), ela já vai ao chão e depois levanta. Sem empurrão (o corpo deitado não "pula").
            if (lying)
            {
                KnockBackToFloor();
                return true;
            }

            // Acertada no meio do PRÓPRIO ataque, antes de acertar o jogador: o ataque sempre é interrompido com a reação (pedido do
            // usuário), mesmo logo depois de outra reação. Acertada levantando (já de pé o bastante): reação curta (pedido do usuário).
            bool interruptsAttack = Current == State.Attacking && hitsThisAttack == 0;

            if (Current != State.Devouring && (interruptsAttack || rising || CanStagger()))
            {
                RegisterStagger();

                // Reações intercaladas: curta, queda, curta, queda... Levantando é sempre a curta (cair de novo logo ao levantar a
                // prenderia no chão); a próxima reação volta a ser a queda.
                bool knockdown = !rising && alternateKnockdown && knockdownSeconds > 0.05f && nextStaggerIsKnockdown;
                nextStaggerIsKnockdown = rising || !nextStaggerIsKnockdown;

                if (knockdown)
                {
                    TakeKnockdown(attackerPosition);
                    StartKnockback(away, knockdownPushFraction);
                }
                else
                {
                    TakeHit();
                    StartKnockback(away, 1f);
                }
            }
            else
            {
                StartKnockback(away, smallKnockbackFraction);
            }

            return true;
        }

        /// <summary>
        /// Golpe com ela no chão levantando (ainda baixa): volta à pose deitada do começo do levantar (fade curto, corpo preso no lugar) e
        /// recomeça a se erguer. Na queda (ainda caindo) nada muda: ela chega ao chão e levanta normalmente.
        /// </summary>
        private void KnockBackToFloor()
        {
            if (!hasStomped || animator == null) return;

            AnimatorStateInfo info = animator.GetCurrentAnimatorStateInfo(0);
            bool inTransition = animator.IsInTransition(0);
            int current = info.shortNameHash;
            int target = inTransition ? animator.GetNextAnimatorStateInfo(0).shortNameHash : current;

            float rise;
            if (Current == State.KnockedDown && target == GetUpStateHash) rise = getUpSeconds;
            else if (Current == State.Reviving && target == ReviveStateHash) rise = reviveSeconds;
            else return;

            // Já voltando ao chão (fade do levantar para ele mesmo): só recomeça o relógio (um 2º gatilho dispararia outra volta depois).
            if (!(inTransition && current == target))
            {
                animator.SetTrigger(StompedId);
                repinOnTransition = true;
            }

            stateTimer = rise + stompedFade;
            downHoldTime = 0f;
        }

        // No chão por uma queda ou levantando (de uma queda ou da vida extra).
        private bool IsDown => Current == State.KnockedDown || Current == State.Reviving;

        // No chão de verdade: caindo, deitada, ou levantando mas ainda abaixo do ponto em que fica de pé (medido pelo menu).
        private bool IsLying => IsDown && !IsRisenEnough();

        /// <summary>
        /// Levantando e já de pé o bastante (do ponto medido do levantar em diante, ou já saindo dele para a parada): golpes tocam a reação
        /// curta e o golpe fatal, a morte de pé. Antes disso o corpo ainda está no chão.
        /// </summary>
        private bool IsRisenEnough()
        {
            if (!IsDown || animator == null) return false;

            AnimatorStateInfo info = animator.GetCurrentAnimatorStateInfo(0);
            int current = info.shortNameHash;
            if (current != GetUpStateHash && current != ReviveStateHash) return false;

            // Já saindo do levantar para a parada/andar: de pé (o gatilho espera o fade e sai da parada).
            if (animator.IsInTransition(0)) return IsWalkLike(animator.GetNextAnimatorStateInfo(0).shortNameHash);

            return info.normalizedTime >= (current == GetUpStateHash ? getUpRisenPhase : reviveRisenPhase);
        }

        // Para onde a pose atual está virada (graus em relação à frente do objeto), pelos lados do corpo (quadris e ombros).
        private bool TryGetLiveFacingYaw(out float yaw)
        {
            yaw = 0f;
            if (leftUpperLeg == null || rightUpperLeg == null || leftUpperArm == null || rightUpperArm == null) return false;

            Vector3 lateral = rightUpperLeg.position - leftUpperLeg.position + rightUpperArm.position - leftUpperArm.position;
            lateral = transform.InverseTransformDirection(lateral);
            lateral.y = 0f;
            if (lateral.sqrMagnitude < 0.0001f) return false;

            yaw = Vector3.SignedAngle(Vector3.forward, Vector3.Cross(lateral, Vector3.up), Vector3.up);
            return true;
        }

        // ---------------------------------------------------------------------------------------------------------------
        // Vigia do Animator: o corpo (este componente) decide os estados por relógio e o Animator por gatilhos e tempos de saída. Em casos
        // raros os dois se separavam (gatilho pedido num momento em que nenhuma transição o aceita e que fica "pendurado"; saída por tempo
        // perdida; golpe fatal antes de a queda começar no Animator) e a zumbi congelava numa pose (deitada ou de pé) até outro gatilho
        // mexer no Animator. O vigia confere a cada frame e corrige: nunca fica travada.
        // ---------------------------------------------------------------------------------------------------------------

        private static bool IsWalkLike(int hash) =>
            hash == WalkStateHash || hash == IdleStateHash || hash == TurnLeftStateHash || hash == TurnRightStateHash;

        private static bool IsDeadPose(int hash) =>
            hash == DeathStateHash || hash == DeadKnockStateHash || hash == DeadGetUpStateHash || hash == DeadReviveStateHash;

        // Clipes de ação sem loop que sempre saem sozinhos para outro estado: parados no último quadro = saída perdida.
        private static bool IsOneShot(int hash) =>
            hash == AttackStateHash || hash == HitStateHash || hash == ScreamStateHash || hash == KnockDownStateHash || hash == GetUpStateHash ||
            hash == ReviveStateHash || hash == KneelStateHash;

        // Estados do Animator que correspondem ao estado do corpo.
        private bool IsActiveFor(State state, int hash)
        {
            switch (state)
            {
                case State.Walking:
                case State.GoingToFeed: return IsWalkLike(hash);
                case State.Attacking: return hash == AttackStateHash;
                case State.Hit: return hash == HitStateHash;
                case State.Screaming: return hash == ScreamStateHash;
                case State.KnockedDown: return hash == KnockDownStateHash || hash == GetUpStateHash;
                case State.Reviving: return hash == ReviveStateHash;
                case State.FakeDead:
                case State.Dead: return IsDeadPose(hash);
                case State.Devouring: return hash == KneelStateHash || hash == DevourStateHash;
                default: return true;
            }
        }

        // Estados que levam sozinhos ao certo (não contam como desencontro): andando, o fim de uma ação que ainda está saindo; morta, a
        // queda/levantar que ainda vai chegar à pose de chão.
        private static bool IsAllowedFor(State state, int hash)
        {
            switch (state)
            {
                case State.Walking:
                case State.GoingToFeed:
                    return hash == AttackStateHash || hash == HitStateHash || hash == ScreamStateHash || hash == GetUpStateHash || hash == ReviveStateHash;
                case State.FakeDead:
                case State.Dead:
                    return hash == KnockDownStateHash || hash == GetUpStateHash || hash == ReviveStateHash;
                default:
                    return false;
            }
        }

        // O Animator está (ou está indo) para um estado de chão: queda, levantar da queda ou levantar da vida extra.
        private bool AnimatorTargetsDownState()
        {
            if (animator == null) return false;
            int hash = animator.IsInTransition(0) ? animator.GetNextAnimatorStateInfo(0).shortNameHash : animator.GetCurrentAnimatorStateInfo(0).shortNameHash;
            return hash == KnockDownStateHash || hash == GetUpStateHash || hash == ReviveStateHash;
        }

        private void WatchAnimator(float dt)
        {
            if (animator == null || !animator.isActiveAndEnabled || animator.runtimeAnimatorController == null || dt <= 0f) return;

            if (Current != watchedState)
            {
                watchedState = Current;
                mismatchTime = 0f;
                sawActiveState = false;
                downHoldTime = 0f;
                triggersCleared = false;
            }

            AnimatorStateInfo info = animator.GetCurrentAnimatorStateInfo(0);
            int current = info.shortNameHash;
            bool inTransition = animator.IsInTransition(0);
            int next = inTransition ? animator.GetNextAnimatorStateInfo(0).shortNameHash : 0;

            // 1) Saída perdida: clipe de ação parado no último quadro bem depois do fim.
            if (!inTransition && IsOneShot(current) && info.normalizedTime > 1f + StuckAtEndSeconds / Mathf.Max(0.05f, info.length))
            {
                RecoverFromStuckEnd(current);
                return;
            }

            bool active = IsActiveFor(Current, current) || (inTransition && IsActiveFor(Current, next));
            if (active && !inTransition) sawActiveState = true;

            // 2) Levantou de verdade (o Animator já voltou a andar) antes do relógio: o corpo acompanha na hora (sem ficar parado de pé).
            if (IsDown && sawActiveState && !inTransition && IsWalkLike(current))
            {
                Current = State.Walking;
                stateTimer = 0f;
                watchedState = Current;
                return;
            }

            // 3) Andando, mas o Animator começou uma queda depois (o gatilho esperou um fade): o corpo acompanha a queda.
            if (Current == State.Walking && !inTransition && (current == KnockDownStateHash || current == GetUpStateHash) && info.normalizedTime < 1f)
            {
                Current = State.KnockedDown;
                stateTimer = 0.0001f;
                StopWalking();
                watchedState = Current;
                sawActiveState = true;
                return;
            }

            // 4) Andando com o Animator assentado no andar: gatilho que sobrou é velho (nenhum estado do corpo o espera) e dispararia uma
            // ação fora de hora mais tarde. Limpa uma vez.
            if (Current == State.Walking && !inTransition && IsWalkLike(current) && !triggersCleared)
            {
                ResetAllTriggers();
                triggersCleared = true;
            }

            // 5) Desencontro que não se resolve sozinho: corrige depois de uma tolerância (cobre os fades normais).
            bool allowed = IsAllowedFor(Current, current) || (inTransition && IsAllowedFor(Current, next));
            if (active || allowed)
            {
                mismatchTime = 0f;
                return;
            }

            mismatchTime += dt;
            if (mismatchTime >= AnimatorMismatchGrace) Resync(current);
        }

        // Clipe parado no último quadro: segue para onde ele deveria ter ido.
        private void RecoverFromStuckEnd(int current)
        {
            ResetAllTriggers();

            if (current == KnockDownStateHash)
            {
                if (Current == State.Dead || Current == State.FakeDead)
                {
                    animator.CrossFadeInFixedTime(DeadGetUpStateHash, CollapseFade);
                }
                else
                {
                    animator.CrossFadeInFixedTime(GetUpStateHash, 0.4f);
                    if (Current == State.Walking)
                    {
                        Current = State.KnockedDown;
                        stateTimer = 0.0001f;
                        StopWalking();
                    }
                }
            }
            else if (current == KneelStateHash)
            {
                animator.CrossFadeInFixedTime(DevourStateHash, 0.2f);
            }
            else if (current == ReviveStateHash && Current == State.Dead)
            {
                animator.CrossFadeInFixedTime(DeadReviveStateHash, CollapseFade);
            }
            else
            {
                animator.CrossFadeInFixedTime(restStateHash, 0.25f);
                if (Current != State.Dead && Current != State.FakeDead && Current != State.Devouring && Current != State.GoingToFeed)
                {
                    Current = State.Walking;
                    stateTimer = 0f;
                }
            }

            mismatchTime = 0f;
            watchedState = Current;
        }

        // Põe o Animator no estado que corresponde ao do corpo (ou, para uma ação que nem começou, devolve o corpo ao andar).
        private void Resync(int current)
        {
            ResetAllTriggers();

            switch (Current)
            {
                case State.Walking:
                case State.GoingToFeed:
                    animator.CrossFadeInFixedTime(restStateHash, 0.25f);
                    break;

                case State.Attacking:
                case State.Hit:
                case State.Screaming:
                    // A ação não começou no Animator: em vez de tocá-la atrasada, volta a andar (o cérebro decide de novo).
                    Current = State.Walking;
                    stateTimer = 0f;
                    if (!IsWalkLike(current)) animator.CrossFadeInFixedTime(restStateHash, 0.25f);
                    break;

                case State.KnockedDown:
                    animator.CrossFadeInFixedTime(KnockDownStateHash, 0.15f);
                    stateTimer = knockdownSeconds;
                    break;

                case State.FakeDead:
                case State.Dead:
                    animator.CrossFadeInFixedTime(DeathStateHash, 0.2f);
                    break;

                case State.Reviving:
                    if (IsWalkLike(current))
                    {
                        Current = State.Walking;
                        stateTimer = 0f;
                    }
                    else
                    {
                        animator.CrossFadeInFixedTime(ReviveStateHash, 0.35f);
                    }

                    break;

                case State.Devouring:
                    animator.CrossFadeInFixedTime(KneelStateHash, 0.2f);
                    break;
            }

            mismatchTime = 0f;
            watchedState = Current;
        }

        private void ResetAllTriggers()
        {
            foreach (int hash in triggerHashes) animator.ResetTrigger(hash);
        }

        // Reage se passou o intervalo mínimo desde a última reação (dois acertos quase juntos = uma reação).
        private bool CanStagger() => Time.time >= staggerReadyAt;

        private void RegisterStagger()
        {
            staggerReadyAt = Time.time + staggerCooldown;
        }

        // Velocidade inicial que, caindo com o quadrado do tempo que falta, cobre a distância pedida em 'knockbackSeconds' (integral de
        // v0·(1 − t/T)² = v0·T/3): quase tudo no começo.
        private void StartKnockback(Vector3 direction, float fraction)
        {
            float distance = knockbackDistance * fraction;
            if (distance <= 0.001f) return;

            knockbackVelocity = direction * (3f * distance / knockbackSeconds);
            knockbackTimer = knockbackSeconds;
        }

        // Recuo por código (vale até morrendo: o corpo cai para trás): colide com troncos e não entra na água, como o andar.
        private void UpdateKnockback(float dt)
        {
            if (knockbackTimer <= 0f || dt <= 0f) return;

            knockbackTimer -= dt;
            float remaining = Mathf.Clamp01(knockbackTimer / knockbackSeconds);
            MoveHorizontally(knockbackVelocity * (remaining * remaining * dt));
        }

        // ---------------------------------------------------------------------------------------------------------------
        // Devorar o jogador
        // ---------------------------------------------------------------------------------------------------------------

        /// <summary>Está indo devorar ou devorando (o cérebro não decide mais nada).</summary>
        public bool IsFeeding => feedPending || Current == State.GoingToFeed || Current == State.Devouring;

        /// <summary>Pede para devorar o corpo do alvo assim que o golpe atual terminar.</summary>
        public void BeginFeeding()
        {
            if (Current == State.Dead || Current == State.Devouring || target == null) return;

            feedPending = true;

            Animator corpse = target.GetComponentInChildren<Animator>();
            if (corpse != null && corpse.isHuman)
            {
                corpseHips = corpse.GetBoneTransform(HumanBodyBones.Hips);
                corpseHead = corpse.GetBoneTransform(HumanBodyBones.Head);
            }

            ignoredCollider = targetBody;

            // O corpo dela deixa de colidir: encostando na cápsula do jogador (que continua em pé onde ele estava), o CharacterController
            // dele se separava empurrando o corpo caído pelo chão.
            if (body != null) body.enabled = false;
            if (Current == State.Walking) StartGoingToFeed();
        }

        private void StartGoingToFeed()
        {
            feedPending = false;
            feedTimer = 0f;
            feedTurnTimer = 0f;
            feedSide = 0;
            Current = State.GoingToFeed;
        }

        /// <summary>
        /// Anda até o ponto ao lado do tronco do corpo; perto, desacelera e, se o ponto estiver de lado ou atrás, vira primeiro (não fica
        /// rodando em volta dele). Chegando, vira de frente para o peito e abaixa.
        /// </summary>
        private void UpdateFeedApproach(float dt)
        {
            feedTimer += dt;
            Vector3 spot = FeedSpot(out Vector3 chest);

            Vector3 toSpot = spot - transform.position;
            toSpot.y = 0f;
            float distance = toSpot.magnitude;

            if (distance > FeedArriveDistance && feedTimer < feedTimeout)
            {
                Vector3 forward = transform.forward;
                forward.y = 0f;
                float facing = Vector3.Dot(forward.normalized, toSpot / Mathf.Max(0.001f, distance));

                float speed = Mathf.Min(WalkBaseSpeed * feedApproachSpeed, distance * 2f + 0.3f) * Mathf.Clamp01((facing - 0.2f) / 0.6f);
                if (speed > 0.1f) SetMove(toSpot, speed);
                else SetMove(Vector3.zero, 0f);

                SetLookPoint(spot);
                Locomote(dt);
                return;
            }

            // Chegou: para e vira de frente para o peito (com a animação de giro, se houver); então abaixa para devorar.
            StopWalking();
            SetWalkAnimation(0f);

            Vector3 toChest = chest - transform.position;
            toChest.y = 0f;
            TurnTowards(toChest, InPlaceTurnSpeed);
            feedTurnTimer += dt;

            Vector3 flatForward = transform.forward;
            flatForward.y = 0f;
            float facingAngle = toChest.sqrMagnitude > 0.0001f ? Vector3.SignedAngle(flatForward, toChest, Vector3.up) : 0f;
            SetTurnAnimation(Mathf.Abs(facingAngle) > FeedFaceAngle ? Mathf.Sign(facingAngle) : 0f);

            if (Mathf.Abs(facingAngle) <= FeedFaceAngle || feedTurnTimer >= FeedTurnMaxSeconds) Devour();
        }

        /// <summary>
        /// Ponto ao lado do tronco do corpo caído: perpendicular à linha quadril-cabeça, a <see cref="feedDistance"/> do peito, do lado
        /// escolhido na primeira vez (o mais perto dela; se for água, o outro). Recalculado a cada frame: o corpo ainda está caindo.
        /// </summary>
        private Vector3 FeedSpot(out Vector3 chest)
        {
            Vector3 hips = corpseHips != null ? corpseHips.position : target.position;
            Vector3 head = corpseHead != null ? corpseHead.position : hips + target.forward;
            chest = Vector3.Lerp(hips, head, 0.45f);

            Vector3 axis = head - hips;
            axis.y = 0f;
            if (axis.sqrMagnitude < 0.04f) axis = new Vector3(target.forward.x, 0f, target.forward.z);
            axis.Normalize();

            Vector3 side = Vector3.Cross(Vector3.up, axis);
            Vector3 a = chest + side * feedDistance;
            Vector3 b = chest - side * feedDistance;

            if (feedSide == 0)
            {
                bool aCloser = HorizontalDistance(a, transform.position) <= HorizontalDistance(b, transform.position);
                feedSide = aCloser ? 1 : -1;
                if (IsWater((aCloser ? a : b).x, (aCloser ? a : b).z) && !IsWater((aCloser ? b : a).x, (aCloser ? b : a).z)) feedSide = -feedSide;
            }

            Vector3 spot = feedSide > 0 ? a : b;
            if (world != null) spot.y = world.GetHeight(spot.x, spot.z);
            return spot;
        }

        /// <summary>Vida restante (0 a 1).</summary>
        public float HealthFraction => Mathf.Clamp01(health / Mathf.Max(0.01f, maxHealth));

        private void Update()
        {
            UpdateKnockback(Time.deltaTime);
            if (Current == State.Dead || Current == State.Devouring) return;

            // Reações temporárias acabam por relógio (o Animator sai sozinho pelo fim do clipe, no mesmo tempo). Caída "morta": ao fim do
            // tempo, levanta.
            if (stateTimer > 0f)
            {
                stateTimer -= Time.deltaTime;
                if (stateTimer <= 0f)
                {
                    if (Current == State.FakeDead)
                    {
                        StartRevive();
                    }
                    else if (IsDown && AnimatorTargetsDownState() && downHoldTime < DownHoldMaxSeconds)
                    {
                        // O relógio acabou, mas a animação ainda está no chão/levantando (começou um pouco depois): espera ela terminar,
                        // senão o corpo sairia andando deitado.
                        downHoldTime += Time.deltaTime;
                        stateTimer = 0.0001f;
                    }
                    else
                    {
                        Current = State.Walking;
                    }
                }
            }

            // O golpe que matou o jogador terminou: vai devorar.
            if (feedPending && Current == State.Walking) StartGoingToFeed();

            // O jogador escapou do alcance antes de ser acertado: para o ataque e volta a persegui-lo.
            if (Current == State.Attacking && ShouldAbortAttack()) CancelAttack();

            if (Current == State.GoingToFeed) UpdateFeedApproach(Time.deltaTime);
            else if (Current == State.Walking) Locomote(Time.deltaTime);
            else if ((Current == State.Attacking || Current == State.Screaming) && target != null)
            {
                TurnTowards(target.position - transform.position, turnSpeed);
                if (Current == State.Attacking) UpdateAttackLunge(Time.deltaTime);
            }
            else if (Current == State.KnockedDown && Time.time < knockdownFaceUntil)
            {
                // Começo da queda: vira rápido (mas não de uma vez) para quem bateu, para cair para longe dele.
                float remaining = Mathf.Max(Time.deltaTime, knockdownFaceUntil - Time.time + Time.deltaTime);
                float angle = Quaternion.Angle(transform.rotation, knockdownFacing);
                transform.rotation = Quaternion.RotateTowards(transform.rotation, knockdownFacing, angle * Time.deltaTime / remaining);
            }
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

        /// <summary>Tem os clipes de giro no lugar.</summary>
        public bool CanTurnInPlace => naturalTurnRate > 1f;

        /// <summary>Está parada virando no lugar (o cérebro não conta isso como "presa").</summary>
        public bool IsTurningInPlace => turningInPlace;

        private void Locomote(float dt)
        {
            if (dt <= 0f) return;

            Vector3 forward = transform.forward;
            forward.y = 0f;
            forward = forward.sqrMagnitude > 0.0001f ? forward.normalized : Vector3.forward;

            // Para onde ela quer ficar virada: a direção do andar ou, parada, o ponto para onde olhar.
            Vector3 desired = moveDirection;
            if (desired == Vector3.zero && lookPoint.HasValue)
            {
                desired = lookPoint.Value - transform.position;
                desired.y = 0f;
            }

            bool hasDesired = desired.sqrMagnitude > 0.0001f;
            float angle = hasDesired ? Vector3.SignedAngle(forward, desired, Vector3.up) : 0f;
            float absAngle = Mathf.Abs(angle);
            bool wantsToMove = moveDirection != Vector3.zero && requestedSpeed > 0f;

            // Giro no lugar: começa parada com o alvo além de 'turnInPlaceStartAngle', ou andando com a direção pedida de lado/atrás
            // (em vez de andar em círculo); termina perto do alvo.
            if (!CanTurnInPlace || !hasDesired) turningInPlace = false;
            else if (turningInPlace) turningInPlace = absAngle > turnInPlaceStopAngle;
            else turningInPlace = absAngle > (wantsToMove ? turnWhileMovingMaxAngle : turnInPlaceStartAngle);

            float targetSpeed = turningInPlace ? 0f : requestedSpeed;

            // Para virar no lugar desacelera mais rápido (o passo da animação acompanha a velocidade): o giro começa logo.
            float smoothing = turningInPlace ? speedSmoothing * 0.4f : speedSmoothing;
            currentSpeed = Mathf.SmoothDamp(currentSpeed, targetSpeed, ref speedVelocity, smoothing, Mathf.Infinity, dt);
            if (targetSpeed <= 0f && currentSpeed < 0.05f) currentSpeed = 0f;

            // Virando de verdade só depois de quase parar (o giro com a animação é no lugar).
            bool inPlace = turningInPlace && currentSpeed < 0.3f;

            if (turningInPlace)
            {
                if (inPlace) TurnTowards(desired, InPlaceTurnSpeed);
                if (currentSpeed > 0f) MoveHorizontally(forward * (currentSpeed * dt));
            }
            else if (moveDirection != Vector3.zero && currentSpeed > 0f)
            {
                TurnTowards(moveDirection, turnSpeed);

                // Anda para onde o CORPO aponta (vira a 120°/s): curvas suaves, sem andar de lado.
                MoveHorizontally(forward * (currentSpeed * dt));
            }
            else if (lookPoint.HasValue)
            {
                // Ângulo pequeno (abaixo do de começar o giro): ajusta sem animação de giro.
                TurnTowards(lookPoint.Value - transform.position, turnSpeed);
            }

            SetTurnAnimation(inPlace ? Mathf.Sign(angle) : 0f);
            SetWalkAnimation(currentSpeed, wantsToMove && !turningInPlace);
        }

        // Ritmo da animação de giro no lugar (1 = o do clipe).
        private float TurnAnimationRate => CanTurnInPlace ? Mathf.Clamp(turnInPlaceSpeed / naturalTurnRate, 0.5f, maxTurnAnimationRate) : 1f;

        // Giro no lugar de fato (graus/s): o natural do clipe × o ritmo da animação, então corpo e pés giram juntos.
        private float InPlaceTurnSpeed => CanTurnInPlace ? naturalTurnRate * TurnAnimationRate : turnInPlaceSpeed;

        // Clipe de giro (−1 esquerda, +1 direita, 0 nenhum) no ritmo do giro do código, para os pés não deslizarem.
        private void SetTurnAnimation(float direction)
        {
            if (!CanTurnInPlace || animator == null) return;
            if (Mathf.Approximately(direction, shownTurn)) return;

            shownTurn = direction;
            animator.SetFloat(TurnId, direction);
            animator.SetFloat(TurnRateId, TurnAnimationRate);
        }

        // Marcha (0 = andar, 1 = correr) segue o pedido de correr, em 'gaitBlendSeconds' (sem salto de pose). Ritmo = velocidade ÷
        // natural da mistura: andar mais rápido = passos mais rápidos; correr 50% mais rápido = corrida 50% mais acelerada (pés sem
        // deslizar). Parado = pose congelada (ainda não há clipe de idle).
        // 'wantsToMove': o cérebro pediu para andar (a pose sai da parada já no começo da aceleração, não depois).
        private void SetWalkAnimation(float speed, bool wantsToMove = false)
        {
            if (animator == null) return;
            if (hasMoving) animator.SetBool(MovingId, wantsToMove || speed > 0.05f);

            float target = requestedRun && speed > 0.05f ? 1f : 0f;
            gait = CanRun ? Mathf.MoveTowards(gait, target, Time.deltaTime / Mathf.Max(0.05f, gaitBlendSeconds)) : 0f;
            float natural = Mathf.Lerp(WalkBaseSpeed, CanRun ? CurrentRunNatural : WalkBaseSpeed, gait);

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
                if (ignoredCollider != null && hit.collider == ignoredCollider) continue;
                // Rampa do TERRENO não é parede (a altura vem do relevo). Pedras e troncos sempre são obstáculo, mesmo nas partes pouco
                // inclinadas: com o colisor por malha das pedras, o topo suave de uma pedra baixa seria "chão" e ela entraria na pedra.
                if (hit.normal.y > GroundNormalY && IsTerrain(hit.collider)) continue;
                if (hit.distance >= best) continue;

                best = hit.distance;
                nearest = hit;
                found = true;
            }

            return found;
        }

        private static bool IsTerrain(Collider collider)
        {
            return collider.TryGetComponent(out WalkableSurface surface) && surface.IsTerrain;
        }

        /// <summary>Verdadeiro se (x, z) está na água ou perto demais da margem para um zumbi.</summary>
        public bool IsWater(float x, float z)
        {
            LakeMap lakes = world != null ? world.Lakes : null;
            return lakes != null && lakes.ShoreDistance(x, z) < waterMargin;
        }

        private void TurnTowards(Vector3 direction, float degreesPerSecond)
        {
            direction.y = 0f;
            if (direction.sqrMagnitude < 0.0001f) return;

            Quaternion goal = Quaternion.LookRotation(direction);
            transform.rotation = Quaternion.RotateTowards(transform.rotation, goal, degreesPerSecond * Time.deltaTime);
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
            // Andando (inclusive indo até o corpo para devorar e girando no lugar) quem move é o código: o deslocamento dos clipes de
            // andar, correr e girar é descartado.
            if (Current == State.Walking || Current == State.GoingToFeed) return;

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
            animator.ResetTrigger(StopAttackId);

            // Toca o ataque DIRETO (CrossFade, recomeça mesmo saindo de outro ataque): pelo gatilho, um pedido feito enquanto o Animator
            // não aceitava a transição (ainda no fim do ataque anterior, ou num fade não interrompível) ficava pendente, e o golpe acontecia
            // sem a animação. O gatilho fica só para controller antigo sem o estado.
            if (animator.HasState(0, AttackStateHash))
            {
                animator.ResetTrigger(AttackId);
                animator.CrossFadeInFixedTime(AttackStateHash, attackEntryFade, 0, 0f);
            }
            else
            {
                animator.SetTrigger(AttackId);
            }

            Current = State.Attacking;
            hasPreviousContact = false;
            stateTimer = attackSeconds;
            resolvedSwipes = 0;
            hitsThisAttack = 0;
            return true;
        }

        /// <summary>Reação a um golpe recebido: interrompe o ataque.</summary>
        public void TakeHit()
        {
            if (Current == State.Dead || Current == State.Devouring || Current == State.FakeDead || animator == null) return;

            StopWalking();
            ResetActionTriggers();
            animator.SetTrigger(HitId);
            Current = State.Hit;
            stateTimer = hitSeconds;
            WasHit = true;
        }

        /// <summary>
        /// Queda para trás (Roll Kicking) e levantar (Stand Up), intercalada com a reação curta. Vira de frente para quem bateu antes de
        /// cair (cai para longe do jogador); fica nisso pela duração dos dois clipes.
        /// </summary>
        public void TakeKnockdown(Vector3 attackerPosition)
        {
            if (Current == State.Dead || Current == State.Devouring || Current == State.FakeDead || animator == null) return;
            if (knockdownSeconds <= 0.05f)
            {
                TakeHit();
                return;
            }

            // Vira de frente para quem bateu em KnockdownFaceSeconds (no Update), junto com o fade para a queda: sem salto de rotação.
            Vector3 toAttacker = attackerPosition - transform.position;
            toAttacker.y = 0f;
            knockdownFacing = toAttacker.sqrMagnitude > 0.0001f ? Quaternion.LookRotation(toAttacker) : transform.rotation;
            knockdownFaceUntil = Time.time + KnockdownFaceSeconds;

            StopWalking();
            ResetActionTriggers();
            animator.SetTrigger(KnockDownId);
            Current = State.KnockedDown;
            stateTimer = knockdownSeconds;
            WasHit = true;
        }

        /// <summary>Tem queda para trás (clipes Roll Kicking e Stand Up).</summary>
        public bool CanKnockdown => knockdownSeconds > 0.05f;

        /// <summary>Esta zumbi ainda tem a vida extra.</summary>
        public bool HasExtraLife => hasExtraLife && reviveSeconds > 0.05f;

        /// <summary>Dá ou tira a vida extra (EnemySpawner por sorteio da vaga; ferramenta DEV).</summary>
        public void SetExtraLife(bool value) => hasExtraLife = value;

        // "Morre" (a mesma animação de morte, ou fica caída se já estava no chão) e espera para levantar com o Zombie Stand Up 2: o corpo não
        // colide e não é registrada como morta.
        private void FakeDie()
        {
            if (animator == null) return;

            // Tempo até estar deitada: a morte inteira; caindo (queda), o resto da queda; levantando, o desabar.
            // De pé o bastante no levantar: morre de pé (a animação de morte inteira), como em pé.
            float untilDown = deathSeconds;
            bool fromFloor = IsLying;
            if (fromFloor && Current == State.KnockedDown)
            {
                float elapsed = knockdownSeconds - stateTimer;
                untilDown = elapsed < knockdownFallSeconds ? knockdownFallSeconds - elapsed : CollapseFade;
            }
            else if (fromFloor)
            {
                untilDown = CollapseFade;
            }

            hasExtraLife = false;
            TriggerDeath();
            StopWalking();
            Current = State.FakeDead;
            BloodEffects.PoolUnder(hipsBone);
            float lying = UnityEngine.Random.Range(Mathf.Min(fakeDeathSeconds.x, fakeDeathSeconds.y), Mathf.Max(fakeDeathSeconds.x, fakeDeathSeconds.y));

            stateTimer = untilDown + lying;
            if (body != null) body.enabled = false;
        }

        // Morte na animação certa: de pé, a animação de morte; no chão (queda) ou levantando, fica caída na pose em que está (o controller
        // leva a uma pose parada do mesmo clipe: nunca volta a ficar de pé para morrer de novo nem gira o corpo). Chamar ANTES de mudar Current.
        private void TriggerDeath()
        {
            ResetActionTriggers();
            animator.ResetTrigger(ReviveId);

            // DieDown só sai dos estados de chão: se a queda ainda não começou no Animator (o gatilho dela estava esperando um fade), ele
            // nunca seria usado e ela ficaria de pé parada; aí vale a morte normal.
            if (IsLying && hasDieDown && AnimatorTargetsDownState()) animator.SetTrigger(DieDownId);
            else animator.SetTrigger(DieId);
        }

        // Levanta com parte da vida, volta a colidir e fica alerta: ao terminar, persegue. Morta de pé (pose de morte): Zombie Stand Up 2.
        // Morta caída (na queda ou levantando): o levantar da queda (Stand Up) a partir da mesma pose deitada, sem girar o corpo; a
        // partir daí vale como uma queda (golpes no chão a derrubam de novo).
        private void StartRevive()
        {
            if (animator == null) return;

            int pose = animator.IsInTransition(0) ? animator.GetNextAnimatorStateInfo(0).shortNameHash : animator.GetCurrentAnimatorStateInfo(0).shortNameHash;
            bool fromFloor = getUpSeconds > 0.05f && (pose == DeadKnockStateHash || pose == DeadGetUpStateHash);

            animator.SetTrigger(ReviveId);
            Current = fromFloor ? State.KnockedDown : State.Reviving;
            stateTimer = fromFloor ? getUpSeconds + stompedFade : reviveSeconds;
            downHoldTime = 0f;
            health = maxHealth * reviveHealthFraction;
            if (body != null) body.enabled = true;
            WasHit = true;
        }

        private void ResetActionTriggers()
        {
            animator.ResetTrigger(AttackId);
            animator.ResetTrigger(HitId);
            animator.ResetTrigger(ScreamId);
            animator.ResetTrigger(KnockDownId);
            animator.ResetTrigger(StopAttackId);
            if (hasStomped) animator.ResetTrigger(StompedId);
        }

        /// <summary>Ligado ao levar um golpe; o cérebro lê e apaga (fica alerta).</summary>
        public bool WasHit { get; set; }

        /// <summary>Morre: a animação de morte toca e o corpo deixa de bloquear o caminho.</summary>
        /// <summary>Disparado uma vez, quando ela morre (o EnemySpawner registra para ela não voltar na partida).</summary>
        public event Action<Zombie> Died;

        public void Die()
        {
            if (Current == State.Dead || animator == null) return;

            StopWalking();

            // Já caída ("fingindo"): a pose de morte já está na tela; não repete a animação. Senão, nova morte: pode desabar de novo.
            // A poça de sangue começa aqui (a "fingida" já tem a sua).
            if (Current != State.FakeDead)
            {
                TriggerDeath();
                BloodEffects.PoolUnder(hipsBone);
            }
            Current = State.Dead;
            stateTimer = 0f;
            if (body != null) body.enabled = false;
            Died?.Invoke(this);
        }

        /// <summary>Abaixa e devora (para quando o jogador morrer). Fica nisso até ser reiniciado.</summary>
        public void Devour()
        {
            if (Current == State.Dead || Current == State.FakeDead || animator == null) return;

            StopWalking();
            ResetActionTriggers();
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
            SetIgnorePlayer(false);
            health = maxHealth;
            staggerReadyAt = 0f;
            feedPending = false;
            ignoredCollider = null;
            knockbackTimer = 0f;
            flinchStartedAt = -1f;
            faceGroundWeight = 0f;
            nextStaggerIsKnockdown = false;
            shownTurn = 0f;
            attackCancelled = false;
            knockdownFaceUntil = 0f;
            settledStateHash = 0;
            watchedState = State.Walking;
            mismatchTime = 0f;
            sawActiveState = false;
            downHoldTime = 0f;
            triggersCleared = false;
            repinOnTransition = false;
            fadeYaw = 0f;
            poseYaw = 0f;
            lastBodyCentroidFrame = -1;
            pinning = false;
            poseShift = Vector3.zero;

            // Encaixe no relevo volta ao zero (reaproveitada pelo EnemySpawner em outro lugar).
            groundLift = 0f;
            groundTilt = Quaternion.identity;
            if (model != null)
            {
                model.localPosition = modelBasePosition;
                model.localRotation = Quaternion.identity;
            }
        }

#if UNITY_EDITOR || DEV_TOOLS
        private static readonly string[] DEV_StateNames =
        {
            "Walk", "Idle", "TurnLeft", "TurnRight", "Attack", "Hit", "Scream", "KnockDown", "GetUp", "DeadKnock", "DeadGetUp", "Death", "Revive",
            "DeadRevive", "KneelToDevour", "Devour"
        };

        /// <summary>Ferramenta DEV: nome do estado do Animator agora (e o destino, num fade), para conferir qual animação está tocando.</summary>
        public string DEV_AnimatorState
        {
            get
            {
                if (animator == null) return "-";

                string Name(int hash)
                {
                    foreach (string name in DEV_StateNames)
                    {
                        if (Animator.StringToHash(name) == hash) return name;
                    }

                    return "?";
                }

                string text = Name(animator.GetCurrentAnimatorStateInfo(0).shortNameHash);
                if (animator.IsInTransition(0)) text += " > " + Name(animator.GetNextAnimatorStateInfo(0).shortNameHash);
                return text;
            }
        }
#endif

        /// <summary>Está na tela (inclusive projetando sombra): o EnemySpawner não some com ela à vista.</summary>
        public bool IsVisible => visibilityRenderer != null && visibilityRenderer.isVisible;

        private void StopWalking()
        {
            turningInPlace = false;
            SetTurnAnimation(0f);
            requestedRun = false;
            gait = 0f;
            moveDirection = Vector3.zero;
            requestedSpeed = 0f;
            currentSpeed = 0f;
            speedVelocity = 0f;

            // Parou (ação, reação, morte): o Animator também deixa de "querer andar" (as ações já voltam para a parada). O ritmo do andar
            // não é zerado: durante o fade para a ação o andar continua se mexendo em vez de congelar.
            if (animator != null && hasMoving) animator.SetBool(MovingId, false);
        }
    }
}
