using UnityEngine;
using UnityEngine.UI;

namespace PROCEDURAL_GAME.World
{
    /// <summary>
    /// À noite escurece as LATERAIS da tela (degradê de preto da borda para dentro, esquerda e direita), levando o olhar para o centro, onde
    /// fica a luz da lanterna. Não escurece a tela inteira: quem joga com o brilho do celular alto ainda enxerga a noite, mas sem as bordas
    /// competirem com o centro. A força acompanha a escuridão da cena (intensidade do sol em relação à do dia do bioma), então o futuro
    /// ciclo de dia e noite já a controla; de dia fica desligada e não custa nada.
    /// Feito na interface (duas faixas por cima do jogo e por baixo dos botões) e não com a vinheta do pós-processamento: ela exige o passe
    /// de pós na tela inteira, caro no celular. Aqui só as faixas são desenhadas (cada uma cobre <see cref="bandWidth"/> da largura).
    /// O degradê é desenhado pelo shader PROCEDURAL_GAME/UI/NightVignette (material em Resources/NightVignette, para ir no build), pixel a
    /// pixel e com pontilhado de ruído: com uma textura de degradê comum apareciam COLUNAS nas laterais (a tela só tem 256 tons e, numa cena
    /// escura, o preto por cima passa por poucos tons; About/degrade_noite.png). Sem o material, usa a textura antiga.
    /// Nasce sozinho com o <see cref="WorldGenerator"/>.
    /// </summary>
    [RequireComponent(typeof(WorldGenerator))]
    public class NightVignette : MonoBehaviour
    {
        // Abaixo de todas as telas (controles, HUD, menus): fica entre o jogo e a interface.
        private const int CanvasOrder = -100;
        private const int GradientWidth = 128;
        private const string MaterialResource = "NightVignette";
        private static readonly int FalloffId = Shader.PropertyToID("_Falloff");

        [Tooltip("Largura de cada faixa escura, em fração da largura da tela (pedido do usuário: 25% de cada lado).")]
        [SerializeField, Range(0.05f, 0.5f)] private float bandWidth = 0.25f;

        [Tooltip("Opacidade do preto na borda da tela com a noite fechada (0 a 1).")]
        [SerializeField, Range(0f, 1f)] private float maxOpacity = 0.85f;

        [Tooltip("Curva do degradê: 1 = começa suave no início da faixa e cresce por igual até o máximo no canto; maior = o escuro fica mais colado à borda.")]
        [SerializeField, Range(0.5f, 4f)] private float falloff = 1f;

        [Tooltip("Tempo (s) para acompanhar uma mudança de claridade (anoitecer/amanhecer ou o teste de noite da ferramenta DEV).")]
        [SerializeField, Min(0.01f)] private float fadeSeconds = 0.6f;

        private static Texture2D gradient;
        private static float gradientFalloff = -1f;

        private WorldGenerator world;
        private Light sun;
        private GameObject canvasObject;
        private RawImage left;
        private RawImage right;
        private float dayIntensity = 1f;
        private float amount;
        private float shownAlpha = -1f;
        private Material material;

        /// <summary>Quanto de noite a cena está (0 = dia, 1 = noite fechada), já suavizado.</summary>
        public float NightAmount => amount;

        private void Awake()
        {
            world = GetComponent<WorldGenerator>();
        }

        private void Start()
        {
            BiomeProfile biome = world.Biome;
            dayIntensity = biome != null ? Mathf.Max(0.0001f, biome.lightIntensity) : 1f;
            sun = FindSun();
            Build();
        }

        private void OnDestroy()
        {
            if (canvasObject != null) Destroy(canvasObject);
            if (material != null) Destroy(material);
        }

        private void Update()
        {
            if (sun == null) sun = FindSun();

            // Escuridão = quanto o sol está abaixo do sol de dia do bioma.
            float night = sun != null ? 1f - Mathf.Clamp01(sun.intensity / dayIntensity) : 0f;
            amount = Mathf.MoveTowards(amount, night, Time.unscaledDeltaTime / fadeSeconds);

            float alpha = amount * maxOpacity;
            if (Mathf.Abs(alpha - shownAlpha) < 0.002f) return;

            shownAlpha = alpha;
            Color color = new Color(0f, 0f, 0f, alpha);
            left.color = color;
            right.color = color;

            // De dia não desenha nada.
            canvasObject.SetActive(alpha > 0.005f);
        }

        private void Build()
        {
            canvasObject = new GameObject("NightVignette", typeof(Canvas));
            canvasObject.layer = LayerMask.NameToLayer("UI");
            Canvas canvas = canvasObject.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = CanvasOrder;

            // Shader com pontilhado (sem colunas); sem ele, a textura de degradê.
            Material source = Resources.Load<Material>(MaterialResource);
            Texture2D texture = null;
            if (source != null)
            {
                material = new Material(source) { name = "NightVignette (instância)" };
                material.SetFloat(FalloffId, falloff);
            }
            else
            {
                Debug.LogWarning($"{nameof(NightVignette)}: material 'Resources/{MaterialResource}' não encontrado; usando a textura de degradê (pode mostrar faixas).", this);
                texture = GetGradient(falloff);
            }

            left = CreateBand("Left", new Vector2(0f, 0f), new Vector2(bandWidth, 1f), texture, new Rect(0f, 0f, 1f, 1f));
            // A da direita é a mesma, espelhada (escuro na borda direita).
            right = CreateBand("Right", new Vector2(1f - bandWidth, 0f), new Vector2(1f, 1f), texture, new Rect(1f, 0f, -1f, 1f));

            canvasObject.SetActive(false);
        }

        private RawImage CreateBand(string name, Vector2 anchorMin, Vector2 anchorMax, Texture texture, Rect uv)
        {
            GameObject band = new GameObject(name, typeof(RectTransform), typeof(RawImage));
            band.layer = canvasObject.layer;
            band.transform.SetParent(canvasObject.transform, false);

            RectTransform rect = (RectTransform)band.transform;
            rect.anchorMin = anchorMin;
            rect.anchorMax = anchorMax;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;

            RawImage image = band.GetComponent<RawImage>();
            image.texture = texture;
            if (material != null) image.material = material;
            image.uvRect = uv;
            image.raycastTarget = false;
            image.color = new Color(0f, 0f, 0f, 0f);
            return image;
        }

        // Faixa horizontal: branca, com alfa 1 na borda (x = 0) caindo até 0 no lado de dentro. A cor preta e a força vêm do RawImage.
        private static Texture2D GetGradient(float curve)
        {
            if (gradient != null && Mathf.Approximately(gradientFalloff, curve)) return gradient;

            gradient = new Texture2D(GradientWidth, 1, TextureFormat.RGBA32, false)
            {
                name = "NightVignetteGradient",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };

            Color32[] pixels = new Color32[GradientWidth];
            for (int x = 0; x < GradientWidth; x++)
            {
                float t = x / (GradientWidth - 1f);
                float a = Mathf.Pow(1f - t, curve);
                a = a * a * (3f - 2f * a); // suaviza também o começo, sem "dobra" visível
                pixels[x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(a * 255f));
            }

            gradient.SetPixels32(pixels);
            gradient.Apply(false, true);
            gradientFalloff = curve;
            return gradient;
        }

        private static Light FindSun()
        {
            if (RenderSettings.sun != null) return RenderSettings.sun;

            foreach (Light candidate in FindObjectsOfType<Light>())
            {
                if (candidate.type == LightType.Directional) return candidate;
            }

            return null;
        }
    }
}
