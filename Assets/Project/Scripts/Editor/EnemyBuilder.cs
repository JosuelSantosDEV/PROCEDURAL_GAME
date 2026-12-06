using System.Collections.Generic;
using PROCEDURAL_GAME.Enemies;
using PROCEDURAL_GAME.World;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using Object = UnityEngine.Object;

namespace PROCEDURAL_GAME.EditorTools
{
    /// <summary>
    /// Menu PROCEDURAL_GAME > Enemies > Setup Mulher Zumbi (idempotente). Monta a inimiga a partir dos arquivos aproveitados do projeto
    /// antigo (modelo Fuse/Mixamo, 6 animações, texturas e sons): importa tudo como Humanoid, cria o material URP, o Animator Controller
    /// (por código) e o prefab, e coloca o prefab na lista de inimigos de todos os biomas.
    /// Do projeto antigo NÃO vêm: scripts (NavMeshAgent, gatilhos por tag, eventos de animação), controller, barra de vida e prefab.
    /// </summary>
    public static class EnemyBuilder
    {
        private const string Root = "Assets/Project/Characters/Enemies/MulherZumbi";
        private const string ModelPath = Root + "/Model/MulherZumbi.fbx";               // era Andar.fbx: dono do Avatar e do clipe de andar
        // Ataque: Zombie Punching (Mixamo, baixado pelo usuário no corpo dela); o Ataque.fbx do projeto antigo só vale sem ele.
        private const string AttackPath = Root + "/Animations/Ataque.fbx";
        private const string PunchPath = Root + "/Animations/Zombie Punching.fbx";

        // Giro no lugar, queda para trás + levantar (intercalada com a reação curta) e levantar depois de "morrer" (vida extra).
        // Todos baixados pelo usuário no corpo dela.
        private const string TurnLeftPath = Root + "/Animations/Left Turn.fbx";
        private const string TurnRightPath = Root + "/Animations/Right Turn.fbx";
        // Parada (Mixamo "Zombie Idle", baixado pelo usuário em 2026-11-21): sem ele, parada = pose do andar congelada.
        private const string IdlePath = Root + "/Animations/Zombie Idle.fbx";
        private const string KnockdownPath = Root + "/Animations/Roll Kicking.fbx";
        private const string GetUpPath = Root + "/Animations/Stand Up.fbx";
        // Vida extra = Zombie Stand Up 2 (correção do usuário em 2026-11-18; o "Zombie Stand Up.fbx" antigo ficou sem uso).
        private const string RevivePath = Root + "/Animations/Zombie Stand Up 2.fbx";
        // Reação a golpe: a do projeto antigo (Acertada) só vale sem a Zombie Reaction Hit (Mixamo, baixada pelo usuário: ficou melhor).
        private const string HitPath = Root + "/Animations/Acertada.fbx";
        private const string ReactionHitPath = Root + "/Animations/Zombie Reaction Hit.fbx";
        private const string DeathPath = Root + "/Animations/Morte.fbx";
        private const string KneelPath = Root + "/Animations/Abaixar Devorar.fbx";
        private const string DevourPath = Root + "/Animations/Devorar.fbx";

        // Baixados pelo usuário do Mixamo (opcionais: sem eles ela só anda e não grita).
        private const string ScreamPath = Root + "/Animations/Zombie Scream.fbx";
        // Duas corridas, alternadas a cada arrancada (pedido do usuário). Baixadas no corpo da própria zumbi (malha idêntica, medido nos FBX).
        private const string RunPath = Root + "/Animations/Zombie Running.fbx";
        private const string RunAltPath = Root + "/Animations/Running Crawl.fbx";
        private const string DiffusePath = Root + "/Textures/MulherZumbi_Diffuse.png";
        private const string NormalPath = Root + "/Textures/MulherZumbi_Normal.png";
        private const string SpecGlossPath = Root + "/Textures/MulherZumbi_SpecGloss.png";
        private const string MaterialPath = Root + "/Materials/MulherZumbi.mat";
        private const string LashesMaterialPath = Root + "/Materials/MulherZumbi_Lashes.mat";

        // As texturas são só a metade de cima do atlas original do Fuse (v de 0,5 a 1): v' = 2v - 1.
        private static readonly Vector2 AtlasTiling = new Vector2(1f, 2f);
        private static readonly Vector2 AtlasOffset = new Vector2(0f, -1f);

        // Brilho: força do especular (multiplica o mapa) e da suavidade (multiplica o gloss do alfa).
        private const float SpecularStrength = 1f;
        private const float GlossStrength = 0.85f;
        private const string ControllerPath = Root + "/Animations/MulherZumbiAnimator.controller";
        private const string PrefabPath = Root + "/MulherZumbi.prefab";

        // Mesma escala do Player (PlayerBuilder.PlayerScale): o mundo foi calibrado para personagens 2x.
        private const float Scale = 2f;

        // Raio da cápsula do corpo na escala 1 (os ombros); a altura vem do modelo medido.
        private const float BaseBodyRadius = 0.25f;
        private const float FallbackHeight = 1.77f;
        private const float FallbackWalkSpeed = 1.1f;   // m/s na escala 1: andar típico de zumbi do Mixamo
        private const float FallbackRunSpeed = 2.6f;    // m/s na escala 1: corrida típica de zumbi do Mixamo

        private const float TriggerFade = 0.15f;
        private const float ExitFade = 0.2f;

        // Queda cujo próprio clipe já leva o corpo para trás pelo menos isto (m, escala do prefab): sem empurrão extra por código.
        private const float KnockdownOwnTravel = 0.6f;

        // Reação a golpe mais rápida (pedidos do usuário: 1,3 em 2026-11-15; 1,7 em 2026-12-06, reação "instantânea").
        private const float HitSpeed = 1.7f;

        // Entrada da reação a golpe (s): quase instantânea, o corpo dá o tranco no frame do acerto (antes 0,15 s, o fade comum).
        private const float HitEntryFade = 0.05f;

        // Reação a golpe: o clipe começa com o corpo quase parado antes do tranco. A reação entra no ponto MEDIDO em que o tranco começa
        // (a cabeça passa de HitOnsetFraction do pico de velocidade dela em relação aos pés), no máximo em HitEntryMaxFraction do clipe.
        private const float HitOnsetFraction = 0.25f;
        private const float HitEntryMaxFraction = 0.4f;

        // O ataque acaba este tempo (s, na tela) depois do fim do último tapa (o clipe segue por ~2 s sem golpe: ela ficaria parada à toa).
        private const float AttackTailSeconds = 0.4f;

        // Ataque 50% mais rápido (pedido do usuário em 2026-11-17). Os tapas e o avanço acompanham (são frações do clipe / root motion).
        private const float AttackSpeed = 1.5f;

        // Fade (s) do ataque interrompido (o jogador se afastou): volta a andar/perseguir.
        private const float StopAttackFade = 0.25f;

        // Fade (s) de "desabar" (golpe fatal levantando: a pose vai ao chão).
        private const float CollapseFade = 0.4f;

        // Golpe com ela no chão levantando: fade (s) de volta à pose deitada do começo do levantar (o mesmo valor do Zombie.stompedFade).
        private const float StompedFade = 0.25f;

        // Passagem entre duas poses que, alinhadas, ainda diferem mais que isto (graus) no giro do corpo: corte seco (fade 0) com o
        // corpo girado no mesmo frame. Misturar poses tão viradas faz o corpo dar uma volta no meio do fade (o "giro de 180°").
        private const float HandoffCutAngle = 45f;

        // Fade (s) da passagem do CHÃO para um levantar (queda -> Stand Up; morta/caída -> Zombie Stand Up 2). Os clipes não são da mesma
        // sequência: a passagem acontece no par de instantes em que as duas poses deitadas mais se parecem (FindFloorHandoff), com o corpo
        // girado e preso no lugar pelo Zombie durante o fade.
        private const float FloorHandoffFade = 0.4f;

        // Acima deste giro (graus) a passagem do chão vira corte seco (com o corpo realinhado no frame da troca pelo Zombie).
        private const float FloorFadeMaxAngle = 165f;


        // Golpe (ou golpe fatal) com ela levantando: fade da pose do levantar para a reação curta ou para a morte de pé. Só vale a partir do
        // ponto em que ela já está de pé o bastante (medido: quadril a RiseHipsFraction da altura em pé e tronco a menos de RiseTorsoAngle
        // da vertical); antes disso ainda está no chão e o golpe só tira vida (ou, fatal, ela desaba até a pose de morte).
        private const float RiseReactionFade = 0.25f;
        private const float RiseHipsFraction = 0.75f;
        private const float RiseTorsoAngle = 35f;

        // Passo (s) da amostragem das poses na busca da passagem.
        private const float PoseStep = 1f / 30f;

        /// <summary>Todos os clipes usados pela zumbi (os opcionais podem ser nulos) e o que foi medido neles.</summary>
        private sealed class ClipSet
        {
            public AnimationClip walk, run, runAlt, scream, attack, hit, death, kneel, devour;
            public AnimationClip turnLeft, turnRight, knockdown, getUp, revive, idle;

            // Estado para onde as ações voltam: a parada, se houver o clipe; senão o andar.
            public string RestName => idle != null ? "Idle" : "Walk";
            public float attackSeconds;
            public Vector2 attackReach;
            public Zombie.Swipe[] swipes;

            // Giro do corpo (graus) entre o fim de uma pose e o começo da outra, medido nas poses (ver FindFloorHandoff / StandingYaw).
            public readonly List<Zombie.PoseHandoff> handoffs = new List<Zombie.PoseHandoff>();

            public float HandoffYaw(string from, string to)
            {
                foreach (Zombie.PoseHandoff handoff in handoffs)
                {
                    if (handoff.from == from && handoff.to == to) return handoff.yaw;
                }

                return 0f;
            }

            // Passagens do CHÃO para um levantar, medidas por FindFloorHandoff: ponto (s) da queda em que ela sai (ainda deitada, ANTES de
            // o Roll Kicking erguê-la de quatro apoios), ponto (s) do Stand Up em que ele entra e, por estado de origem, ponto (s) do Zombie
            // Stand Up 2 em que ele entra.
            public bool floorMeasured;
            public float knockdownExit = -1f;
            public float getUpEntry;
            public readonly Dictionary<string, float> reviveEntry = new Dictionary<string, float>();

            public float KnockdownExit => floorMeasured && knockdownExit >= 0f ? knockdownExit : knockdown.length;
            public float GetUpEntry => floorMeasured ? getUpEntry : 0f;
            public float ReviveEntry(string from) => floorMeasured && reviveEntry.TryGetValue(from, out float time) ? time : 0f;

            // Menor ponto de entrada do levantar da vida extra (o levantar mais longo): a duração gravada no Zombie usa este.
            public float MinReviveEntry
            {
                get
                {
                    if (!floorMeasured || reviveEntry.Count == 0) return 0f;
                    float min = float.MaxValue;
                    foreach (float time in reviveEntry.Values) min = Mathf.Min(min, time);
                    return min;
                }
            }

            // Passagem do chão (corpo deitado) para um levantar. Medida: fade suave (FloorHandoffFade) no par de poses mais parecido, com o
            // Zombie girando o objeto e prendendo o corpo no lugar durante o fade. Sem medida: corte seco no fim do clipe, como antes.
            public static bool IsFloorToGetUp(string to) => to == "GetUp" || to == "Revive";

            // Corte seco: poses que diferem muito no giro (misturá-las faria o corpo dar uma volta no meio), menos as passagens do chão medidas.
            // Do chão, giro perto de 180° também é corte seco: a mistura poderia girar pelo lado contrário ao da compensação do Zombie.
            public bool IsCut(string from, string to) => IsFloorToGetUp(to)
                ? !floorMeasured || Mathf.Abs(HandoffYaw(from, to)) > FloorFadeMaxAngle
                : Mathf.Abs(HandoffYaw(from, to)) > HandoffCutAngle;

            // Fade de uma passagem: o do chão, o normal, ou 0 (corte seco).
            public float Fade(string from, string to, float normal)
            {
                if (IsCut(from, to)) return 0f;
                return IsFloorToGetUp(to) ? FloorHandoffFade : normal;
            }

            // Ponto (0 a 1) do levantar da queda e do da vida extra a partir do qual ela já está de pé o bastante para reagir a golpes
            // (1 = nunca); para onde a reação curta e a morte olham no começo (graus, espaço do modelo).
            public float getUpRisen = 1f;
            public float reviveRisen = 1f;
            public float hitStartYaw;
            public float deathStartYaw;

            // Ponto (s) do clipe da reação a golpe em que o tranco começa: a reação entra direto nele (0 = do começo).
            public float hitEntry;
            public float HitEntryPhase => hit != null && hit.length > 0.01f ? hitEntry / hit.length : 0f;

            public bool HasTurns => turnLeft != null && turnRight != null;
            public bool HasKnockdown => knockdown != null && getUp != null;
        }

        [MenuItem("PROCEDURAL_GAME/Enemies/Setup Mulher Zumbi")]
        public static void Build()
        {
            // Modelo: dono do Avatar. Andar em loop e sem sair do lugar (o deslocamento vira root motion, que não é aplicado: quem
            // move é o código).
            AnimationClip walk = EnsureClip(ModelPath, null, loop: true, bakeRootXZ: false);
            Avatar avatar = LoadAvatar(ModelPath);
            if (walk == null || avatar == null || !avatar.isValid || !avatar.isHuman)
            {
                Debug.LogError($"Avatar humanoide da Mulher Zumbi não foi criado a partir de '{ModelPath}'. Veja o Inspector do FBX (Rig > Humanoid) e rode o menu de novo.");
                return;
            }

            // Ações: o deslocamento horizontal do clipe (o avanço do ataque, o recuo do golpe, a queda) vira ROOT MOTION, que o componente
            // Zombie aplica no objeto e cola no relevo (ZombieRootMotion).
            ClipSet clips = new ClipSet { walk = walk };
            clips.attack = AssetImporter.GetAtPath(PunchPath) != null
                ? EnsureOptionalClip(PunchPath, avatar, loop: false, "ataque (Zombie Punching)")
                : EnsureClip(AttackPath, avatar, loop: false, bakeRootXZ: false);
            clips.hit = AssetImporter.GetAtPath(ReactionHitPath) != null
                ? EnsureOptionalClip(ReactionHitPath, avatar, loop: false, "reação a golpe")
                : EnsureClip(HitPath, avatar, loop: false, bakeRootXZ: false);
            clips.death = EnsureClip(DeathPath, avatar, loop: false, bakeRootXZ: false);
            clips.kneel = EnsureClip(KneelPath, avatar, loop: false, bakeRootXZ: false);
            clips.devour = EnsureClip(DevourPath, avatar, loop: true, bakeRootXZ: false);
            if (clips.attack == null || clips.hit == null || clips.death == null || clips.kneel == null || clips.devour == null) return;

            // Opcionais. Grito com o deslocamento como root motion; corridas e giros em loop (o código move e gira o corpo).
            clips.scream = EnsureOptionalClip(ScreamPath, avatar, loop: false, "grito");
            clips.run = EnsureOptionalClip(RunPath, avatar, loop: true, "corrida");
            clips.runAlt = clips.run != null && AssetImporter.GetAtPath(RunAltPath) != null ? EnsureOptionalClip(RunAltPath, avatar, loop: true, "segunda corrida") : null;

            clips.turnLeft = EnsureOptionalClip(TurnLeftPath, avatar, loop: true, "giro no lugar (esquerda)");
            clips.turnRight = EnsureOptionalClip(TurnRightPath, avatar, loop: true, "giro no lugar (direita)");
            if (!clips.HasTurns) clips.turnLeft = clips.turnRight = null;

            // Parada em loop (rotação da raiz fora da pose, como o andar: o código vira o corpo).
            clips.idle = EnsureOptionalClip(IdlePath, avatar, loop: true, "parada (Zombie Idle)");

            clips.knockdown = EnsureOptionalClip(KnockdownPath, avatar, loop: false, "queda para trás (Roll Kicking)");
            clips.getUp = EnsureOptionalClip(GetUpPath, avatar, loop: false, "levantar da queda (Stand Up)");
            if (!clips.HasKnockdown) clips.knockdown = clips.getUp = null;

            clips.revive = EnsureOptionalClip(RevivePath, avatar, loop: false, "levantar da vida extra (Zombie Stand Up 2)");

            Material material = EnsureMaterial();
            Material lashes = EnsureLashesMaterial();
            if (material == null) return;

            // Tapas do ataque (trechos em que cada mão se move rápido) e duração útil do ataque.
            clips.swipes = MeasureSwipes(AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath), clips.attack);
            clips.attackReach = MeasureAttackReach(AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath), clips.attack, clips.swipes);
            float lastSwipeEnd = 0f;
            foreach (Zombie.Swipe swipe in clips.swipes) lastSwipeEnd = Mathf.Max(lastSwipeEnd, swipe.end);
            // Na tela (o estado toca a x AttackSpeed): até o fim do último tapa + a cauda.
            float screenLength = clips.attack.length / AttackSpeed;
            clips.attackSeconds = Mathf.Min(screenLength, lastSwipeEnd * screenLength + AttackTailSeconds);
            Debug.Log($"Mulher Zumbi: ataque a x{AttackSpeed:0.0} dura {clips.attackSeconds:0.00} s na tela ({clips.attack.length:0.00} s de clipe; termina {AttackTailSeconds:0.0} s depois do último tapa).");

            // Reação a golpe: onde o tranco começa no clipe (a reação entra direto nele, sem os quadros parados do começo).
            clips.hitEntry = MeasureReactionOnset(AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath), clips.hit);

            // Passagens entre poses (cair -> levantar, morta -> levantar, levantar -> andar): quanto o corpo precisa girar para a pose
            // seguinte começar virada para onde a anterior terminou. O Zombie gira o objeto nessa hora (sem o "giro de 180°").
            MeasurePoseHandoffs(AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath), clips);

            AnimatorController controller = BuildController(clips);
            GameObject prefab = BuildPrefab(controller, avatar, material, lashes != null ? lashes : material, clips);
            if (prefab == null) return;

            int biomes = AddToBiomes(prefab);

            // Sangue do combate (respingos, manchas, sangue na tela): biblioteca em Resources e texturas do pacote para o celular.
            BloodEffectsBuilder.Setup();

            Debug.Log($"Mulher Zumbi pronta: '{PrefabPath}' (escala {Scale}x), na lista de inimigos de {biomes} bioma(s). " +
                      $"Clipes: andar {walk.length:0.00} s, ataque {clips.attack.length:0.00} s, acertada {clips.hit.length:0.00} s, morte {clips.death.length:0.00} s, " +
                      $"abaixar {clips.kneel.length:0.00} s, devorar {clips.devour.length:0.00} s" +
                      (clips.scream != null ? $", grito {clips.scream.length:0.00} s" : ", SEM grito") +
                      (clips.run != null ? $", corrida {clips.run.length:0.00} s" : ", SEM corrida") +
                      (clips.runAlt != null ? $", segunda corrida {clips.runAlt.length:0.00} s" : string.Empty) +
                      (clips.HasTurns ? ", giro no lugar" : ", SEM giro no lugar") +
                      (clips.idle != null ? $", parada {clips.idle.length:0.00} s" : ", SEM parada (pose do andar congelada)") +
                      (clips.HasKnockdown ? $", queda {clips.knockdown.length:0.00} s + levantar {clips.getUp.length:0.00} s" : ", SEM queda") +
                      (clips.revive != null ? $", vida extra (levantar {clips.revive.length:0.00} s)" : ", SEM vida extra") +
                      ". Teste no jogo pelo painel DEV > ZUMBI (TESTE).");
        }

        // Clipe que pode faltar: sem o arquivo, só avisa (a zumbi funciona sem ele).
        // Grito e corrida foram baixados do Mixamo em OUTRO personagem (cabelo, braços ~9% mais compridos, 1,75 m: medido nos FBX). Copiar
        // o Avatar da zumbi para eles dava "rig import warnings" (ossos com medidas diferentes das do arquivo) e pose levemente torta.
        // Por isso cada um cria o PRÓPRIO Avatar (null = CreateFromThisModel): o Humanoid converte a animação para o esqueleto da zumbi,
        // que é exatamente o que ele faz. A malha do outro personagem dentro do arquivo não vai para o build (só o clipe é usado).
        private static AnimationClip EnsureOptionalClip(string path, Avatar avatar, bool loop, string label)
        {
            if (AssetImporter.GetAtPath(path) == null)
            {
                Debug.LogWarning($"Mulher Zumbi: '{path}' não encontrado; ela fica sem {label}.");
                return null;
            }

            AnimationClip clip = EnsureClip(path, null, loop, bakeRootXZ: false);

            Avatar own = LoadAvatar(path);
            if (clip != null && (own == null || !own.isValid || !own.isHuman))
            {
                Debug.LogWarning($"Mulher Zumbi: o Avatar próprio de '{path}' não ficou válido; usando o da zumbi (pode avisar no import).");
                clip = EnsureClip(path, avatar, loop, bakeRootXZ: false);
            }

            return clip;
        }

        // ---------------------------------------------------------------------------------------------------------------
        // Importação
        // ---------------------------------------------------------------------------------------------------------------

        /// <summary>
        /// Garante o FBX como Humanoid (o modelo cria o próprio Avatar; os outros copiam o dele), sem materiais embutidos (o prefab usa o
        /// material do projeto) e com os clipes ajustados e SEM eventos. Só reimporta o que estiver diferente. Devolve o clipe.
        /// </summary>
        private static AnimationClip EnsureClip(string path, Avatar sourceAvatar, bool loop, bool bakeRootXZ)
        {
            ModelImporter importer = AssetImporter.GetAtPath(path) as ModelImporter;
            if (importer == null)
            {
                Debug.LogError($"'{path}' não encontrado (copie do projeto antigo com o .meta).");
                return null;
            }

            bool isModel = sourceAvatar == null;
            bool changed = false;

            bool avatarOk = importer.animationType == ModelImporterAnimationType.Human
                            && (isModel
                                ? importer.avatarSetup == ModelImporterAvatarSetup.CreateFromThisModel
                                : importer.avatarSetup == ModelImporterAvatarSetup.CopyFromOther && importer.sourceAvatar == sourceAvatar);
            if (!avatarOk)
            {
                importer.animationType = ModelImporterAnimationType.Human;
                importer.avatarSetup = isModel ? ModelImporterAvatarSetup.CreateFromThisModel : ModelImporterAvatarSetup.CopyFromOther;
                importer.sourceAvatar = isModel ? null : sourceAvatar;
                changed = true;
            }

            if (importer.materialImportMode != ModelImporterMaterialImportMode.None)
            {
                importer.materialImportMode = ModelImporterMaterialImportMode.None;
                changed = true;
            }

            if (!importer.importAnimation)
            {
                importer.importAnimation = true;
                changed = true;
            }

            if (changed)
            {
                importer.SaveAndReimport();
                importer = AssetImporter.GetAtPath(path) as ModelImporter;
            }

            ModelImporterClipAnimation[] clips = importer.clipAnimations;
            if (!IsConfigured(clips, loop, bakeRootXZ))
            {
                clips = importer.defaultClipAnimations; // quadros reais do arquivo, sem os eventos do projeto antigo
                if (clips == null || clips.Length == 0)
                {
                    Debug.LogError($"'{path}' não tem animação.");
                    return null;
                }

                // Clipes em LOOP (andar, correr, devorar): a rotação do corpo NÃO fica na pose (vira root motion, que o jogo descarta:
                // quem vira o corpo é o código) e o Loop Pose emenda o fim do ciclo com o começo. Com a rotação na pose, o andar do
                // projeto antigo girava para a esquerda durante o ciclo e voltava de uma vez a cada loop (um "tranco" visível).
                // Ações (sem loop): rotação na pose, como antes (o giro faz parte do golpe, da queda).
                foreach (ModelImporterClipAnimation clip in clips)
                {
                    clip.loopTime = loop;
                    clip.loopPose = loop;
                    clip.lockRootRotation = !loop;
                    clip.lockRootHeightY = true;
                    clip.lockRootPositionXZ = bakeRootXZ;
                    clip.keepOriginalOrientation = !loop;
                    clip.keepOriginalPositionY = true;
                    clip.keepOriginalPositionXZ = bakeRootXZ;
                    clip.events = new AnimationEvent[0];
                }

                importer.clipAnimations = clips;
                importer.SaveAndReimport();
            }

            AnimationClip result = FindClip(path);
            if (result == null) Debug.LogError($"Clipe de '{path}' não encontrado depois de reimportar. Rode o menu de novo.");
            return result;
        }

        private static bool IsConfigured(ModelImporterClipAnimation[] clips, bool loop, bool bakeRootXZ)
        {
            if (clips == null || clips.Length == 0) return false;

            foreach (ModelImporterClipAnimation clip in clips)
            {
                if (clip.loopTime != loop || clip.loopPose != loop || clip.lockRootRotation == loop) return false;
                if (clip.lockRootPositionXZ != bakeRootXZ || !clip.lockRootHeightY) return false;
                if (clip.events != null && clip.events.Length > 0) return false;
            }

            return true;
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

        // ---------------------------------------------------------------------------------------------------------------
        // Material
        // ---------------------------------------------------------------------------------------------------------------

        /// <summary>
        /// Material do corpo: atlas do Fuse RECORTADO para a metade de cima (a única que as malhas usam: v de 0,5 a 1), com
        /// tiling (1, 2) e offset (0, -1) para as UVs originais caírem no recorte (o Simple Lit aplica o tiling do _BaseMap a todos os
        /// mapas). Cor + normal + brilho (especular do Fuse em cinza no RGB, gloss no alfa): feridas, sangue e olhos brilham sob a
        /// lanterna e o sol; o resto fica fosco. Sem o mapa de brilho, cai para o fosco de antes.
        /// </summary>
        private static Material EnsureMaterial()
        {
            Texture2D diffuse = AssetDatabase.LoadAssetAtPath<Texture2D>(DiffusePath);
            if (diffuse == null)
            {
                Debug.LogError($"Textura '{DiffusePath}' não encontrada.");
                return null;
            }

            Shader shader = Shader.Find("Universal Render Pipeline/Simple Lit");
            if (shader == null)
            {
                Debug.LogError("Shader 'Universal Render Pipeline/Simple Lit' não encontrado.");
                return null;
            }

            if (!AssetDatabase.IsValidFolder(Root + "/Materials")) AssetDatabase.CreateFolder(Root, "Materials");

            Material material = LoadOrCreateMaterial(MaterialPath, "MulherZumbi", shader);
            ApplyAtlas(material, diffuse);

            Texture2D specGloss = AssetDatabase.LoadAssetAtPath<Texture2D>(SpecGlossPath);
            if (specGloss != null)
            {
                material.SetTexture("_SpecGlossMap", specGloss);
                material.SetColor("_SpecColor", new Color(SpecularStrength, SpecularStrength, SpecularStrength, GlossStrength));
                material.EnableKeyword("_SPECGLOSSMAP");
                material.DisableKeyword("_SPECULAR_COLOR");
            }
            else
            {
                Debug.LogWarning($"'{SpecGlossPath}' não encontrado: a zumbi fica sem brilho.");
                material.SetTexture("_SpecGlossMap", null);
                material.DisableKeyword("_SPECGLOSSMAP");
            }

            EditorUtility.SetDirty(material);
            AssetDatabase.SaveAssets();
            return material;
        }

        /// <summary>
        /// Cílios: cartões com transparência no alfa da cor (70% da área deles é recortada). Material à parte com recorte e duas faces,
        /// só nessa malha (recorte no corpo inteiro custaria caro em GPU de celular). Sem ele os cílios viravam placas escuras.
        /// </summary>
        private static Material EnsureLashesMaterial()
        {
            Texture2D diffuse = AssetDatabase.LoadAssetAtPath<Texture2D>(DiffusePath);
            Shader shader = Shader.Find("Universal Render Pipeline/Simple Lit");
            if (diffuse == null || shader == null) return null;

            Material material = LoadOrCreateMaterial(LashesMaterialPath, "MulherZumbi_Lashes", shader);
            ApplyAtlas(material, diffuse);

            material.SetFloat("_AlphaClip", 1f);
            material.SetFloat("_Cutoff", 0.5f);
            material.EnableKeyword("_ALPHATEST_ON");
            material.SetFloat("_Cull", 0f);
            material.SetOverrideTag("RenderType", "TransparentCutout");
            material.renderQueue = (int)UnityEngine.Rendering.RenderQueue.AlphaTest;
            material.DisableKeyword("_SPECGLOSSMAP");

            EditorUtility.SetDirty(material);
            AssetDatabase.SaveAssets();
            return material;
        }

        private static Material LoadOrCreateMaterial(string path, string name, Shader shader)
        {
            Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material == null)
            {
                material = new Material(shader) { name = name };
                AssetDatabase.CreateAsset(material, path);
            }

            material.shader = shader;
            return material;
        }

        // Cor + normal do atlas recortado (ver EnsureMaterial).
        private static void ApplyAtlas(Material material, Texture2D diffuse)
        {
            material.SetTexture("_BaseMap", diffuse);
            material.SetTextureScale("_BaseMap", AtlasTiling);
            material.SetTextureOffset("_BaseMap", AtlasOffset);
            material.SetColor("_BaseColor", Color.white);

            Texture2D normal = AssetDatabase.LoadAssetAtPath<Texture2D>(NormalPath);
            if (normal != null)
            {
                material.SetTexture("_BumpMap", normal);
                material.EnableKeyword("_NORMALMAP");
            }
        }

        // ---------------------------------------------------------------------------------------------------------------
        // Animator Controller
        // ---------------------------------------------------------------------------------------------------------------

        /// <summary>
        /// Andar (padrão) -> Ataque / Acertada / Morte / Abaixar -> Devorar. Tudo por gatilho pedido pelo componente Zombie; ataque e
        /// acertada voltam a andar pelo fim do clipe (fade que termina junto com ele). Recriado do zero a cada execução.
        /// </summary>
        private static AnimatorController BuildController(ClipSet clips)
        {
            if (AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath) != null) AssetDatabase.DeleteAsset(ControllerPath);
            AnimatorController controller = AnimatorController.CreateAnimatorControllerAtPath(ControllerPath);

            controller.AddParameter(new AnimatorControllerParameter { name = "WalkSpeed", type = AnimatorControllerParameterType.Float, defaultFloat = 1f });
            if (clips.idle != null) controller.AddParameter("Moving", AnimatorControllerParameterType.Bool);
            controller.AddParameter("Attack", AnimatorControllerParameterType.Trigger);
            controller.AddParameter("Hit", AnimatorControllerParameterType.Trigger);
            controller.AddParameter("Die", AnimatorControllerParameterType.Trigger);
            controller.AddParameter("Devour", AnimatorControllerParameterType.Trigger);
            if (clips.scream != null) controller.AddParameter("Scream", AnimatorControllerParameterType.Trigger);
            if (clips.HasKnockdown) controller.AddParameter("KnockDown", AnimatorControllerParameterType.Trigger);
            if (clips.revive != null) controller.AddParameter("Revive", AnimatorControllerParameterType.Trigger);
            controller.AddParameter("StopAttack", AnimatorControllerParameterType.Trigger);
            if (clips.HasKnockdown || clips.revive != null) controller.AddParameter("DieDown", AnimatorControllerParameterType.Trigger);
            // Golpe com ela no chão levantando: volta à pose deitada e recomeça a se erguer.
            if (clips.HasKnockdown || clips.revive != null) controller.AddParameter("Stomped", AnimatorControllerParameterType.Trigger);

            AnimatorStateMachine machine = controller.layers[0].stateMachine;

            // Locomoção: com o clipe de corrida, mistura 1D andar (Gait 0) -> correr (Gait 1); o Zombie calcula o Gait e o ritmo
            // (WalkSpeed). Sem ele, só o andar. O nome do estado é "Walk" nos dois casos.
            AnimatorState walkState;
            if (clips.run != null)
            {
                controller.AddParameter("Gait", AnimatorControllerParameterType.Float);
                walkState = controller.CreateBlendTreeInController("Walk", out BlendTree tree, 0);
                tree.name = "WalkRun";
                tree.blendType = BlendTreeType.Simple1D;
                tree.blendParameter = "Gait";
                tree.useAutomaticThresholds = false;
                tree.AddChild(clips.walk, 0f);

                if (clips.runAlt != null)
                {
                    // Duas corridas: o lado "correr" é outra mistura, por RunVariant (0 = Zombie Running, 1 = Running Crawl). O Zombie troca o
                    // RunVariant só no início da arrancada, ainda andando (Gait 0): a troca nunca aparece.
                    controller.AddParameter("RunVariant", AnimatorControllerParameterType.Float);
                    BlendTree runs = tree.CreateBlendTreeChild(1f);
                    runs.name = "Runs";
                    runs.blendType = BlendTreeType.Simple1D;
                    runs.blendParameter = "RunVariant";
                    runs.useAutomaticThresholds = false;
                    runs.AddChild(clips.run, 0f);
                    runs.AddChild(clips.runAlt, 1f);
                }
                else
                {
                    tree.AddChild(clips.run, 1f);
                }
                walkState.writeDefaultValues = true;

                // O CreateBlendTreeInController cria um parâmetro "Blend" que não é usado.
                for (int i = controller.parameters.Length - 1; i >= 0; i--)
                {
                    if (controller.parameters[i].name == "Blend") controller.RemoveParameter(i);
                }
            }
            else
            {
                walkState = AddState(machine, "Walk", clips.walk);
            }

            walkState.speedParameter = "WalkSpeed";
            walkState.speedParameterActive = true;
            machine.defaultState = walkState;

            // Parada (Zombie Idle): o Zombie liga "Moving" quando quer andar. Antes, parada = pose do andar congelada (WalkSpeed 0), que
            // parecia travada. As trocas podem ser interrompidas pelo destino: começar a andar no meio do fade para a parada (ou atacar,
            // ser acertada) não espera o fade acabar.
            AnimatorState idleState = null;
            if (clips.idle != null)
            {
                idleState = AddState(machine, "Idle", clips.idle);
                machine.defaultState = idleState;
                AddBoolCondition(walkState, idleState, "Moving", false, IdleFade);
                AddBoolCondition(idleState, walkState, "Moving", true, ExitFade);
            }

            // Para onde as ações voltam (a parada; o Zombie liga "Moving" e ela sai andando se precisar).
            AnimatorState restState = idleState != null ? idleState : walkState;

            AnimatorState attackState = AddState(machine, "Attack", clips.attack);
            attackState.speed = AttackSpeed;
            AnimatorState hitState = AddState(machine, "Hit", clips.hit);
            hitState.speed = HitSpeed;
            AnimatorState deathState = AddState(machine, "Death", clips.death);
            AnimatorState kneelState = AddState(machine, "KneelToDevour", clips.kneel);
            AnimatorState devourState = AddState(machine, "Devour", clips.devour);
            AnimatorState screamState = clips.scream != null ? AddState(machine, "Scream", clips.scream) : null;

            // Giro no lugar: Turn −1 esquerda / +1 direita / 0 nenhum (o Zombie escreve), ritmo TurnRate (giro do código ÷ do clipe). Sai do
            // e volta ao andar; também troca direto de um lado para o outro.
            AnimatorState turnLeftState = null;
            AnimatorState turnRightState = null;
            if (clips.HasTurns)
            {
                controller.AddParameter("Turn", AnimatorControllerParameterType.Float);
                controller.AddParameter(new AnimatorControllerParameter { name = "TurnRate", type = AnimatorControllerParameterType.Float, defaultFloat = 1f });

                turnLeftState = AddState(machine, "TurnLeft", clips.turnLeft);
                turnRightState = AddState(machine, "TurnRight", clips.turnRight);
                foreach (AnimatorState turn in new[] { turnLeftState, turnRightState })
                {
                    turn.speedParameter = "TurnRate";
                    turn.speedParameterActive = true;
                }

                // Direto de um lado para o outro primeiro (com Turn = +1 as duas saídas do giro à esquerda valeriam).
                AddCondition(turnLeftState, turnRightState, AnimatorConditionMode.Greater, 0.5f, "Turn");
                AddCondition(turnRightState, turnLeftState, AnimatorConditionMode.Less, -0.5f, "Turn");
                AddCondition(walkState, turnLeftState, AnimatorConditionMode.Less, -0.5f, "Turn");
                AddCondition(walkState, turnRightState, AnimatorConditionMode.Greater, 0.5f, "Turn");
                if (idleState != null)
                {
                    // Parada também gira no lugar; ao terminar o giro vai para a parada ou para o andar conforme "Moving".
                    AddCondition(idleState, turnLeftState, AnimatorConditionMode.Less, -0.5f, "Turn");
                    AddCondition(idleState, turnRightState, AnimatorConditionMode.Greater, 0.5f, "Turn");
                    AddTurnExit(turnLeftState, walkState, AnimatorConditionMode.Greater, -0.5f, true);
                    AddTurnExit(turnLeftState, idleState, AnimatorConditionMode.Greater, -0.5f, false);
                    AddTurnExit(turnRightState, walkState, AnimatorConditionMode.Less, 0.5f, true);
                    AddTurnExit(turnRightState, idleState, AnimatorConditionMode.Less, 0.5f, false);
                }
                else
                {
                    AddCondition(turnLeftState, walkState, AnimatorConditionMode.Greater, -0.5f, "Turn");
                    AddCondition(turnRightState, walkState, AnimatorConditionMode.Less, 0.5f, "Turn");
                }
            }

            // Estados "de andar" (andar e os giros): de qualquer um deles as ações entram na hora, nunca ficam esperando o giro acabar.
            List<AnimatorState> walkLike = new List<AnimatorState> { walkState };
            if (idleState != null) walkLike.Add(idleState);
            if (turnLeftState != null) walkLike.Add(turnLeftState);
            if (turnRightState != null) walkLike.Add(turnRightState);

            // Grito: volta a andar pelo fim do clipe. Golpe, queda, morte e devorar interrompem.
            if (screamState != null)
            {
                foreach (AnimatorState from in walkLike) AddTrigger(from, screamState, "Scream");
                AddExit(screamState, restState, clips.scream);
            }

            foreach (AnimatorState from in walkLike) AddTrigger(from, attackState, "Attack");
            // Interrompido (o jogador se afastou para fora do alcance): volta a andar na hora, com fade, para perseguir.
            AddTrigger(attackState, walkState, "StopAttack", StopAttackFade);
            AddExit(attackState, restState, clips.attack, clips.attackSeconds);

            // Golpe recebido (reação curta): de andar/girar, atacando, gritando ou no meio de outra reação (recomeça).
            List<AnimatorState> canBeHit = new List<AnimatorState>(walkLike) { attackState, hitState };
            if (screamState != null) canBeHit.Add(screamState);
            foreach (AnimatorState from in canBeHit) AddTrigger(from, hitState, "Hit", HitEntryFade, clips.HitEntryPhase);
            AddExit(hitState, restState, clips.hit);

            // Queda para trás + levantar (intercalada com a reação curta pelo Zombie). Golpes durante a queda só tiram vida.
            // Golpe fatal com ela no chão (ou levantando): "DieDown" = fica caída na pose em que está (estados parados "Dead*", cada um com
            // o clipe de onde vem, então sem giro de corpo), nunca volta a ficar de pé para tocar a morte desde o começo.
            AnimatorState knockdownState = null;
            AnimatorState getUpState = null;
            AnimatorState deadKnockState = null;
            AnimatorState deadGetUpState = null;
            if (clips.HasKnockdown)
            {
                knockdownState = AddState(machine, "KnockDown", clips.knockdown);
                getUpState = AddState(machine, "GetUp", clips.getUp);
                deadKnockState = AddFrozenState(machine, "DeadKnock", clips.knockdown);
                deadGetUpState = AddFrozenState(machine, "DeadGetUp", clips.getUp);
                foreach (AnimatorState from in canBeHit) AddTrigger(from, knockdownState, "KnockDown");

                // A queda sai ainda DEITADA (antes de o Roll Kicking a erguer de quatro apoios) e o Stand Up entra já deitado, no par de poses
                // mais parecido (medido), com fade. Sem medida: no fim da queda, corte seco.
                float knockExit = clips.KnockdownExit / clips.knockdown.length;
                float getUpEntry = clips.GetUpEntry / clips.getUp.length;

                // Morta caindo: no mesmo ponto em que levantaria, fica parada ali, deitada (ANTES da saída para o levantar: as duas valem no
                // mesmo ponto do clipe).
                AddHandoff(knockdownState, deadKnockState, knockExit, ExitFade, knockExit, "DieDown");
                AddHandoff(knockdownState, getUpState, knockExit, clips.Fade("KnockDown", "GetUp", ExitFade), getUpEntry, null);

                // Morta levantando, ainda no chão: desaba para a pose deitada do levantar (o ponto em que ele entra) e fica ali, sem girar.
                AddTrigger(getUpState, deadGetUpState, "DieDown", CollapseFade, getUpEntry);

                // Golpe levantando, ainda no chão (pedido do usuário): volta à mesma pose deitada e tenta se erguer de novo.
                AddTrigger(getUpState, getUpState, "Stomped", StompedFade, getUpEntry);

                // Já de pé o bastante (o Zombie decide pelo ponto medido): golpe = reação curta; golpe fatal = morte de pé.
                AddTrigger(getUpState, hitState, "Hit", RiseReactionFade, clips.HitEntryPhase);
                AddTrigger(getUpState, deathState, "Die", RiseReactionFade);
                AddExit(getUpState, restState, clips.getUp, -1f, clips.Fade("GetUp", clips.RestName, ExitFade));
            }

            // Vida extra: da pose de morte (ou caída da queda), levanta (Zombie Stand Up 2) e volta a andar.
            AnimatorState reviveState = null;
            if (clips.revive != null)
            {
                reviveState = AddState(machine, "Revive", clips.revive);
                AnimatorState deadReviveState = AddFrozenState(machine, "DeadRevive", clips.revive);
                // Entra no ponto do Zombie Stand Up 2 cuja pose deitada mais se parece com a de onde ela está (medido por origem), com fade.
                float reviveLength = clips.revive.length;
                AddTrigger(deathState, reviveState, "Revive", clips.Fade("Death", "Revive", ExitFade), clips.ReviveEntry("Death") / reviveLength);
                // Caída (morta na queda ou levantando): levanta com o levantar da QUEDA (Stand Up), da mesma pose deitada em que ficou (a da
                // queda pela passagem medida queda -> levantar; a do levantar sem passagem nenhuma): sem girar o corpo. O desabar até a pose
                // final da morte (com giro) saiu a pedido do usuário.
                if (getUpState != null)
                {
                    float entry = clips.GetUpEntry / clips.getUp.length;
                    AddTrigger(deadKnockState, getUpState, "Revive", clips.Fade("DeadKnock", "GetUp", ExitFade), entry);
                    AddTrigger(deadGetUpState, getUpState, "Revive", clips.Fade("DeadGetUp", "GetUp", ExitFade), entry);
                }
                AddTrigger(reviveState, deadReviveState, "DieDown", CollapseFade);

                // Golpe levantando, ainda no chão: volta à pose deitada (o ponto em que o levantar entra vindo da morte) e tenta de novo.
                AddTrigger(reviveState, reviveState, "Stomped", StompedFade, clips.ReviveEntry("Death") / reviveLength);

                // Já de pé o bastante no levantar da vida extra: golpe = reação curta; golpe fatal (a vida extra já foi) = morte de pé.
                AddTrigger(reviveState, hitState, "Hit", RiseReactionFade, clips.HitEntryPhase);
                AddTrigger(reviveState, deathState, "Die", RiseReactionFade);
                AddExit(reviveState, restState, clips.revive, -1f, clips.Fade("Revive", clips.RestName, ExitFade));
            }

            // Morte: de qualquer estado vivo de pé (no chão vale o DieDown acima); só sai pelo levantar da vida extra.
            List<AnimatorState> canDie = new List<AnimatorState>(canBeHit) { kneelState, devourState };
            foreach (AnimatorState from in canDie) AddTrigger(from, deathState, "Die");

            // Devorar: abaixa uma vez e fica comendo (loop).
            foreach (AnimatorState from in canBeHit) AddTrigger(from, kneelState, "Devour");
            AddExit(kneelState, devourState, clips.kneel);

            EditorUtility.SetDirty(controller);
            AssetDatabase.SaveAssets();
            return controller;
        }

        // Fade (s) do andar para a parada.
        private const float IdleFade = 0.25f;

        // Andar <-> parada por "Moving", interrompível pelo destino.
        private static void AddBoolCondition(AnimatorState from, AnimatorState to, string parameter, bool value, float duration)
        {
            AnimatorStateTransition transition = from.AddTransition(to);
            transition.hasExitTime = false;
            transition.hasFixedDuration = true;
            transition.duration = duration;
            transition.interruptionSource = TransitionInterruptionSource.Destination;
            transition.AddCondition(value ? AnimatorConditionMode.If : AnimatorConditionMode.IfNot, 0f, parameter);
        }

        // Fim do giro no lugar (Turn neutro): para o andar se ela quer andar, senão para a parada.
        private static void AddTurnExit(AnimatorState from, AnimatorState to, AnimatorConditionMode mode, float threshold, bool moving)
        {
            AnimatorStateTransition transition = from.AddTransition(to);
            transition.hasExitTime = false;
            transition.hasFixedDuration = true;
            transition.duration = ExitFade;
            transition.AddCondition(mode, threshold, "Turn");
            transition.AddCondition(moving ? AnimatorConditionMode.If : AnimatorConditionMode.IfNot, 0f, "Moving");
        }

        // Transição por condição de parâmetro float (giro no lugar), sem esperar o fim do clipe.
        private static void AddCondition(AnimatorState from, AnimatorState to, AnimatorConditionMode mode, float threshold, string parameter)
        {
            AnimatorStateTransition transition = from.AddTransition(to);
            transition.hasExitTime = false;
            transition.hasFixedDuration = true;
            transition.duration = ExitFade;
            transition.AddCondition(mode, threshold, parameter);
        }

        // Estado PARADO numa pose de um clipe (velocidade 0): o ponto vem do "offset" da transição que entra nele.
        private static AnimatorState AddFrozenState(AnimatorStateMachine machine, string name, AnimationClip clip)
        {
            AnimatorState state = AddState(machine, name, clip);
            state.speed = 0f;
            return state;
        }

        // Transição que sai no ponto 'exitTime' (0 a 1) da origem, com fade de 'fade' s, entrando no destino no ponto 'offset' (0 a 1). Com
        // gatilho, só vale se ele estiver ligado nesse ponto.
        private static void AddHandoff(AnimatorState from, AnimatorState to, float exitTime, float fade, float offset, string trigger)
        {
            AnimatorStateTransition transition = from.AddTransition(to);
            transition.hasExitTime = true;
            transition.exitTime = Mathf.Clamp(exitTime, 0.05f, 1f);
            transition.hasFixedDuration = true;
            transition.duration = fade;
            transition.offset = Mathf.Clamp01(offset);
            if (!string.IsNullOrEmpty(trigger)) transition.AddCondition(AnimatorConditionMode.If, 0f, trigger);
        }

        private static AnimatorState AddState(AnimatorStateMachine machine, string name, AnimationClip clip)
        {
            AnimatorState state = machine.AddState(name);
            state.motion = clip;
            state.writeDefaultValues = true;
            return state;
        }

        private static void AddTrigger(AnimatorState from, AnimatorState to, string trigger, float duration = TriggerFade, float offset = 0f)
        {
            AnimatorStateTransition transition = from.AddTransition(to);
            transition.hasExitTime = false;
            transition.hasFixedDuration = true;
            transition.duration = duration;
            transition.offset = Mathf.Clamp01(offset);
            transition.canTransitionToSelf = from == to;
            transition.AddCondition(AnimatorConditionMode.If, 0f, trigger);
        }

        // Sai com um fade que termina junto com o clipe (ou em 'endSeconds', se informado: o ataque acaba antes do fim do clipe). Conta a
        // velocidade do estado: num estado acelerado o clipe dura menos na tela, e o fade (em segundos) é uma fração maior dele.
        // fade < 0 = ExitFade; 0 = corte seco no fim (passagem entre poses muito viradas, ver HandoffCutAngle).
        private static void AddExit(AnimatorState from, AnimatorState to, AnimationClip clip, float endSeconds = -1f, float fade = -1f)
        {
            if (fade < 0f) fade = ExitFade;
            float length = Mathf.Max(0.1f, clip.length / Mathf.Max(0.01f, from.speed));
            float end = endSeconds > 0f ? Mathf.Min(endSeconds, length) : length;

            AnimatorStateTransition exit = from.AddTransition(to);
            exit.hasExitTime = true;
            exit.exitTime = Mathf.Clamp((end - fade) / length, 0.05f, 1f);
            exit.hasFixedDuration = true;
            exit.duration = fade;
        }

        // ---------------------------------------------------------------------------------------------------------------
        // Prefab
        // ---------------------------------------------------------------------------------------------------------------

        private static GameObject BuildPrefab(AnimatorController controller, Avatar avatar, Material material, Material lashes, ClipSet clips)
        {
            GameObject modelAsset = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath);
            if (modelAsset == null)
            {
                Debug.LogError($"Modelo '{ModelPath}' não encontrado.");
                return null;
            }

            GameObject root = new GameObject("MulherZumbi");
            try
            {
                GameObject model = (GameObject)PrefabUtility.InstantiatePrefab(modelAsset, root.transform);
                model.name = "Model";
                model.transform.localPosition = Vector3.zero;
                model.transform.localRotation = Quaternion.identity;
                model.transform.localScale = Vector3.one * Scale;

                Animator animator = model.GetComponent<Animator>();
                if (animator == null) animator = model.AddComponent<Animator>();
                animator.runtimeAnimatorController = controller;
                animator.avatar = avatar;
                // Root motion LIGADO, mas quem aplica é o ZombieRootMotion (OnAnimatorMove): só nas ações, colado ao relevo. Andando, o
                // deslocamento do clipe é ignorado (quem move é o código).
                animator.applyRootMotion = true;
                if (model.GetComponent<ZombieRootMotion>() == null) model.AddComponent<ZombieRootMotion>();

                // Vários inimigos: fora da tela o Animator só move os ossos raiz (sem avaliar a pose inteira).
                animator.cullingMode = AnimatorCullingMode.CullUpdateTransforms;

                ConfigureRenderers(model, material, lashes);

                float height = MeasureHeight(model);

                // Corpo: bloqueia o jogador e, na fase 3, recebe os golpes. A câmera da 3ª pessoa a trata como qualquer obstáculo
                // (aproxima se ela ficar entre a câmera e o jogador); rever na fase 2 se incomodar.
                CapsuleCollider capsule = root.AddComponent<CapsuleCollider>();
                capsule.direction = 1;
                capsule.radius = BaseBodyRadius * Scale;
                capsule.height = height;
                capsule.center = new Vector3(0f, height * 0.5f, 0f);

                Zombie zombie = root.AddComponent<Zombie>();
                SerializedObject serialized = new SerializedObject(zombie);
                serialized.FindProperty("animator").objectReferenceValue = animator;
                serialized.FindProperty("attackSeconds").floatValue = clips.attackSeconds;
                // Duração do clipe NA TELA (o estado toca a x AttackSpeed): as janelas dos tapas são frações dela.
                serialized.FindProperty("attackClipSeconds").floatValue = clips.attack.length / AttackSpeed;

                SerializedProperty swipeList = serialized.FindProperty("attackSwipes");
                swipeList.arraySize = clips.swipes.Length;
                for (int i = 0; i < clips.swipes.Length; i++)
                {
                    SerializedProperty item = swipeList.GetArrayElementAtIndex(i);
                    item.FindPropertyRelative("start").floatValue = clips.swipes[i].start;
                    item.FindPropertyRelative("end").floatValue = clips.swipes[i].end;
                    item.FindPropertyRelative("rightHand").boolValue = clips.swipes[i].rightHand;
                }
                serialized.FindProperty("attackReachPoint").vector2Value = clips.attackReach;
                serialized.FindProperty("hitSeconds").floatValue = (clips.hit.length - clips.hitEntry) / HitSpeed;
                serialized.FindProperty("naturalWalkSpeed").floatValue = MeasureNaturalSpeed(modelAsset, clips.walk, "andar", FallbackWalkSpeed, 3f);
                serialized.FindProperty("naturalRunSpeed").floatValue = clips.run != null ? MeasureNaturalSpeed(modelAsset, clips.run, "correr", FallbackRunSpeed, 6f) : 0f;
                serialized.FindProperty("naturalRunSpeedAlt").floatValue = clips.runAlt != null ? MeasureNaturalSpeed(modelAsset, clips.runAlt, "correr (Running Crawl)", FallbackRunSpeed, 6f) : 0f;
                serialized.FindProperty("screamSeconds").floatValue = clips.scream != null ? clips.scream.length : 0f;

                // Giro no lugar: graus por segundo do clipe (para o ritmo da animação acompanhar o giro do código).
                serialized.FindProperty("naturalTurnRate").floatValue = clips.HasTurns
                    ? 0.5f * (MeasureTurnRate(clips.turnLeft, "esquerda") + MeasureTurnRate(clips.turnRight, "direita"))
                    : 0f;

                // Queda: tempo até voltar a andar (os dois clipes com os fades entre eles) e se o clipe já leva o corpo para trás sozinho.
                if (clips.HasKnockdown)
                {
                    // Queda até o ponto de saída + o levantar a partir do ponto de entrada (o fade entre eles sobrepõe os dois).
                    serialized.FindProperty("knockdownSeconds").floatValue = clips.KnockdownExit + clips.getUp.length - clips.GetUpEntry;
                    serialized.FindProperty("knockdownFallSeconds").floatValue = clips.KnockdownExit + clips.Fade("KnockDown", "GetUp", ExitFade);
                    float travel = MeasureRootSpeed(modelAsset, clips.knockdown) * clips.knockdown.length * Scale;
                    bool ownTravel = travel >= KnockdownOwnTravel;
                    serialized.FindProperty("knockdownPushFraction").floatValue = ownTravel ? 0f : 1f;
                    Debug.Log($"Mulher Zumbi: queda leva o corpo {travel:0.00} m para trás no próprio clipe ({(ownTravel ? "sem empurrão extra" : "com empurrão por código")}).");
                }
                else
                {
                    serialized.FindProperty("knockdownSeconds").floatValue = 0f;
                }

                serialized.FindProperty("deathSeconds").floatValue = clips.death.length;
                serialized.FindProperty("getUpSeconds").floatValue = clips.HasKnockdown ? clips.getUp.length - clips.GetUpEntry : 0f;
                serialized.FindProperty("getUpRisenPhase").floatValue = clips.getUpRisen;
                serialized.FindProperty("reviveRisenPhase").floatValue = clips.reviveRisen;
                serialized.FindProperty("hitStartYaw").floatValue = clips.hitStartYaw;
                serialized.FindProperty("deathStartYaw").floatValue = clips.deathStartYaw;

                // Giro do corpo em cada passagem entre poses (o Zombie aplica no objeto na hora da passagem).
                SerializedProperty handoffList = serialized.FindProperty("poseHandoffs");
                handoffList.arraySize = clips.handoffs.Count;
                for (int i = 0; i < clips.handoffs.Count; i++)
                {
                    SerializedProperty item = handoffList.GetArrayElementAtIndex(i);
                    item.FindPropertyRelative("from").stringValue = clips.handoffs[i].from;
                    item.FindPropertyRelative("to").stringValue = clips.handoffs[i].to;
                    item.FindPropertyRelative("yaw").floatValue = clips.handoffs[i].yaw;
                }
                serialized.FindProperty("reviveSeconds").floatValue = clips.revive != null ? clips.revive.length - clips.MinReviveEntry : 0f;

                // Altura de cada osso quando encosta no chão (ver Zombie.FitToGround), medida em todas as animações.
                float[] clearances = MeasureContactClearances(modelAsset, clips);
                SerializedProperty clearanceList = serialized.FindProperty("contactClearances");
                clearanceList.arraySize = clearances.Length;
                for (int i = 0; i < clearances.Length; i++) clearanceList.GetArrayElementAtIndex(i).floatValue = clearances[i];

                serialized.ApplyModifiedPropertiesWithoutUndo();

                // Percepção e decisão (fase 2): perseguição sem NavMesh.
                root.AddComponent<ZombieBrain>();

                GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);

                // O controller foi apagado e recriado: ao apagar, o Unity reimporta o prefab com a referência QUEBRADA; se o arquivo do prefab
                // sai idêntico ao anterior, não há nova importação e ele fica sem controller (a zumbi foi para o celular sem animação e sem
                // nenhum clipe na build). Força a reimportação e confere.
                AssetDatabase.ImportAsset(PrefabPath, ImportAssetOptions.ForceUpdate);
                prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
                Animator saved = prefab != null ? prefab.GetComponentInChildren<Animator>(true) : null;
                if (saved == null || saved.runtimeAnimatorController == null)
                {
                    Debug.LogError($"Mulher Zumbi: o prefab ficou SEM Animator Controller (ela ficaria sem animação). Clique com o botão direito em '{PrefabPath}' > Reimport e rode o menu de novo.");
                }

                Debug.Log($"Mulher Zumbi: altura medida {height:0.00} m (escala {Scale}x), cápsula de raio {capsule.radius:0.00} m.");
                return prefab;
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        /// <summary>
        /// Velocidade natural de um clipe de locomoção na escala do prefab (m/s): nela os pés não deslizam. 1º o DESLOCAMENTO do próprio clipe
        /// (curva RootT do humanoide: comprimento do caminho ÷ duração × humanScale; o mais preciso, e o único certo no Running Crawl, em
        /// que as mãos também apoiam); clipe "In Place" (sem deslocamento) = pés apoiados (mesmo método do Player); senão, o típico.
        /// </summary>
        private static float MeasureNaturalSpeed(GameObject modelAsset, AnimationClip clip, string label, float fallback, float max)
        {
            float natural = MeasureRootSpeed(modelAsset, clip);
            string source = "deslocamento do clipe";

            if (natural < 0.3f)
            {
                Vector2[] measured = PlayerBuilder.MeasureBodyVelocities(modelAsset, new[] { clip });
                natural = measured != null ? measured[0].magnitude : 0f;
                source = "pés apoiados (clipe sem deslocamento)";
            }

            if (natural < 0.2f || natural > max)
            {
                natural = fallback;
                source = "valor típico (medição falhou)";
            }

            float scaled = natural * Scale;
            Debug.Log($"Mulher Zumbi: {label} natural {natural:0.00} m/s na escala 1 = {scaled:0.00} m/s na escala {Scale}x ({source}). " +
                      "Jogador: anda a ~5,5 m/s e corre a ~8,5 m/s (a corrida dela tem teto de 8 m/s).");
            return scaled;
        }

        /// <summary>
        /// Tapas do ataque: trechos do clipe em que uma mão se move rápido em relação ao quadril (acima de 50% do pico daquela mão; só mãos
        /// cujo pico passa de metade do pico geral, para ignorar a mão parada). Trechos separados por menos de 3 amostras se juntam; trechos de
        /// 1 amostra são ruído. Sem medida, usa os do projeto antigo (eventos: esquerda 0,097–0,142, direita 0,302–0,346).
        /// </summary>
        private static Zombie.Swipe[] MeasureSwipes(GameObject modelAsset, AnimationClip clip)
        {
            Zombie.Swipe[] fallback =
            {
                new Zombie.Swipe { start = 0.097f, end = 0.142f, rightHand = false },
                new Zombie.Swipe { start = 0.302f, end = 0.346f, rightHand = true }
            };

            const int Samples = 120;
            GameObject temp = null;
            try
            {
                if (modelAsset == null) throw new System.InvalidOperationException("modelo não encontrado");

                temp = (GameObject)Object.Instantiate(modelAsset);
                temp.hideFlags = HideFlags.HideAndDontSave;

                Animator probe = temp.GetComponent<Animator>();
                if (probe == null || !probe.isHuman) throw new System.InvalidOperationException("modelo sem Animator humanoide");

                Transform hips = probe.GetBoneTransform(HumanBodyBones.Hips);
                Transform[] hands = { probe.GetBoneTransform(HumanBodyBones.LeftHand), probe.GetBoneTransform(HumanBodyBones.RightHand) };
                if (hips == null || hands[0] == null || hands[1] == null) throw new System.InvalidOperationException("ossos não encontrados");

                Vector3[,] position = new Vector3[2, Samples + 1];
                for (int i = 0; i <= Samples; i++)
                {
                    temp.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                    clip.SampleAnimation(temp, clip.length * i / Samples);
                    Vector3 hipsLocal = temp.transform.InverseTransformPoint(hips.position);
                    for (int h = 0; h < 2; h++) position[h, i] = temp.transform.InverseTransformPoint(hands[h].position) - hipsLocal;
                }

                float dt = clip.length / Samples;
                float[,] speed = new float[2, Samples + 1];
                float[] peak = new float[2];
                for (int h = 0; h < 2; h++)
                {
                    for (int i = 1; i <= Samples; i++)
                    {
                        speed[h, i] = (position[h, i] - position[h, i - 1]).magnitude / dt;
                        peak[h] = Mathf.Max(peak[h], speed[h, i]);
                    }
                }

                float globalPeak = Mathf.Max(peak[0], peak[1]);
                if (globalPeak < 1f) throw new System.InvalidOperationException($"mãos sem movimento rápido (pico {globalPeak:0.0} m/s)");

                List<Zombie.Swipe> result = new List<Zombie.Swipe>();
                for (int h = 0; h < 2; h++)
                {
                    if (peak[h] < 0.5f * globalPeak) continue;

                    float threshold = 0.5f * peak[h];
                    int start = -1;
                    int lastFast = -10;
                    for (int i = 1; i <= Samples + 1; i++)
                    {
                        bool fast = i <= Samples && speed[h, i] >= threshold;
                        if (fast)
                        {
                            if (start < 0) start = i;
                            lastFast = i;
                            continue;
                        }

                        // Pequenas quedas de velocidade no meio do tapa não o dividem em dois.
                        if (start < 0 || (i <= Samples && i - lastFast < 3)) continue;

                        if (lastFast - start >= 1)
                        {
                            result.Add(new Zombie.Swipe { start = (start - 1f) / Samples, end = (float)lastFast / Samples, rightHand = h == 1 });
                        }

                        start = -1;
                    }
                }

                if (result.Count == 0 || result.Count > 8) throw new System.InvalidOperationException($"{result.Count} tapas encontrados");

                result.Sort((a, b) => a.start.CompareTo(b.start));
                List<string> text = new List<string>();
                foreach (Zombie.Swipe swipe in result) text.Add($"{(swipe.rightHand ? "direita" : "esquerda")} {swipe.start:0.000}–{swipe.end:0.000}");
                Debug.Log($"Mulher Zumbi: tapas medidos no ataque: {string.Join(", ", text)} (projeto antigo: esquerda 0,097–0,142, direita 0,302–0,346).");
                return result.ToArray();
            }
            catch (System.Exception e)
            {
                Debug.LogWarning($"Mulher Zumbi: não consegui medir os tapas do ataque ({e.Message}); usando os do projeto antigo.");
                return fallback;
            }
            finally
            {
                if (temp != null) Object.DestroyImmediate(temp);
            }
        }

        /// <summary>
        /// Até onde a mão chega num tapa, para ela só atacar de onde ACERTA: em cada janela de tapa, a posição da mão daquele tapa em
        /// relação ao quadril (frente = z, lado = x) mais o quanto o próprio clipe já avançou o corpo (curva RootT do humanoide, × humanScale;
        /// no jogo o avanço é root motion). Devolve o ponto com a maior distância de ataque possível para um jogador de raio típico (x = lado,
        /// y = frente, m na escala do prefab). Sem medida: 1,3 m à frente (alcance típico do braço na escala 2x).
        /// </summary>
        private static Vector2 MeasureAttackReach(GameObject modelAsset, AnimationClip clip, Zombie.Swipe[] swipes)
        {
            Vector2 fallback = new Vector2(0f, 1.3f);
            const int SamplesPerSwipe = 12;
            const float TypicalReach = 0.6f + 0.3f; // raio do jogador (escala 2x) + metade do raio do tapa: só para escolher o melhor ponto

            GameObject temp = null;
            try
            {
                if (modelAsset == null || clip == null || swipes == null || swipes.Length == 0) throw new System.InvalidOperationException("sem clipe ou tapas");

                AnimationCurve rootX = AnimationUtility.GetEditorCurve(clip, EditorCurveBinding.FloatCurve(string.Empty, typeof(Animator), "RootT.x"));
                AnimationCurve rootZ = AnimationUtility.GetEditorCurve(clip, EditorCurveBinding.FloatCurve(string.Empty, typeof(Animator), "RootT.z"));

                temp = (GameObject)Object.Instantiate(modelAsset);
                temp.hideFlags = HideFlags.HideAndDontSave;
                Animator probe = temp.GetComponent<Animator>();
                if (probe == null || !probe.isHuman) throw new System.InvalidOperationException("modelo sem Animator humanoide");

                float humanScale = probe.humanScale;
                if (humanScale < 0.5f || humanScale > 2f) humanScale = 1f;

                Transform hips = probe.GetBoneTransform(HumanBodyBones.Hips);
                Transform left = probe.GetBoneTransform(HumanBodyBones.LeftHand);
                Transform right = probe.GetBoneTransform(HumanBodyBones.RightHand);
                if (hips == null || left == null || right == null) throw new System.InvalidOperationException("ossos não encontrados");

                float x0 = rootX != null ? rootX.Evaluate(0f) : 0f;
                float z0 = rootZ != null ? rootZ.Evaluate(0f) : 0f;

                Vector2 best = Vector2.zero;
                float bestDistance = float.MinValue;
                foreach (Zombie.Swipe swipe in swipes)
                {
                    Transform hand = swipe.rightHand ? right : left;
                    for (int i = 0; i <= SamplesPerSwipe; i++)
                    {
                        float time = Mathf.Lerp(swipe.start, swipe.end, (float)i / SamplesPerSwipe) * clip.length;
                        temp.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                        clip.SampleAnimation(temp, time);

                        Vector3 local = temp.transform.InverseTransformPoint(hand.position) - temp.transform.InverseTransformPoint(hips.position);
                        float travelX = rootX != null ? (rootX.Evaluate(time) - x0) * humanScale : 0f;
                        float travelZ = rootZ != null ? (rootZ.Evaluate(time) - z0) * humanScale : 0f;
                        Vector2 point = new Vector2(local.x + travelX, local.z + travelZ) * Scale;

                        // Distância de centro a centro da qual este ponto da mão ainda encosta num jogador de raio típico.
                        float side = Mathf.Min(Mathf.Abs(point.x), TypicalReach * 0.9f);
                        float distance = point.y + Mathf.Sqrt(TypicalReach * TypicalReach - side * side);
                        if (distance > bestDistance)
                        {
                            bestDistance = distance;
                            best = point;
                        }
                    }
                }

                if (best.y < 0.3f || best.y > 4f) throw new System.InvalidOperationException($"alcance estranho ({best.y:0.00} m)");

                Debug.Log($"Mulher Zumbi: a mão alcança {best.y:0.00} m à frente ({best.x:0.00} m de lado) no tapa: ela ataca a ~{bestDistance:0.00} m do jogador (antes 2,8 m fixos).");
                return best;
            }
            catch (System.Exception e)
            {
                Debug.LogWarning($"Mulher Zumbi: não consegui medir o alcance do ataque ({e.Message}); usando {fallback.y:0.0} m à frente.");
                return fallback;
            }
            finally
            {
                if (temp != null) Object.DestroyImmediate(temp);
            }
        }

        /// <summary>
        /// Giro (graus/s) de um clipe de giro no lugar, pela curva de rotação da raiz do humanoide (RootQ), somando o giro quadro a quadro
        /// (vale para mais de 180°). Sem a curva ou sem giro, considera 90° na duração do clipe (o típico do Mixamo "Left/Right Turn").
        /// </summary>
        private static float MeasureTurnRate(AnimationClip clip, string label)
        {
            const int Samples = 60;
            AnimationCurve qx = AnimationUtility.GetEditorCurve(clip, EditorCurveBinding.FloatCurve(string.Empty, typeof(Animator), "RootQ.x"));
            AnimationCurve qy = AnimationUtility.GetEditorCurve(clip, EditorCurveBinding.FloatCurve(string.Empty, typeof(Animator), "RootQ.y"));
            AnimationCurve qz = AnimationUtility.GetEditorCurve(clip, EditorCurveBinding.FloatCurve(string.Empty, typeof(Animator), "RootQ.z"));
            AnimationCurve qw = AnimationUtility.GetEditorCurve(clip, EditorCurveBinding.FloatCurve(string.Empty, typeof(Animator), "RootQ.w"));

            float total = 0f;
            if (qx != null && qy != null && qz != null && qw != null && clip.length > 0.01f)
            {
                float Yaw(float t) => new Quaternion(qx.Evaluate(t), qy.Evaluate(t), qz.Evaluate(t), qw.Evaluate(t)).normalized.eulerAngles.y;

                float previous = Yaw(0f);
                for (int i = 1; i <= Samples; i++)
                {
                    float yaw = Yaw(clip.length * i / Samples);
                    total += Mathf.DeltaAngle(previous, yaw);
                    previous = yaw;
                }
            }

            float degrees = Mathf.Abs(total);
            if (degrees < 15f)
            {
                degrees = 90f;
                Debug.LogWarning($"Mulher Zumbi: não consegui medir o giro do clipe ({label}); considerando 90° em {clip.length:0.00} s.");
            }

            float rate = degrees / Mathf.Max(0.1f, clip.length);
            Debug.Log($"Mulher Zumbi: giro no lugar ({label}) {degrees:0}° em {clip.length:0.00} s = {rate:0} °/s.");
            return rate;
        }

        // Ossos usados para comparar duas poses (posição em relação ao quadril).
        private static readonly HumanBodyBones[] PoseBones =
        {
            HumanBodyBones.Head, HumanBodyBones.Chest, HumanBodyBones.LeftUpperArm, HumanBodyBones.RightUpperArm, HumanBodyBones.LeftLowerArm,
            HumanBodyBones.RightLowerArm, HumanBodyBones.LeftHand, HumanBodyBones.RightHand, HumanBodyBones.LeftUpperLeg, HumanBodyBones.RightUpperLeg,
            HumanBodyBones.LeftLowerLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.LeftFoot, HumanBodyBones.RightFoot
        };

        /// <summary>
        /// Mede o giro do corpo em cada passagem entre poses em que o corpo está no chão ou levantando. Os clipes foram baixados cada um
        /// com a sua orientação (o Stand Up começava deitado para o lado oposto ao do fim do Roll Kicking: o corpo dava um giro de 180°
        /// no fade). Do chão para um levantar: o MELHOR PONTO de saída/entrada e o giro que alinha as duas poses (FindFloorHandoff, ossos em relação
        /// ao quadril); para B = andar, para onde o corpo de pé está virado no fim de A (StandingYaw). O Zombie gira o objeto nessa hora.
        /// </summary>
        private static void MeasurePoseHandoffs(GameObject modelAsset, ClipSet clips)
        {
            List<string> text = new List<string>();

            void Add(string from, string to, float yaw)
            {
                if (Mathf.Abs(yaw) < 3f) yaw = 0f;
                clips.handoffs.Add(new Zombie.PoseHandoff { from = from, to = to, yaw = yaw });
                text.Add($"{from} -> {to} {yaw:0}°{(clips.IsCut(from, to) ? " (corte seco)" : string.Empty)}");
            }

            void AddFloor(string from, string to, PoseMatch match, string what)
            {
                Add(from, to, match.yaw);
                text.Add($"  [{what}: sai em {match.fromTime:0.00} s, entra em {match.toTime:0.00} s, diferença média {match.rms * Scale:0.00} m]");
            }

            try
            {
                // Passagens do chão (giro + ponto de saída/entrada). Medidas antes das outras: o IsCut delas depende do floorMeasured.
                clips.floorMeasured = true;
                if (clips.HasKnockdown)
                {
                    // A queda (Roll Kicking) termina erguida de quatro apoios; o Stand Up começa deitado: procura o par de instantes em que as
                    // poses deitadas mais se parecem (da 2ª parte da queda e do começo do levantar).
                    float knockLength = clips.knockdown.length;
                    PoseMatch knock = FindFloorHandoff(modelAsset, clips.knockdown, 0.3f * knockLength, knockLength - FloorHandoffFade, false,
                                                       clips.getUp, Mathf.Min(1.2f, 0.4f * clips.getUp.length));
                    clips.knockdownExit = knock.fromTime;
                    clips.getUpEntry = knock.toTime;
                    AddFloor("KnockDown", "GetUp", knock, $"queda de {knockLength:0.00} s");

                    // Vida extra com ela caída: a pose parada da queda (DeadKnock) é a mesma do ponto de saída, então levanta pela mesma passagem;
                    // a do levantar (DeadGetUp) já é a pose de entrada dele (sem giro).
                    Add("DeadKnock", "GetUp", knock.yaw);
                }

                if (clips.revive != null)
                {
                    float reviveSearch = Mathf.Min(1.2f, 0.4f * clips.revive.length);
                    PoseMatch death = FindFloorHandoff(modelAsset, clips.death, clips.death.length, clips.death.length, true, clips.revive, reviveSearch);
                    clips.reviveEntry["Death"] = death.toTime;
                    AddFloor("Death", "Revive", death, "morte -> Zombie Stand Up 2");
                }

                // Levantando: a partir de onde ela já está de pé o bastante para reagir a golpes (e morrer de pé), e para onde a reação e a
                // morte olham no começo (o Zombie gira o corpo na passagem pela pose medida ao vivo).
                float standHips = MeasureHipsHeight(modelAsset, clips.hit, 0f);
                if (clips.HasKnockdown) clips.getUpRisen = MeasureRisenPhase(modelAsset, clips.getUp, standHips, "levantar da queda");
                if (clips.revive != null) clips.reviveRisen = MeasureRisenPhase(modelAsset, clips.revive, standHips, "levantar da vida extra");
                clips.hitStartYaw = StandingYaw(modelAsset, clips.hit, clips.hitEntry);
                clips.deathStartYaw = StandingYaw(modelAsset, clips.death, 0f);

                // Para onde a pose de descanso (parada ou andar) olha no espaço do modelo: o giro da passagem é a diferença.
                float restYaw = clips.idle != null ? StandingYaw(modelAsset, clips.idle, 0f) : 0f;
                if (clips.HasKnockdown) Add("GetUp", clips.RestName, Mathf.DeltaAngle(restYaw, StandingYaw(modelAsset, clips.getUp, clips.getUp.length)));
                if (clips.revive != null) Add("Revive", clips.RestName, Mathf.DeltaAngle(restYaw, StandingYaw(modelAsset, clips.revive, clips.revive.length)));
            }
            catch (System.Exception e)
            {
                clips.handoffs.Clear();
                clips.floorMeasured = false;
                clips.reviveEntry.Clear();
                clips.getUpRisen = 1f;
                clips.reviveRisen = 1f;
                Debug.LogWarning($"Mulher Zumbi: não consegui medir as passagens entre as poses de queda/levantar ({e.Message}); ficam como corte seco no fim dos clipes, sem correção de giro.");
                return;
            }

            if (text.Count > 0) Debug.Log($"Mulher Zumbi: passagens entre poses (giro do corpo; do chão para o levantar com fade de {FloorHandoffFade:0.0} s): {string.Join(", ", text)}.");
        }

        /// <summary>
        /// Onde o tranco da reação a golpe começa (s): a cabeça, em relação ao meio dos pés, acelera até o pico de velocidade; o começo é o
        /// último ponto antes do pico abaixo de HitOnsetFraction dele, menos um quadro (o movimento já aparece no 1º frame). Os clipes do
        /// Mixamo começam com o corpo quase parado: entrar do começo fazia o golpe "passar" e só depois vir a reação.
        /// </summary>
        private static float MeasureReactionOnset(GameObject modelAsset, AnimationClip clip)
        {
            const float Rate = 60f;
            GameObject temp = null;
            try
            {
                temp = (GameObject)Object.Instantiate(modelAsset);
                temp.hideFlags = HideFlags.HideAndDontSave;
                Animator probe = temp.GetComponent<Animator>();
                Transform head = probe != null && probe.isHuman ? probe.GetBoneTransform(HumanBodyBones.Head) : null;
                Transform leftFoot = probe != null && probe.isHuman ? probe.GetBoneTransform(HumanBodyBones.LeftFoot) : null;
                Transform rightFoot = probe != null && probe.isHuman ? probe.GetBoneTransform(HumanBodyBones.RightFoot) : null;
                if (head == null || leftFoot == null || rightFoot == null) throw new System.InvalidOperationException("ossos não encontrados");

                // Só a 1ª parte do clipe (o tranco está no começo; o resto é a volta à pose).
                int count = Mathf.Max(3, Mathf.CeilToInt(clip.length * 0.6f * Rate));
                Vector3[] points = new Vector3[count + 1];
                for (int i = 0; i <= count; i++)
                {
                    temp.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                    clip.SampleAnimation(temp, Mathf.Min(clip.length, i / Rate));
                    Vector3 feet = temp.transform.InverseTransformPoint((leftFoot.position + rightFoot.position) * 0.5f);
                    points[i] = temp.transform.InverseTransformPoint(head.position) - feet;
                }

                float[] speed = new float[count];
                int peak = 0;
                for (int i = 0; i < count; i++)
                {
                    speed[i] = (points[i + 1] - points[i]).magnitude * Rate;
                    if (speed[i] > speed[peak]) peak = i;
                }

                if (speed[peak] < 0.05f)
                {
                    Debug.Log("Mulher Zumbi: reação a golpe sem tranco claro no clipe; entra do começo.");
                    return 0f;
                }

                int onset = peak;
                while (onset > 0 && speed[onset - 1] > HitOnsetFraction * speed[peak]) onset--;
                float entry = Mathf.Clamp((onset - 1) / Rate, 0f, clip.length * HitEntryMaxFraction);
                Debug.Log($"Mulher Zumbi: reação a golpe: tranco começa em {onset / Rate:0.00} s (pico {peak / Rate:0.00} s, {speed[peak]:0.0} m/s na escala 1) de " +
                          $"{clip.length:0.00} s; a reação entra em {entry:0.00} s ({entry / Mathf.Max(0.01f, clip.length):0.00} do clipe), " +
                          $"pulando {entry / HitSpeed:0.00} s de quadros parados na tela.");
                return entry;
            }
            catch (System.Exception e)
            {
                Debug.LogWarning($"Mulher Zumbi: não consegui medir o começo do tranco da reação a golpe ({e.Message}); entra do começo do clipe.");
                return 0f;
            }
            finally
            {
                if (temp != null) Object.DestroyImmediate(temp);
            }
        }

        // Altura do quadril (m, escala 1, acima da origem do modelo) num instante de um clipe.
        private static float MeasureHipsHeight(GameObject modelAsset, AnimationClip clip, float time)
        {
            GameObject temp = null;
            try
            {
                temp = (GameObject)Object.Instantiate(modelAsset);
                temp.hideFlags = HideFlags.HideAndDontSave;
                Animator probe = temp.GetComponent<Animator>();
                Transform hips = probe != null && probe.isHuman ? probe.GetBoneTransform(HumanBodyBones.Hips) : null;
                if (hips == null) throw new System.InvalidOperationException("quadril não encontrado");

                temp.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                clip.SampleAnimation(temp, Mathf.Clamp(time, 0f, clip.length));
                return temp.transform.InverseTransformPoint(hips.position).y;
            }
            finally
            {
                if (temp != null) Object.DestroyImmediate(temp);
            }
        }

        /// <summary>
        /// Ponto (0 a 1) de um levantar a partir do qual ela fica de pé o bastante até o fim: quadril a pelo menos RiseHipsFraction da altura
        /// em pé e tronco a menos de RiseTorsoAngle da vertical. Daí em diante um golpe toca a reação curta (e o golpe fatal, a morte de pé)
        /// sem o corpo "pular" do chão. 1 = nunca (o golpe só tira vida durante todo o levantar).
        /// </summary>
        private static float MeasureRisenPhase(GameObject modelAsset, AnimationClip clip, float standHips, string label)
        {
            const int Samples = 60;
            GameObject temp = null;
            try
            {
                temp = (GameObject)Object.Instantiate(modelAsset);
                temp.hideFlags = HideFlags.HideAndDontSave;
                Animator probe = temp.GetComponent<Animator>();
                Transform hips = probe != null && probe.isHuman ? probe.GetBoneTransform(HumanBodyBones.Hips) : null;
                Transform head = probe != null && probe.isHuman ? probe.GetBoneTransform(HumanBodyBones.Head) : null;
                if (hips == null || head == null || standHips <= 0.1f) throw new System.InvalidOperationException("ossos ou altura em pé não encontrados");

                bool[] risen = new bool[Samples + 1];
                for (int i = 0; i <= Samples; i++)
                {
                    temp.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                    clip.SampleAnimation(temp, clip.length * i / Samples);
                    Vector3 hipsLocal = temp.transform.InverseTransformPoint(hips.position);
                    Vector3 spine = temp.transform.InverseTransformPoint(head.position) - hipsLocal;
                    risen[i] = hipsLocal.y >= RiseHipsFraction * standHips && Vector3.Angle(Vector3.up, spine) <= RiseTorsoAngle;
                }

                // O 1º ponto a partir do qual ela fica de pé até o fim.
                int first = Samples + 1;
                for (int i = Samples; i >= 0 && risen[i]; i--) first = i;

                float phase = first > Samples ? 1f : (float)first / Samples;
                Debug.Log(first > Samples
                    ? $"Mulher Zumbi: {label}: não fica de pé o bastante no clipe; golpes durante ele só tiram vida."
                    : $"Mulher Zumbi: {label}: de pé o bastante a partir de {phase * clip.length:0.00} s de {clip.length:0.00} s ({phase:0.00}); daí em diante golpes tocam a reação curta.");
                return phase;
            }
            catch (System.Exception e)
            {
                Debug.LogWarning($"Mulher Zumbi: não consegui medir quando ela fica de pé no {label} ({e.Message}); golpes durante ele só tiram vida.");
                return 1f;
            }
            finally
            {
                if (temp != null) Object.DestroyImmediate(temp);
            }
        }

        /// <summary>Par de instantes (s) escolhido para passar de uma pose a outra, o giro (graus) que alinha as duas e a diferença média (m, escala 1).</summary>
        private struct PoseMatch
        {
            public float fromTime;
            public float toTime;
            public float yaw;
            public float rms;
        }

        /// <summary>
        /// Procura o melhor ponto para passar do clipe 'a' para o 'b' com um fade de <see cref="FloorHandoffFade"/>: o instante de saída em 'a'
        /// (entre aMin e aMax; 'aStatic' = 'a' fica parado em aMin, como a pose final da morte ou um estado congelado) e o de entrada em 'b'
        /// (entre 0 e bMax) cujas poses, alinhadas por um giro no eixo vertical, mais se parecem NO COMEÇO, NO MEIO E NO FIM do fade (as duas
        /// continuam andando durante ele). Poses comparadas pelos ossos em relação ao quadril, com o giro que melhor alinha as duas.
        /// </summary>
        private static PoseMatch FindFloorHandoff(GameObject modelAsset, AnimationClip a, float aMin, float aMax, bool aStatic, AnimationClip b, float bMax)
        {
            int span = Mathf.Max(1, Mathf.RoundToInt(FloorHandoffFade / PoseStep));
            int[] checkpoints = { 0, span / 2, span };

            aMin = Mathf.Clamp(aMin, 0f, a.length);
            aMax = aStatic ? aMin : Mathf.Clamp(aMax, aMin, a.length);
            bMax = Mathf.Clamp(bMax, 0f, b.length);

            Vector3[][] posesA = SamplePoses(modelAsset, a, aMin, aStatic ? aMin : Mathf.Min(a.length, aMax + FloorHandoffFade));
            Vector3[][] posesB = SamplePoses(modelAsset, b, 0f, Mathf.Min(b.length, bMax + FloorHandoffFade));
            int candidatesA = aStatic ? 1 : Mathf.Min(posesA.Length, Mathf.FloorToInt((aMax - aMin) / PoseStep) + 1);
            int candidatesB = Mathf.Min(posesB.Length, Mathf.FloorToInt(bMax / PoseStep) + 1);

            // Giros testados de 2 em 2 graus (refino depois, só no melhor par).
            const int YawSteps = 180;
            float[] cos = new float[YawSteps];
            float[] sin = new float[YawSteps];
            for (int y = 0; y < YawSteps; y++)
            {
                float radians = (-180f + 2f * y) * Mathf.Deg2Rad;
                cos[y] = Mathf.Cos(radians);
                sin[y] = Mathf.Sin(radians);
            }

            float Error(int i, int j, float c, float s)
            {
                float sum = 0f;
                foreach (int k in checkpoints)
                {
                    Vector3[] pa = posesA[aStatic ? 0 : Mathf.Min(i + k, posesA.Length - 1)];
                    Vector3[] pb = posesB[Mathf.Min(j + k, posesB.Length - 1)];
                    for (int bone = 0; bone < pa.Length; bone++)
                    {
                        // Giro em volta de y (o mesmo de Quaternion.Euler(0, yaw, 0) * v).
                        Vector3 v = pb[bone];
                        float dx = v.x * c + v.z * s - pa[bone].x;
                        float dy = v.y - pa[bone].y;
                        float dz = -v.x * s + v.z * c - pa[bone].z;
                        sum += dx * dx + dy * dy + dz * dz;
                    }
                }

                return sum;
            }

            int bestI = 0, bestJ = 0;
            float bestYaw = 0f;
            float bestError = float.MaxValue;
            for (int i = 0; i < candidatesA; i++)
            {
                for (int j = 0; j < candidatesB; j++)
                {
                    for (int y = 0; y < YawSteps; y++)
                    {
                        float error = Error(i, j, cos[y], sin[y]);
                        if (error < bestError)
                        {
                            bestError = error;
                            bestI = i;
                            bestJ = j;
                            bestYaw = -180f + 2f * y;
                        }
                    }
                }
            }

            float coarse = bestYaw;
            for (float yaw = coarse - 2f; yaw <= coarse + 2f; yaw += 0.1f)
            {
                float radians = yaw * Mathf.Deg2Rad;
                float error = Error(bestI, bestJ, Mathf.Cos(radians), Mathf.Sin(radians));
                if (error < bestError)
                {
                    bestError = error;
                    bestYaw = yaw;
                }
            }

            int samples = checkpoints.Length * posesA[0].Length;
            return new PoseMatch
            {
                fromTime = aStatic ? aMin : aMin + bestI * PoseStep,
                toTime = bestJ * PoseStep,
                yaw = Mathf.DeltaAngle(0f, bestYaw),
                rms = Mathf.Sqrt(bestError / samples)
            };
        }

        // Poses (ossos de PoseBones em relação ao quadril) de um clipe de 'from' a 'to' s, a cada PoseStep, com um só modelo temporário.
        private static Vector3[][] SamplePoses(GameObject modelAsset, AnimationClip clip, float from, float to)
        {
            int count = Mathf.Max(1, Mathf.FloorToInt((to - from) / PoseStep + 0.001f) + 1);
            Vector3[][] poses = new Vector3[count][];

            GameObject temp = null;
            try
            {
                temp = (GameObject)Object.Instantiate(modelAsset);
                temp.hideFlags = HideFlags.HideAndDontSave;
                Animator probe = temp.GetComponent<Animator>();
                if (probe == null || !probe.isHuman) throw new System.InvalidOperationException("modelo sem Animator humanoide");

                Transform hips = probe.GetBoneTransform(HumanBodyBones.Hips);
                if (hips == null) throw new System.InvalidOperationException("quadril não encontrado");

                Transform[] bones = new Transform[PoseBones.Length];
                for (int b = 0; b < PoseBones.Length; b++)
                {
                    bones[b] = probe.GetBoneTransform(PoseBones[b]);
                    if (bones[b] == null) throw new System.InvalidOperationException($"osso {PoseBones[b]} não encontrado");
                }

                for (int i = 0; i < count; i++)
                {
                    temp.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                    clip.SampleAnimation(temp, Mathf.Clamp(from + i * PoseStep, 0f, clip.length));

                    Vector3 origin = temp.transform.InverseTransformPoint(hips.position);
                    Vector3[] pose = new Vector3[bones.Length];
                    for (int b = 0; b < bones.Length; b++) pose[b] = temp.transform.InverseTransformPoint(bones[b].position) - origin;
                    poses[i] = pose;
                }

                return poses;
            }
            finally
            {
                if (temp != null) Object.DestroyImmediate(temp);
            }
        }

        // Para onde o corpo DE PÉ está virado (graus em relação à frente do modelo) num ponto de um clipe: perpendicular à linha que liga
        // os lados do corpo (quadris e ombros).
        private static float StandingYaw(GameObject modelAsset, AnimationClip clip, float time)
        {
            Vector3[] pose = SamplePose(modelAsset, clip, time);
            int leftUpperArm = System.Array.IndexOf(PoseBones, HumanBodyBones.LeftUpperArm);
            int rightUpperArm = System.Array.IndexOf(PoseBones, HumanBodyBones.RightUpperArm);
            int leftUpperLeg = System.Array.IndexOf(PoseBones, HumanBodyBones.LeftUpperLeg);
            int rightUpperLeg = System.Array.IndexOf(PoseBones, HumanBodyBones.RightUpperLeg);

            Vector3 lateral = pose[rightUpperArm] - pose[leftUpperArm] + pose[rightUpperLeg] - pose[leftUpperLeg];
            lateral.y = 0f;
            if (lateral.sqrMagnitude < 0.0001f) throw new System.InvalidOperationException($"pose sem lados em '{clip.name}'");

            Vector3 facing = Vector3.Cross(lateral, Vector3.up);
            return Vector3.SignedAngle(Vector3.forward, facing, Vector3.up);
        }

        // Posição dos ossos de PoseBones em relação ao quadril (espaço do modelo, escala 1) num ponto de um clipe.
        private static Vector3[] SamplePose(GameObject modelAsset, AnimationClip clip, float time)
        {
            GameObject temp = null;
            try
            {
                temp = (GameObject)Object.Instantiate(modelAsset);
                temp.hideFlags = HideFlags.HideAndDontSave;
                Animator probe = temp.GetComponent<Animator>();
                if (probe == null || !probe.isHuman) throw new System.InvalidOperationException("modelo sem Animator humanoide");

                Transform hips = probe.GetBoneTransform(HumanBodyBones.Hips);
                if (hips == null) throw new System.InvalidOperationException("quadril não encontrado");

                temp.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                clip.SampleAnimation(temp, Mathf.Clamp(time, 0f, clip.length));

                Vector3 origin = temp.transform.InverseTransformPoint(hips.position);
                Vector3[] pose = new Vector3[PoseBones.Length];
                for (int i = 0; i < PoseBones.Length; i++)
                {
                    Transform bone = probe.GetBoneTransform(PoseBones[i]);
                    if (bone == null) throw new System.InvalidOperationException($"osso {PoseBones[i]} não encontrado");
                    pose[i] = temp.transform.InverseTransformPoint(bone.position) - origin;
                }

                return pose;
            }
            finally
            {
                if (temp != null) Object.DestroyImmediate(temp);
            }
        }

        /// <summary>
        /// Altura de cada osso de <see cref="Zombie.ContactBoneIds"/> quando encosta no chão: a menor altura dele em relação à raiz (os pés
        /// do modelo) ao longo de todas as animações (andar, correr, rastejar, cair, morrer, levantar, abaixar...). É o que separa o osso
        /// da superfície do corpo (o osso do pé é o tornozelo, não a sola). Na escala do prefab.
        /// </summary>
        private static float[] MeasureContactClearances(GameObject modelAsset, ClipSet clips)
        {
            const int Samples = 40;
            HumanBodyBones[] ids = Zombie.ContactBoneIds;
            float[] result = new float[ids.Length];
            for (int i = 0; i < result.Length; i++) result[i] = float.MaxValue;

            List<AnimationClip> list = new List<AnimationClip>();
            foreach (AnimationClip clip in new[] { clips.walk, clips.run, clips.runAlt, clips.attack, clips.hit, clips.death, clips.kneel, clips.devour,
                         clips.scream, clips.turnLeft, clips.turnRight, clips.knockdown, clips.getUp, clips.revive, clips.idle })
            {
                if (clip != null) list.Add(clip);
            }

            // Pés e dedos: só nas animações DE PÉ (andar, correr, girar). Deitada o tornozelo fica mais baixo que de pé (pé de lado); com essa
            // medida o andar afundaria os pés alguns centímetros. Mãos, joelhos, quadril, peito e cabeça: em todas.
            HashSet<AnimationClip> standing = new HashSet<AnimationClip>();
            foreach (AnimationClip clip in new[] { clips.walk, clips.run, clips.turnLeft, clips.turnRight, clips.idle })
            {
                if (clip != null) standing.Add(clip);
            }

            bool[] feetOnly = new bool[ids.Length];
            for (int b = 0; b < ids.Length; b++)
            {
                feetOnly[b] = ids[b] == HumanBodyBones.LeftFoot || ids[b] == HumanBodyBones.RightFoot || ids[b] == HumanBodyBones.LeftToes || ids[b] == HumanBodyBones.RightToes;
            }

            GameObject temp = null;
            try
            {
                temp = (GameObject)Object.Instantiate(modelAsset);
                temp.hideFlags = HideFlags.HideAndDontSave;
                Animator probe = temp.GetComponent<Animator>();
                if (probe == null || !probe.isHuman) throw new System.InvalidOperationException("modelo sem Animator humanoide");

                Transform[] bones = new Transform[ids.Length];
                for (int b = 0; b < ids.Length; b++) bones[b] = probe.GetBoneTransform(ids[b]);

                foreach (AnimationClip clip in list)
                {
                    for (int i = 0; i <= Samples; i++)
                    {
                        temp.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                        clip.SampleAnimation(temp, clip.length * i / Samples);

                        for (int b = 0; b < bones.Length; b++)
                        {
                            if (bones[b] == null) continue;
                            if (feetOnly[b] && !standing.Contains(clip)) continue;
                            result[b] = Mathf.Min(result[b], temp.transform.InverseTransformPoint(bones[b].position).y);
                        }
                    }
                }
            }
            catch (System.Exception e)
            {
                Debug.LogWarning($"Mulher Zumbi: não consegui medir a altura dos ossos ao tocar o chão ({e.Message}); o encaixe no chão usa 0.");
                for (int i = 0; i < result.Length; i++) result[i] = 0f;
                return result;
            }
            finally
            {
                if (temp != null) Object.DestroyImmediate(temp);
            }

            List<string> text = new List<string>();
            for (int i = 0; i < result.Length; i++)
            {
                result[i] = result[i] == float.MaxValue ? 0f : Mathf.Max(0f, result[i]) * Scale;
                text.Add($"{ids[i]} {result[i]:0.00}");
            }

            Debug.Log($"Mulher Zumbi: altura dos ossos ao encostar no chão (m, escala {Scale}x): {string.Join(", ", text)}.");
            return result;
        }

        // Velocidade (m/s, escala 1) pelo caminho da raiz do humanoide no clipe; 0 se o clipe não se desloca (In Place) ou não tem a curva.
        private static float MeasureRootSpeed(GameObject modelAsset, AnimationClip clip)
        {
            const int Samples = 60;

            AnimationCurve rootX = AnimationUtility.GetEditorCurve(clip, EditorCurveBinding.FloatCurve(string.Empty, typeof(Animator), "RootT.x"));
            AnimationCurve rootZ = AnimationUtility.GetEditorCurve(clip, EditorCurveBinding.FloatCurve(string.Empty, typeof(Animator), "RootT.z"));
            if (rootX == null || rootZ == null || clip.length <= 0.01f) return 0f;

            // Unidades do avatar -> metros na escala 1 (como na rolagem do Player).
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

            // Comprimento do CAMINHO (não a distância em linha reta): um andar que curva não perde velocidade na medida.
            float path = 0f;
            Vector2 previous = new Vector2(rootX.Evaluate(0f), rootZ.Evaluate(0f));
            for (int i = 1; i <= Samples; i++)
            {
                float time = clip.length * i / Samples;
                Vector2 point = new Vector2(rootX.Evaluate(time), rootZ.Evaluate(time));
                path += (point - previous).magnitude;
                previous = point;
            }

            return path * humanScale / clip.length;
        }

        // Altura do modelo já escalado (limites das malhas na pose de importação, com os pés em y = 0).
        // Altura do topo da cabeça (osso HeadTop_End do Mixamo; sem ele, o osso da cabeça + ~11 cm) acima dos pés, já escalada. Os limites
        // das malhas davam ~20 cm a mais (folga dos limites): a cápsula passava da cabeça e os olhos (92% da altura) ficavam acima dela.
        private static float MeasureHeight(GameObject model)
        {
            float bounds = MeasureBoundsHeight(model);
            Animator animator = model.GetComponent<Animator>();
            Transform head = animator != null && animator.isHuman ? animator.GetBoneTransform(HumanBodyBones.Head) : null;
            if (head == null) return bounds;

            Transform top = null;
            foreach (Transform child in head.GetComponentsInChildren<Transform>(true))
            {
                if (child.name.EndsWith("HeadTop_End", System.StringComparison.OrdinalIgnoreCase)) top = child;
            }

            float height = top != null
                ? top.position.y - model.transform.position.y
                : head.position.y - model.transform.position.y + 0.11f * Scale;

            if (height < 0.5f * Scale || height > 3f * Scale)
            {
                Debug.LogWarning($"Mulher Zumbi: altura pela cabeça estranha ({height:0.00} m); usando a dos limites das malhas ({bounds:0.00} m).");
                return bounds;
            }

            Debug.Log($"Mulher Zumbi: altura pelo topo da cabeça {height:0.00} m ({(top != null ? "HeadTop_End" : "osso da cabeça + 11 cm")}; os limites das malhas davam {bounds:0.00} m).");
            return height;
        }

        private static float MeasureBoundsHeight(GameObject model)
        {
            bool found = false;
            Bounds bounds = default;

            foreach (SkinnedMeshRenderer renderer in model.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (!found)
                {
                    bounds = renderer.bounds;
                    found = true;
                }
                else
                {
                    bounds.Encapsulate(renderer.bounds);
                }
            }

            float height = found ? bounds.max.y - model.transform.position.y : 0f;
            if (height < 0.5f * Scale || height > 3f * Scale)
            {
                Debug.LogWarning($"Mulher Zumbi: altura medida estranha ({height:0.00} m); usando {FallbackHeight * Scale:0.00} m.");
                height = FallbackHeight * Scale;
            }

            return height;
        }

        // Uma malha por peça do Fuse (corpo, olhos, cílios, roupas), todas no mesmo atlas; os cílios com o material de recorte.
        private static void ConfigureRenderers(GameObject model, Material material, Material lashes)
        {
            foreach (SkinnedMeshRenderer renderer in model.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                bool isLashes = renderer.name.IndexOf("Eyelash", System.StringComparison.OrdinalIgnoreCase) >= 0;
                Material[] materials = new Material[Mathf.Max(1, renderer.sharedMaterials.Length)];
                for (int i = 0; i < materials.Length; i++) materials[i] = isLashes ? lashes : material;

                renderer.sharedMaterials = materials;
                renderer.updateWhenOffscreen = false;
                renderer.skinnedMotionVectors = false;
                renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
                renderer.receiveShadows = true;
                renderer.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
                renderer.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
            }
        }

        // ---------------------------------------------------------------------------------------------------------------
        // Biomas
        // ---------------------------------------------------------------------------------------------------------------

        // Monstros existem em todos os biomas (os mais fortes na floresta e na cidade vêm depois). Só acrescenta se faltar.
        private static int AddToBiomes(GameObject prefab)
        {
            int count = 0;
            foreach (string guid in AssetDatabase.FindAssets("t:BiomeProfile"))
            {
                BiomeProfile biome = AssetDatabase.LoadAssetAtPath<BiomeProfile>(AssetDatabase.GUIDToAssetPath(guid));
                if (biome == null) continue;

                List<GameObject> list = new List<GameObject>(biome.enemies ?? new GameObject[0]);
                list.RemoveAll(item => item == null);
                if (!list.Contains(prefab))
                {
                    list.Add(prefab);
                    biome.enemies = list.ToArray();
                    EditorUtility.SetDirty(biome);
                }

                count++;
            }

            AssetDatabase.SaveAssets();
            return count;
        }
    }
}
