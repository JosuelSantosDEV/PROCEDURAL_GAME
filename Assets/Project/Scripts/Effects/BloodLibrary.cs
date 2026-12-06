using UnityEngine;

namespace PROCEDURAL_GAME.Effects
{
    /// <summary>
    /// O que o sangue do combate usa (pacote BloodEffectsPack, versão URP) e os tamanhos/tempos. Fica em Resources (só o que estiver
    /// aqui vai para o build, não o pacote inteiro). Criado e preenchido pelo menu PROCEDURAL_GAME > Effects > Setup Blood Effects
    /// (também chamado pelo Setup Mulher Zumbi); as listas podem ser trocadas no Inspector.
    /// </summary>
    [CreateAssetMenu(menuName = "PROCEDURAL_GAME/Blood Library", fileName = "BloodLibrary")]
    public sealed class BloodLibrary : ScriptableObject
    {
        public const string ResourceName = "BloodLibrary";

        [Header("Respingo no acerto (sistemas de partículas do pacote; o jato sai para a frente do objeto, +Z)")]
        [Tooltip("Respingos de soco, chute e pisão.")]
        public GameObject[] lightSplashes;

        [Tooltip("Respingos de arma (machado) e do golpe fatal.")]
        public GameObject[] heavySplashes;

        [Tooltip("Escala do respingo de soco/chute/pisão (o pacote foi feito para ~1 m de jato).")]
        [Min(0.05f)] public float lightScale = 0.6f;

        [Tooltip("Escala do respingo de arma.")]
        [Min(0.05f)] public float heavyScale = 0.9f;

        [Tooltip("Escala do respingo do golpe que mata.")]
        [Min(0.05f)] public float fatalScale = 1.15f;

        [Tooltip("Escala do respingo quando o JOGADOR é acertado.")]
        [Min(0.05f)] public float playerScale = 0.45f;

        [Tooltip("Cópias prontas de cada prefab de respingo (criadas no começo da partida: criar no meio do combate travaria o celular).")]
        [Range(1, 6)] public int poolPerPrefab = 3;

        [Tooltip("Tempo (s) até um respingo voltar ao pool (as partículas do pacote vivem até 0,5 s).")]
        [Min(0.2f)] public float splashSeconds = 1.5f;

        [Header("Reflexo (brilho molhado)")]
        [Tooltip("Fração do brilho (smoothness) original dos materiais do pacote em respingos e manchas: 1 = original (0,8: dependendo do ângulo o sangue fica branco), 0,5 = metade, 0 = sem reflexo (fosco). Aplicado em cópias dos materiais no começo da partida, sem custo por frame.")]
        [Range(0f, 1f)] public float reflection = 1f;

        [Header("Manchas no chão (quadrados planos do pacote, deitados no relevo)")]
        [Tooltip("Prefabs das manchas (BloodDecal_0N_Static_URP).")]
        public GameObject[] groundDecals;

        [Tooltip("Tamanho (m) da mancha de um golpe leve: mínimo e máximo.")]
        public Vector2 dropSize = new Vector2(0.5f, 0.85f);

        [Tooltip("Tamanho (m) da mancha de um golpe de arma ou fatal.")]
        public Vector2 heavyDropSize = new Vector2(0.8f, 1.3f);

        [Tooltip("Tamanho final (m) da poça sob um corpo caído.")]
        public Vector2 poolSize = new Vector2(1.8f, 2.6f);

        [Tooltip("Tempo (s) até a gota do golpe chegar ao chão.")]
        [Min(0f)] public float dropDelay = 0.25f;

        [Tooltip("Tempo (s) até o corpo caído e a poça começar a se espalhar.")]
        [Min(0f)] public float poolDelay = 1.1f;

        [Tooltip("Tempo (s) da poça se espalhar até o tamanho final.")]
        [Min(0.1f)] public float poolGrowSeconds = 3.5f;

        [Tooltip("Tempo (s) que uma mancha fica no chão (a poça fica o dobro).")]
        [Min(1f)] public float decalLifetime = 45f;

        [Tooltip("Últimos segundos em que a mancha some aos poucos.")]
        [Min(0.1f)] public float decalFadeSeconds = 6f;

        [Tooltip("Máximo de manchas ao mesmo tempo (a mais velha é reaproveitada).")]
        [Range(2, 64)] public int maxDecals = 16;

        [Header("Sangue na tela (jogador acertado)")]
        [Tooltip("Material do pacote (UIEffect/Material/BloodScreen_0N).")]
        public Material screenMaterial;

        [Tooltip("Imagem do pacote (UIEffect/Texture/BloodUISprite).")]
        public Sprite screenSprite;

        [Tooltip("Opacidade logo depois de um golpe.")]
        [Range(0f, 1f)] public float screenHitAlpha = 0.9f;

        [Tooltip("Tempo (s) para o sangue de um golpe sumir da tela.")]
        [Min(0.1f)] public float screenFadeSeconds = 1.4f;

        [Tooltip("Abaixo desta fração de vida a borda da tela fica com um pouco de sangue até a vida subir.")]
        [Range(0f, 1f)] public float lowLifeThreshold = 0.35f;

        [Tooltip("Opacidade do sangue na tela com a vida quase no fim.")]
        [Range(0f, 1f)] public float lowLifeAlpha = 0.4f;
    }
}
