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
        private const string AttackPath = Root + "/Animations/Ataque.fbx";
        private const string HitPath = Root + "/Animations/Acertada.fbx";
        private const string DeathPath = Root + "/Animations/Morte.fbx";
        private const string KneelPath = Root + "/Animations/Abaixar Devorar.fbx";
        private const string DevourPath = Root + "/Animations/Devorar.fbx";

        // Baixados pelo usuário do Mixamo (opcionais: sem eles ela só anda e não grita).
        private const string ScreamPath = Root + "/Animations/Zombie Scream.fbx";
        private const string RunPath = Root + "/Animations/Zombie Run.fbx";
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

        [MenuItem("PROCEDURAL_GAME/Enemies/Setup Mulher Zumbi")]
        public static void Build()
        {
            // Modelo: dono do Avatar. Andar em loop e sem sair do lugar (o deslocamento vira root motion, que não é aplicado: quem
            // move é o código, na fase 2).
            AnimationClip walk = EnsureClip(ModelPath, null, loop: true, bakeRootXZ: false);
            Avatar avatar = LoadAvatar(ModelPath);
            if (walk == null || avatar == null || !avatar.isValid || !avatar.isHuman)
            {
                Debug.LogError($"Avatar humanoide da Mulher Zumbi não foi criado a partir de '{ModelPath}'. Veja o Inspector do FBX (Rig > Humanoid) e rode o menu de novo.");
                return;
            }

            // Ações: o deslocamento horizontal do clipe (o avanço do ataque, o recuo do golpe, a queda da morte) vira ROOT MOTION, que o
            // componente Zombie aplica no objeto e cola no relevo (ZombieRootMotion). Na 1ª versão ficava na pose: o corpo avançava em
            // linha reta na altura do ponto de partida e entrava em rampas.
            AnimationClip attack = EnsureClip(AttackPath, avatar, loop: false, bakeRootXZ: false);
            AnimationClip hit = EnsureClip(HitPath, avatar, loop: false, bakeRootXZ: false);
            AnimationClip death = EnsureClip(DeathPath, avatar, loop: false, bakeRootXZ: false);
            AnimationClip kneel = EnsureClip(KneelPath, avatar, loop: false, bakeRootXZ: false);
            AnimationClip devour = EnsureClip(DevourPath, avatar, loop: true, bakeRootXZ: false);
            if (attack == null || hit == null || death == null || kneel == null || devour == null) return;

            // Grito e corrida: opcionais. Grito com o deslocamento como root motion (o corpo se inclina sem sair do lugar errado);
            // corrida em loop, sem deslocamento aplicado (quem move é o código).
            AnimationClip scream = EnsureOptionalClip(ScreamPath, avatar, loop: false, "grito");
            AnimationClip run = EnsureOptionalClip(RunPath, avatar, loop: true, "corrida");

            Material material = EnsureMaterial();
            Material lashes = EnsureLashesMaterial();
            if (material == null) return;

            AnimatorController controller = BuildController(walk, run, scream, attack, hit, death, kneel, devour);
            GameObject prefab = BuildPrefab(controller, avatar, material, lashes != null ? lashes : material, walk, run, scream, attack, hit);
            if (prefab == null) return;

            int biomes = AddToBiomes(prefab);

            Debug.Log($"Mulher Zumbi pronta: '{PrefabPath}' (escala {Scale}x), na lista de inimigos de {biomes} bioma(s). " +
                      $"Clipes: andar {walk.length:0.00} s, ataque {attack.length:0.00} s, acertada {hit.length:0.00} s, morte {death.length:0.00} s, " +
                      $"abaixar {kneel.length:0.00} s, devorar {devour.length:0.00} s" +
                      (scream != null ? $", grito {scream.length:0.00} s" : ", SEM grito") +
                      (run != null ? $", corrida {run.length:0.00} s" : ", SEM corrida") +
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
        private static AnimatorController BuildController(AnimationClip walk, AnimationClip run, AnimationClip scream, AnimationClip attack, AnimationClip hit, AnimationClip death, AnimationClip kneel, AnimationClip devour)
        {
            if (AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath) != null) AssetDatabase.DeleteAsset(ControllerPath);
            AnimatorController controller = AnimatorController.CreateAnimatorControllerAtPath(ControllerPath);

            controller.AddParameter(new AnimatorControllerParameter { name = "WalkSpeed", type = AnimatorControllerParameterType.Float, defaultFloat = 1f });
            controller.AddParameter("Attack", AnimatorControllerParameterType.Trigger);
            controller.AddParameter("Hit", AnimatorControllerParameterType.Trigger);
            controller.AddParameter("Die", AnimatorControllerParameterType.Trigger);
            controller.AddParameter("Devour", AnimatorControllerParameterType.Trigger);
            if (scream != null) controller.AddParameter("Scream", AnimatorControllerParameterType.Trigger);

            AnimatorStateMachine machine = controller.layers[0].stateMachine;

            // Locomoção: com o clipe de corrida, mistura 1D andar (Gait 0) -> correr (Gait 1); o Zombie calcula o Gait pela velocidade
            // real e o ritmo (WalkSpeed) pela natural da mistura. Sem ele, só o andar. O nome do estado é "Walk" nos dois casos.
            AnimatorState walkState;
            if (run != null)
            {
                controller.AddParameter("Gait", AnimatorControllerParameterType.Float);
                walkState = controller.CreateBlendTreeInController("Walk", out BlendTree tree, 0);
                tree.name = "WalkRun";
                tree.blendType = BlendTreeType.Simple1D;
                tree.blendParameter = "Gait";
                tree.useAutomaticThresholds = false;
                tree.AddChild(walk, 0f);
                tree.AddChild(run, 1f);
                walkState.writeDefaultValues = true;

                // O CreateBlendTreeInController cria um parâmetro "Blend" que não é usado.
                for (int i = controller.parameters.Length - 1; i >= 0; i--)
                {
                    if (controller.parameters[i].name == "Blend") controller.RemoveParameter(i);
                }
            }
            else
            {
                walkState = AddState(machine, "Walk", walk);
            }

            walkState.speedParameter = "WalkSpeed";
            walkState.speedParameterActive = true;
            machine.defaultState = walkState;

            AnimatorState attackState = AddState(machine, "Attack", attack);
            AnimatorState hitState = AddState(machine, "Hit", hit);
            AnimatorState deathState = AddState(machine, "Death", death);
            AnimatorState kneelState = AddState(machine, "KneelToDevour", kneel);
            AnimatorState devourState = AddState(machine, "Devour", devour);
            AnimatorState screamState = scream != null ? AddState(machine, "Scream", scream) : null;

            // Grito: de andar; volta a andar pelo fim do clipe. Golpe, morte e devorar interrompem.
            if (screamState != null)
            {
                AddTrigger(walkState, screamState, "Scream");
                AddExit(screamState, walkState, scream);
                AddTrigger(screamState, hitState, "Hit");
                AddTrigger(screamState, kneelState, "Devour");
            }

            AddTrigger(walkState, attackState, "Attack");
            AddExit(attackState, walkState, attack);

            // Golpe recebido: de andar, atacando ou no meio de outra reação (recomeça).
            AddTrigger(walkState, hitState, "Hit");
            AddTrigger(attackState, hitState, "Hit");
            AddTrigger(hitState, hitState, "Hit");
            AddExit(hitState, walkState, hit);

            // Morte: de qualquer estado vivo; não sai mais.
            foreach (AnimatorState from in new[] { walkState, attackState, hitState, kneelState, devourState, screamState })
            {
                if (from != null) AddTrigger(from, deathState, "Die");
            }

            // Devorar: abaixa uma vez e fica comendo (loop).
            AddTrigger(walkState, kneelState, "Devour");
            AddTrigger(attackState, kneelState, "Devour");
            AddTrigger(hitState, kneelState, "Devour");
            AddExit(kneelState, devourState, kneel);

            EditorUtility.SetDirty(controller);
            AssetDatabase.SaveAssets();
            return controller;
        }

        private static AnimatorState AddState(AnimatorStateMachine machine, string name, AnimationClip clip)
        {
            AnimatorState state = machine.AddState(name);
            state.motion = clip;
            state.writeDefaultValues = true;
            return state;
        }

        private static void AddTrigger(AnimatorState from, AnimatorState to, string trigger)
        {
            AnimatorStateTransition transition = from.AddTransition(to);
            transition.hasExitTime = false;
            transition.hasFixedDuration = true;
            transition.duration = TriggerFade;
            transition.canTransitionToSelf = from == to;
            transition.AddCondition(AnimatorConditionMode.If, 0f, trigger);
        }

        // Sai com um fade que termina junto com o clipe.
        private static void AddExit(AnimatorState from, AnimatorState to, AnimationClip clip)
        {
            AnimatorStateTransition exit = from.AddTransition(to);
            exit.hasExitTime = true;
            exit.exitTime = Mathf.Clamp(1f - ExitFade / Mathf.Max(0.1f, clip.length), 0.5f, 1f);
            exit.hasFixedDuration = true;
            exit.duration = ExitFade;
        }

        // ---------------------------------------------------------------------------------------------------------------
        // Prefab
        // ---------------------------------------------------------------------------------------------------------------

        private static GameObject BuildPrefab(AnimatorController controller, Avatar avatar, Material material, Material lashes, AnimationClip walk, AnimationClip run, AnimationClip scream, AnimationClip attack, AnimationClip hit)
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
                serialized.FindProperty("attackSeconds").floatValue = attack.length;
                serialized.FindProperty("hitSeconds").floatValue = hit.length;
                serialized.FindProperty("naturalWalkSpeed").floatValue = MeasureNaturalSpeed(modelAsset, walk, "andar", FallbackWalkSpeed, 3f);
                serialized.FindProperty("naturalRunSpeed").floatValue = run != null ? MeasureNaturalSpeed(modelAsset, run, "correr", FallbackRunSpeed, 6f) : 0f;
                serialized.FindProperty("screamSeconds").floatValue = scream != null ? scream.length : 0f;
                serialized.ApplyModifiedPropertiesWithoutUndo();

                // Percepção e decisão (fase 2): perseguição sem NavMesh.
                root.AddComponent<ZombieBrain>();

                GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
                Debug.Log($"Mulher Zumbi: altura medida {height:0.00} m (escala {Scale}x), cápsula de raio {capsule.radius:0.00} m.");
                return prefab;
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        /// <summary>
        /// Velocidade natural de um clipe de locomoção na escala do prefab (m/s): medida nos pés apoiados (mesmo método do Player); se
        /// falhar, a velocidade média do root motion do clipe; se não houver, o típico de um zumbi do Mixamo. Nela os pés não deslizam.
        /// </summary>
        private static float MeasureNaturalSpeed(GameObject modelAsset, AnimationClip clip, string label, float fallback, float max)
        {
            Vector2[] measured = PlayerBuilder.MeasureBodyVelocities(modelAsset, new[] { clip });
            float natural = measured != null ? measured[0].magnitude : 0f;
            string source = "pés";

            if (natural < 0.2f)
            {
                natural = new Vector2(clip.averageSpeed.x, clip.averageSpeed.z).magnitude;
                source = "root motion do clipe";
            }

            if (natural < 0.2f || natural > max)
            {
                natural = fallback;
                source = "valor típico (medição falhou)";
            }

            float scaled = natural * Scale;
            Debug.Log($"Mulher Zumbi: {label} natural {natural:0.00} m/s na escala 1 = {scaled:0.00} m/s na escala {Scale}x ({source}). " +
                      "Jogador: anda a ~5,5 m/s e corre a ~10 m/s (a corrida dela tem teto de 8 m/s).");
            return scaled;
        }

        // Altura do modelo já escalado (limites das malhas na pose de importação, com os pés em y = 0).
        private static float MeasureHeight(GameObject model)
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
