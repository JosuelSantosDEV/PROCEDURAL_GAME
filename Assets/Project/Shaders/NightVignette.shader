// Laterais escuras da noite (NightVignette): degradê preto calculado POR PIXEL, sem textura, com pontilhado ("dithering") de ruído.
// Por que existe: a tela tem só 256 tons por canal e, numa cena escura, um degradê de preto por cima passa por pouquíssimos tons
// distintos ao longo de centenas de pixels: aparecem COLUNAS (banding; o usuário viu em About/degrade_noite.png). O ruído soma até 1 tom
// a cada pixel antes do arredondamento da tela (no projeto em Linear, o tom de uma cor escura), então tons vizinhos se misturam e as colunas somem (o ruído em si é invisível).
// Mistura pré-multiplicada (One, OneMinusSrcAlpha): resultado = ruído + cena × (1 − alfa).
// Uso: imagem de UI (RawImage) com este material; u = 0 na borda da tela e 1 no fim da faixa (a faixa da direita é espelhada pelo uvRect).
// A cor do vértice (alfa) é a força da noite, controlada pelo NightVignette.
Shader "PROCEDURAL_GAME/UI/NightVignette"
{
    Properties
    {
        [PerRendererData] _MainTex ("Textura (não usada)", 2D) = "white" {}
        _Falloff ("Curva do degradê (1 = cresce por igual até a borda)", Range(0.5, 4)) = 1
        _Dither ("Força do pontilhado (em tons de 0 a 255)", Range(0, 3)) = 1
    }

    SubShader
    {
        Tags { "Queue" = "Transparent" "IgnoreProjector" = "True" "RenderType" = "Transparent" "PreviewType" = "Plane" "CanUseSpriteAtlas" = "True" }

        Cull Off
        Lighting Off
        ZWrite Off
        ZTest [unity_GUIZTestMode]
        Blend One OneMinusSrcAlpha

        Pass
        {
            CGPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 2.0

            #include "UnityCG.cginc"

            struct Attributes
            {
                float4 vertex : POSITION;
                float4 color : COLOR;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 position : SV_POSITION;
                half4 color : COLOR;
                float2 uv : TEXCOORD0;
            };

            half _Falloff;
            half _Dither;

            Varyings Vert(Attributes input)
            {
                Varyings output;
                output.position = UnityObjectToClipPos(input.vertex);
                output.color = input.color;
                output.uv = input.uv;
                return output;
            }

            // Ruído de gradiente intercalado (Jimenez): barato, sem textura e sem padrão visível.
            float InterleavedGradientNoise(float2 pixel)
            {
                return frac(52.9829189 * frac(dot(pixel, float2(0.06711056, 0.00583715))));
            }

            half4 Frag(Varyings input) : SV_Target
            {
                // 1 na borda da tela, 0 no fim da faixa; suavizado nas duas pontas (sem "dobra" no início da faixa).
                half edge = pow(saturate(1.0 - input.uv.x), _Falloff);
                edge = edge * edge * (3.0 - 2.0 * edge);

                half alpha = edge * input.color.a;

                // 1 tom da tela: no projeto em Linear a cor sai em espaço linear e a tela converte para sRGB, onde um tom escuro
                // (os da noite, ~10 a 40 de 255) vale só ~0,0006 em linear; 1/255 em linear viraria um véu cinza visível.
            #ifdef UNITY_COLORSPACE_GAMMA
                half toneStep = 1.0 / 255.0;
            #else
                half toneStep = 0.0006;
            #endif
                half noise = (half)InterleavedGradientNoise(input.position.xy) * _Dither * toneStep;

                // Pré-multiplicado: cor = só o pontilhado (o preto vem do "cena × (1 − alfa)" da mistura).
                return half4(noise, noise, noise, alpha);
            }
            ENDCG
        }
    }
}
