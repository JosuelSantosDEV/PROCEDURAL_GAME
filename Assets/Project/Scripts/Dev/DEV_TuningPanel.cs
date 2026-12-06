#if UNITY_EDITOR || DEV_TOOLS
using System;
using System.Globalization;
using System.Text;
using PROCEDURAL_GAME.Effects;
using PROCEDURAL_GAME.Enemies;
using PROCEDURAL_GAME.Player;
using PROCEDURAL_GAME.UI;
using PROCEDURAL_GAME.World;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace PROCEDURAL_GAME.DevTools
{
    /// <summary>
    /// FERRAMENTA DE DESENVOLVIMENTO (não vai para o jogo final). Botão "DEV" que abre um painel com o que ainda se usa nos testes:
    /// noite, lanterna, vida infinita, sede/fome, machado (dar, sacar/guardar e ajuste da posição na mão e nas costas), zumbi de teste
    /// e zumbis pelo mundo. Cria a si mesma ao iniciar o jogo (sem depender de nenhuma cena ou script do jogo), então apagar a pasta
    /// Scripts/Dev remove a ferramenta inteira. Em jogo, abre pausando o tempo (o corpo fica parado enquanto se ajusta o machado).
    /// Limpeza de 2026-11-30 (pedido do usuário: painel poluído): saíram a calibração das árvores (tipos, pacotes, altura, colisor,
    /// TODOS/NENHUM/RESTAURAR/GRAVAR NO PERFIL), câmera, ajustes do capacete e da luz, variação da textura do solo, BEBER/COMER/ATAQUE
    /// e os botões de ação do zumbi (atacar, acertar, morrer, devorar, reiniciar, gritar, queda, vida extra). Recuperáveis pelo git.
    /// </summary>
    public sealed class DEV_TuningPanel : MonoBehaviour
    {
        private static readonly Color DEV_OnColor = new Color(0.22f, 0.40f, 0.28f, 1f);

        private RectTransform canvas;
        private GameObject panel;
        private RectTransform content;
        private Text titleText;
        private Text statusText;

        private BiomeProfile biome;
        private WorldGenerator world;
        private float timeScaleBefore = 1f;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void DEV_Bootstrap()
        {
            if (FindObjectOfType<DEV_TuningPanel>() != null) return;

            GameObject host = new GameObject("DEV_TuningPanel");
            DontDestroyOnLoad(host);
            host.AddComponent<DEV_TuningPanel>();
        }

        private void Awake()
        {
            canvas = UiKit.CreateCanvas(transform, "DEV_Canvas", 200);

            // Canto superior esquerdo, abaixo do contador de FPS.
            Button open = UiKit.CreateButton(canvas, "DEV_OpenButton", "DEV", new Vector2(170f, 80f), 36, DEV_Open);
            UiKit.Anchor((RectTransform)open.transform, new Vector2(0f, 1f), new Vector2(20f, -200f), new Vector2(170f, 80f));

            DEV_BuildPanel();
            SceneManager.sceneLoaded += DEV_OnSceneLoaded;
        }

        private void OnDestroy() => SceneManager.sceneLoaded -= DEV_OnSceneLoaded;

        // Trocar de cena fecha a aba; quem carrega a cena já cuida do tempo (o menu volta a 1).
        private void DEV_OnSceneLoaded(Scene scene, LoadSceneMode mode) => panel.SetActive(false);

        // ---- Abrir / fechar ----

        private void DEV_Open()
        {
            world = FindObjectOfType<WorldGenerator>();
            biome = world != null ? world.Biome : null;

            // Em jogo, para o tempo como a pausa faz.
            if (world != null)
            {
                timeScaleBefore = Time.timeScale;
                Time.timeScale = 0f;
            }

            panel.SetActive(true);
            DEV_Rebuild();
        }

        private void DEV_Close()
        {
            panel.SetActive(false);
            if (world != null) Time.timeScale = timeScaleBefore;
        }

        // ---- Montagem ----

        private void DEV_BuildPanel()
        {
            // Coluna à direita: o mundo continua visível à esquerda.
            Image box = UiKit.CreateImage(canvas, "DEV_Panel", new Color(0.03f, 0.04f, 0.04f, 0.92f));
            panel = box.gameObject;
            UiKit.Anchor(box.rectTransform, new Vector2(1f, 0.5f), Vector2.zero, new Vector2(1020f, 1060f));
            UiKit.AddVerticalLayout(panel, 16f, 30, TextAnchor.UpperCenter);

            titleText = UiKit.CreateText(box.rectTransform, "Title", "Desenvolvimento", 44, TextAnchor.MiddleCenter, UiKit.TextColor);
            titleText.fontStyle = FontStyle.Bold;
            UiKit.SetLayout(titleText.gameObject, preferredHeight: 64f);

            RectTransform scroll = UiKit.CreateScrollView(box.rectTransform, "Options", out content);
            UiKit.SetLayout(scroll.gameObject, flexibleHeight: 1f);

            statusText = UiKit.CreateText(box.rectTransform, "Status", string.Empty, 26, TextAnchor.MiddleCenter, UiKit.MutedTextColor);
            UiKit.SetLayout(statusText.gameObject, preferredHeight: 36f);

            RectTransform footer = UiKit.CreateRect(box.rectTransform, "Footer");
            UiKit.AddHorizontalLayout(footer.gameObject, 14f, TextAnchor.MiddleCenter);
            UiKit.SetLayout(footer.gameObject, preferredHeight: 84f);
            UiKit.CreateButton(footer, "Copy", "COPIAR VALORES", new Vector2(360f, 80f), 30, DEV_CopyValues);
            UiKit.CreateButton(footer, "Close", "FECHAR", new Vector2(300f, 80f), 32, DEV_Close);

            panel.SetActive(false);
        }

        private void DEV_Rebuild()
        {
            foreach (Transform child in content)
            {
                // Desativar antes: o Destroy só age no fim do frame e a linha antiga ainda entraria no layout.
                child.gameObject.SetActive(false);
                Destroy(child.gameObject);
            }

            titleText.text = biome != null ? $"Desenvolvimento — {biome.DisplayName}" : "Desenvolvimento";
            statusText.text = string.Empty;

            if (world == null)
            {
                Text empty = UiKit.CreateText(content, "Empty", "As opções aparecem durante a partida.", 34, TextAnchor.MiddleCenter, UiKit.MutedTextColor);
                UiKit.SetLayout(empty.gameObject, preferredHeight: 120f);
                return;
            }

            DEV_BuildGeneral();
            DEV_BuildWeapon();
            DEV_BuildZombie();
            DEV_BuildBlood();
        }

        private void DEV_Section(string title)
        {
            Text section = UiKit.CreateText(content, "Section", title, 30, TextAnchor.LowerLeft, UiKit.MutedTextColor);
            UiKit.SetLayout(section.gameObject, preferredHeight: 56f);
        }

        // Noite, lanterna, sobrevivência e o atalho para a água.
        private void DEV_BuildGeneral()
        {
            DEV_Section("GERAL");

            DEV_CreateToggle(content, "NOITE (TESTE)", DEV_nightOn, 0f, 80f, 34, DEV_SetNight);

            HeadLamp lamp = FindObjectOfType<HeadLamp>();
            if (lamp != null && lamp.enabled) DEV_CreateToggle(content, "LANTERNA LIGADA", lamp.IsOn, 0f, 80f, 34, on => lamp.SetOn(on));

            if (FindObjectOfType<PlayerStats>() != null)
            {
                DEV_CreateToggle(content, "VIDA E ENERGIA INFINITAS", PlayerStats.DEV_Infinite, 0f, 80f, 34, on => PlayerStats.DEV_Infinite = on);
                DEV_CreateToggle(content, "SEDE E FOME CONTANDO", !PlayerStats.DEV_NeedsPaused, 0f, 80f, 34, on => PlayerStats.DEV_NeedsPaused = !on);
            }

            // Atalho para achar água (os lagos são raros de propósito): só em biomas com lagos.
            if (world.Lakes != null)
            {
                Button lake = UiKit.CreateButton(content, "GoToLake", "IR AO LAGO MAIS PRÓXIMO", new Vector2(0f, 80f), 32, DEV_GoToNearestLake);
                UiKit.SetLayout(lake.gameObject, preferredHeight: 80f, flexibleWidth: 1f);
            }

            DEV_BuildGroundAlternate();
        }

        // Chão com textura alternada (ex.: folhas x chão de floresta na zona de outono): só uma, só a outra ou as duas intercaladas.
        private void DEV_BuildGroundAlternate()
        {
            string[] names = world != null ? world.DEV_GroundAlternateNames : null;
            if (names == null) return;

            DEV_Section("CHÃO (TEXTURA ALTERNADA)");
            RectTransform row = UiKit.CreateRect(content, "GroundAlternate");
            UiKit.AddHorizontalLayout(row.gameObject, 12f, TextAnchor.MiddleCenter);
            UiKit.SetLayout(row.gameObject, preferredHeight: 80f);
            UiKit.CreateButton(row, "Base", DEV_ShortName(names[0]), new Vector2(270f, 80f), 26, () => DEV_SetGroundAlternate(1));
            UiKit.CreateButton(row, "Alternate", DEV_ShortName(names[1]), new Vector2(270f, 80f), 26, () => DEV_SetGroundAlternate(2));
            UiKit.CreateButton(row, "Both", "INTERCALADAS", new Vector2(270f, 80f), 26, () => DEV_SetGroundAlternate(0));
        }

        private static string DEV_ShortName(string textureName) => textureName.Replace('_', ' ').ToUpperInvariant();

        private void DEV_SetGroundAlternate(int mode)
        {
            world.DEV_GroundAlternateMode = mode;
            string[] names = world.DEV_GroundAlternateNames;
            statusText.text = mode == 0 ? "Chão: as duas intercaladas" : $"Chão: só {(mode == 1 ? names[0] : names[1])}";
        }

        // Machado: dar (já guardado nas costas) e sacar/guardar. (Os ajustes de posição na mão e nas costas saíram: valores já calibrados.)
        private void DEV_BuildWeapon()
        {
            PlayerWeapon weapon = FindObjectOfType<PlayerWeapon>();
            if (weapon == null || !weapon.enabled) return;

            DEV_Section("MACHADO");

            Button give = UiKit.CreateButton(content, "GiveAxe", weapon.HasAxe ? "SACAR / GUARDAR" : "DAR MACHADO", new Vector2(0f, 80f), 32, () =>
            {
                if (weapon.HasAxe) weapon.Toggle();
                else weapon.GiveAxe();
                DEV_Close();
            });
            UiKit.SetLayout(give.gameObject, preferredHeight: 80f, flexibleWidth: 1f);
        }

        // Sangue: escala de respingos e manchas (multiplica a do BloodLibrary) e testes que fecham o painel para a animação andar.
        private void DEV_BuildBlood()
        {
            if (FindObjectOfType<BloodEffects>() == null) return;

            DEV_Section("SANGUE");
            DEV_CreateStepper("Escala", BloodEffects.DEV_ScaleMultiplier, "0.00", new[] { -0.25f, -0.05f }, new[] { 0.05f, 0.25f },
                value => BloodEffects.DEV_ScaleMultiplier = Mathf.Clamp(value, 0.1f, 4f), () => BloodEffects.DEV_ScaleMultiplier);

            RectTransform row = UiKit.CreateRect(content, "BloodTests");
            UiKit.AddHorizontalLayout(row.gameObject, 12f, TextAnchor.MiddleCenter);
            UiKit.SetLayout(row.gameObject, preferredHeight: 80f);
            UiKit.CreateButton(row, "Light", "SOCO", new Vector2(200f, 80f), 30, () => DEV_TestBlood(BloodHit.Light));
            UiKit.CreateButton(row, "Heavy", "MACHADO", new Vector2(220f, 80f), 30, () => DEV_TestBlood(BloodHit.Heavy));
            UiKit.CreateButton(row, "Fatal", "FATAL", new Vector2(200f, 80f), 30, () => DEV_TestBlood(BloodHit.Fatal));
            UiKit.CreateButton(row, "Screen", "TELA", new Vector2(200f, 80f), 30, () =>
            {
                DEV_Close();
                BloodEffects.ScreenHit(1f);
            });

            // Reflexo (brilho molhado): dependendo do ângulo o sangue ficava branco. Vale na hora (respingos e manchas já no chão).
            RectTransform reflectionRow = UiKit.CreateRect(content, "BloodReflection");
            UiKit.AddHorizontalLayout(reflectionRow.gameObject, 12f, TextAnchor.MiddleCenter);
            UiKit.SetLayout(reflectionRow.gameObject, preferredHeight: 80f);
            UiKit.CreateButton(reflectionRow, "NoReflection", "SEM REFLEXO", new Vector2(270f, 80f), 30, () => DEV_SetBloodReflection(0f));
            UiKit.CreateButton(reflectionRow, "HalfReflection", "REFLEXO 50%", new Vector2(270f, 80f), 30, () => DEV_SetBloodReflection(0.5f));
            UiKit.CreateButton(reflectionRow, "FullReflection", "REFLEXO 100%", new Vector2(270f, 80f), 30, () => DEV_SetBloodReflection(1f));
        }

        private void DEV_SetBloodReflection(float value)
        {
            BloodEffects.SetReflection(value);
            statusText.text = $"Reflexo do sangue: {Mathf.RoundToInt(BloodEffects.Reflection * 100f)}%";
        }

        // Respingo 2,5 m à frente do Player, na altura do peito, jogado para a frente e um pouco para o lado (visível de trás).
        private void DEV_TestBlood(BloodHit kind)
        {
            GameObject player = GameObject.FindGameObjectWithTag("Player");
            if (player == null) return;

            DEV_Close();
            Vector3 forward = Vector3.ProjectOnPlane(player.transform.forward, Vector3.up).normalized;
            Vector3 point = player.transform.position + forward * 2.5f + Vector3.up * 0.6f;
            BloodEffects.Hit(point, forward + player.transform.right * 0.4f + Vector3.up * 0.2f, kind);
        }

        // Noite de teste (até existir o ciclo de dia e noite): escurece sol, ambiente, neblina e céu; desligar devolve os valores.
        private static bool DEV_nightOn;
        private static Color DEV_dayAmbient;
        private static Color DEV_dayFog;
        private static float DEV_daySun;
        private static Color DEV_dayBackground;

        private static void DEV_SetNight(bool on)
        {
            if (on == DEV_nightOn) return;

            Light sun = RenderSettings.sun;
            if (sun == null)
            {
                foreach (Light candidate in FindObjectsOfType<Light>())
                {
                    if (candidate.type != LightType.Directional) continue;
                    sun = candidate;
                    break;
                }
            }

            Camera cam = Camera.main;

            if (on)
            {
                DEV_dayAmbient = RenderSettings.ambientLight;
                DEV_dayFog = RenderSettings.fogColor;
                DEV_daySun = sun != null ? sun.intensity : 0f;
                DEV_dayBackground = cam != null ? cam.backgroundColor : Color.black;

                RenderSettings.ambientLight = DEV_dayAmbient * 0.12f;
                RenderSettings.fogColor = DEV_dayFog * 0.1f;
                if (sun != null) sun.intensity = DEV_daySun * 0.04f;
                if (cam != null) cam.backgroundColor = RenderSettings.fogColor;
            }
            else
            {
                RenderSettings.ambientLight = DEV_dayAmbient;
                RenderSettings.fogColor = DEV_dayFog;
                if (sun != null) sun.intensity = DEV_daySun;
                if (cam != null) cam.backgroundColor = DEV_dayBackground;
            }

            DEV_nightOn = on;
        }

        // Zumbi: cria o primeiro inimigo do bioma na frente do jogador (perto, ou longe para testar a percepção). Com a IA desligada ela
        // fica parada. O estado aparece no topo da tela.
        private static Zombie DEV_testZombie;
        private static bool DEV_zombieAiOn = true;
        private static GUIStyle DEV_zombieLabelStyle;

        private void DEV_BuildZombie()
        {
            if (biome == null || biome.enemies == null || biome.enemies.Length == 0 || biome.enemies[0] == null) return;

            DEV_Section($"ZUMBI — {biome.enemies[0].name}");

            RectTransform row = UiKit.CreateRect(content, "Zombie");
            UiKit.AddHorizontalLayout(row.gameObject, 12f, TextAnchor.MiddleCenter);
            UiKit.SetLayout(row.gameObject, preferredHeight: 80f);
            UiKit.CreateButton(row, "Spawn", "CRIAR A 10 M", new Vector2(300f, 80f), 30, () => DEV_SpawnZombie(10f));
            UiKit.CreateButton(row, "SpawnFar", "CRIAR A 40 M", new Vector2(300f, 80f), 30, () => DEV_SpawnZombie(40f));
            UiKit.CreateButton(row, "Remove", "REMOVER", new Vector2(260f, 80f), 30, DEV_RemoveZombie);

            DEV_CreateToggle(content, "IA DO ZUMBI LIGADA", DEV_zombieAiOn, 0f, 80f, 34, on =>
            {
                DEV_zombieAiOn = on;
                ZombieBrain brain = DEV_testZombie != null ? DEV_testZombie.GetComponent<ZombieBrain>() : null;
                if (brain != null) brain.enabled = on;
            });

            // Zumbis pelo mundo (EnemySpawner): desligar tira as vivas de cena e para de criar (as vagas voltam ao religar).
            DEV_CreateToggle(content, "ZUMBIS SURGINDO PELO MUNDO", !EnemySpawner.DEV_SpawningOff, 0f, 80f, 34, on => EnemySpawner.DEV_SpawningOff = !on);
        }

        // Estado do zumbi de teste no topo da tela (Vagando / Perseguindo (viu) / ...), para conferir a percepção em jogo.
        private static EnemySpawner DEV_spawner;

        private void OnGUI()
        {
            if (DEV_spawner == null && Time.frameCount % 60 == 0) DEV_spawner = FindObjectOfType<EnemySpawner>();
            if (DEV_spawner != null && DEV_spawner.isActiveAndEnabled)
            {
                DEV_EnsureLabelStyle();
                GUI.Label(new Rect(0f, Screen.height * 0.07f, Screen.width, Screen.height * 0.06f), $"Zumbis ativas: {DEV_spawner.LivingCount}", DEV_zombieLabelStyle);
            }

            if (DEV_testZombie == null) return;

            ZombieBrain brain = DEV_testZombie.GetComponent<ZombieBrain>();
            string text = brain != null ? brain.DebugText : DEV_testZombie.Current.ToString();
            if (string.IsNullOrEmpty(text)) return;

            DEV_EnsureLabelStyle();

            // Animação tocando agora (estado do Animator): confere qual levantar/queda está na tela.
            text += $"  vida {DEV_testZombie.HealthFraction * 100f:0}%  anim {DEV_testZombie.DEV_AnimatorState}{(DEV_testZombie.HasExtraLife ? "  [vida extra]" : string.Empty)}";
            GUI.Label(new Rect(0f, Screen.height * 0.02f, Screen.width, Screen.height * 0.06f), "Zumbi: " + text, DEV_zombieLabelStyle);
        }

        private static void DEV_EnsureLabelStyle()
        {
            if (DEV_zombieLabelStyle != null) return;

            DEV_zombieLabelStyle = new GUIStyle(GUI.skin.label) { fontSize = Mathf.RoundToInt(Screen.height * 0.03f), alignment = TextAnchor.UpperCenter };
            DEV_zombieLabelStyle.normal.textColor = new Color(1f, 0.55f, 0.45f);
        }

        private void DEV_SpawnZombie(float distance)
        {
            DEV_RemoveZombie();

            Transform player = null;
            GameObject tagged = GameObject.FindGameObjectWithTag("Player");
            if (tagged != null) player = tagged.transform;

            Vector3 forward = player != null ? player.forward : Vector3.forward;
            forward.y = 0f;
            forward = forward.sqrMagnitude > 0.0001f ? forward.normalized : Vector3.forward;

            Vector3 position = world.TargetPosition + forward * distance;
            position.y = world.GetHeight(position.x, position.z);

            GameObject zombie = Instantiate(biome.enemies[0], position, Quaternion.LookRotation(-forward));
            DEV_testZombie = zombie.GetComponent<Zombie>();

            ZombieBrain brain = zombie.GetComponent<ZombieBrain>();
            if (brain != null) brain.enabled = DEV_zombieAiOn;
            DEV_Close();
        }

        private void DEV_RemoveZombie()
        {
            if (DEV_testZombie != null) Destroy(DEV_testZombie.gameObject);
            DEV_testZombie = null;
        }

        /// <summary>Botão que liga/desliga. Largura 0 = ocupa o que sobrar da linha.</summary>
        private void DEV_CreateToggle(Transform parent, string label, bool initial, float width, float height, int fontSize, Action<bool> onChanged)
        {
            bool state = initial;
            Button button = UiKit.CreateButton(parent, "Toggle", label, new Vector2(width, height), fontSize, null);
            UiKit.SetLayout(button.gameObject, preferredWidth: width > 0f ? width : -1f, preferredHeight: height, flexibleWidth: width > 0f ? -1f : 1f);
            DEV_ApplyToggleLook(button, state);

            button.onClick.AddListener(() =>
            {
                state = !state;
                DEV_ApplyToggleLook(button, state);
                onChanged(state);
            });
        }

        private static void DEV_ApplyToggleLook(Button button, bool on)
        {
            ColorBlock colors = button.colors;
            colors.normalColor = on ? DEV_OnColor : UiKit.ButtonColor;
            colors.selectedColor = colors.normalColor;
            button.colors = colors;

            // Texto cinza = desligado.
            button.GetComponentInChildren<Text>().color = on ? UiKit.TextColor : UiKit.MutedTextColor;
        }

        /// <summary>Linha "rótulo  [-a][-b]  valor  [+c][+d]". Cada botão soma o passo e mostra o valor novo.</summary>
        private void DEV_CreateStepper(string label, float current, string format, float[] downSteps, float[] upSteps, Action<float> set, Func<float> get)
        {
            RectTransform row = UiKit.CreateRect(content, "Stepper");
            UiKit.AddHorizontalLayout(row.gameObject, 10f, TextAnchor.MiddleCenter);
            UiKit.SetLayout(row.gameObject, preferredHeight: 76f);

            Text name = UiKit.CreateText(row, "Label", label, 30, TextAnchor.MiddleLeft, UiKit.TextColor);
            UiKit.SetLayout(name.gameObject, preferredWidth: 220f, preferredHeight: 76f);

            Text value = UiKit.CreateText(row, "Value", current.ToString(format, CultureInfo.InvariantCulture), 34, TextAnchor.MiddleCenter, UiKit.AccentColor);
            UiKit.SetLayout(value.gameObject, preferredWidth: 130f, preferredHeight: 76f);

            void Step(float delta)
            {
                set(get() + delta);
                value.text = get().ToString(format, CultureInfo.InvariantCulture);
            }

            // Ordem visual: menos grande, menos pequeno, valor, mais pequeno, mais grande.
            foreach (float step in downSteps) DEV_CreateStepButton(row, step, Step);
            value.transform.SetAsLastSibling();
            foreach (float step in upSteps) DEV_CreateStepButton(row, step, Step);
        }

        private static void DEV_CreateStepButton(Transform parent, float step, Action<float> onStep)
        {
            string text = (step > 0f ? "+" : "") + step.ToString("0.##", CultureInfo.InvariantCulture);
            Button button = UiKit.CreateButton(parent, "Step", text, new Vector2(120f, 76f), 28, () => onStep(step));
            UiKit.SetLayout(button.gameObject, preferredWidth: 120f, preferredHeight: 76f);
        }

        // ---- Ações ----

        /// <summary>Leva o Player ao lago mais próximo (até ~4 km), 28 m da margem: no platô das palmeiras, olhando a água.</summary>
        private void DEV_GoToNearestLake()
        {
            Vector3 position = world.TargetPosition;
            if (!world.Lakes.TryFindNearest(position.x, position.z, 8, 28f, out Vector2 point, out float distance))
            {
                statusText.text = "Nenhum lago em ~4 km.";
                return;
            }

            DEV_Close();
            world.TeleportTarget(point.x, point.y);
            Debug.Log($"[DEV] Teleportado para um lago a {distance:0} m (ponto {point.x:0}, {point.y:0}).");
        }

        private void DEV_CopyValues()
        {
            StringBuilder text = new StringBuilder();

            if (FindObjectOfType<BloodEffects>() != null)
            {
                text.Append(string.Format(CultureInfo.InvariantCulture, "Sangue: escala x{0:0.00}, reflexo {1:0}%\n", BloodEffects.DEV_ScaleMultiplier, BloodEffects.Reflection * 100f));
            }

            if (text.Length == 0)
            {
                statusText.text = "Nada para copiar.";
                return;
            }

            GUIUtility.systemCopyBuffer = text.ToString();
            Debug.Log($"[DEV] Valores de calibração:\n{text}");
            statusText.text = "Valores copiados (e no log).";
        }
    }
}
#endif
