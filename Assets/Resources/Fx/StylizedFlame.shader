// Llama estilizada para sprites (URP 2D): la forma de la llama (canal R de la máscara) se deforma con remolinos que suben,
// se colorea con un degradado de fuego (LUT) y se "erosiona" con el alfa del color del sprite (alfa bajo = llama que se apaga).
// Texturas del pack Stylized Fire de Vefects (sus shaders originales son del render básico y no funcionan en URP).
Shader "FourSouls/StylizedFlame"
{
    Properties
    {
        [PerRendererData] _MainTex ("Flame Mask (R)", 2D) = "white" {}
        _NoiseTex ("Swirls", 2D) = "gray" {}
        _LUT ("Fire LUT", 2D) = "white" {}
        _NoiseScale ("Noise Scale (world)", Float) = 0.5
        _NoiseSpeed ("Noise Speed", Vector) = (0.04, -0.7, 0, 0)
        _Distortion ("Distortion", Float) = 0.35
        _Emissive ("Emissive", Float) = 1.35
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "IgnoreProjector"="True" "RenderType"="Transparent" "PreviewType"="Plane" "CanUseSpriteAtlas"="True" }
        Cull Off Lighting Off ZWrite Off
        Blend SrcAlpha OneMinusSrcAlpha

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            sampler2D _NoiseTex;
            sampler2D _LUT;
            float _NoiseScale;
            float4 _NoiseSpeed;
            float _Distortion;
            float _Emissive;

            struct appdata_t
            {
                float4 vertex : POSITION;
                float2 texcoord : TEXCOORD0;
                float4 color : COLOR;
            };

            struct v2f
            {
                float4 vertex : SV_POSITION;
                float2 uv : TEXCOORD0;
                float2 nuv : TEXCOORD1;
                float4 color : COLOR;
            };

            v2f vert (appdata_t v)
            {
                v2f o;
                o.vertex = UnityObjectToClipPos(v.vertex);
                o.uv = v.texcoord;
                float2 w = mul(unity_ObjectToWorld, v.vertex).xy;
                o.nuv = w * _NoiseScale; // ruido en espacio de mundo: todas las llamas comparten el mismo "fuego"
                o.color = v.color;
                return o;
            }

            fixed4 frag (v2f i) : SV_Target
            {
                float t = _Time.y;
                float n1 = tex2D(_NoiseTex, i.nuv + _NoiseSpeed.xy * t).g;
                float n2 = tex2D(_NoiseTex, i.nuv * 0.63 + _NoiseSpeed.xy * t * 0.55 + float2(0.37, 0.11)).b;
                // Más deformación arriba (la punta de la llama baila), casi nada en la base
                float up = saturate(i.uv.y);
                float2 duv = i.uv + float2((n1 - 0.5) * _Distortion * 0.6, (n2 - 0.5) * _Distortion) * up;
                float shape = tex2D(_MainTex, duv).r;
                float noise = (n1 + n2) * 0.5;
                float v = shape * (0.45 + 1.1 * noise);
                float erosion = saturate(1.0 - i.color.a) * 0.9; // alfa del sprite → erosión
                float a = smoothstep(erosion + 0.08, erosion + 0.22, v);
                float heat = saturate((v - erosion) * 1.6);
                fixed3 col = tex2D(_LUT, float2(heat, 0.5)).rgb * _Emissive * i.color.rgb;
                return fixed4(col, a);
            }
            ENDCG
        }
    }
}
