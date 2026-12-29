// One flake of fire: soft, torn by rising noise, brighter than what is behind it and covering some of it. No tag for a render pipeline, so that it shows in the built-in one and in URP.
Shader "Posefinder Sample/Fire"
{
    Properties { _Strength ("Strength", Range(0, 4)) = 1.15 }
    SubShader
    {
        Tags { "Queue" = "Transparent" "RenderType" = "Transparent" "IgnoreProjector" = "True" }
        Pass
        {
            Blend One OneMinusSrcAlpha
            ZWrite Off
            Cull Off
            CGPROGRAM
            #pragma vertex Place
            #pragma fragment Paint
            #include "UnityCG.cginc"

            float _Strength;
            struct Point { float4 at : POSITION; float4 color : COLOR; float2 uv : TEXCOORD0; };
            struct Drawn { float4 at : SV_POSITION; float4 color : COLOR; float2 uv : TEXCOORD0; float2 torn : TEXCOORD1; };

            Drawn Place(Point p)
            {
                Drawn d;
                d.at = UnityObjectToClipPos(p.at);
                d.color = p.color;
                d.uv = p.uv * 2 - 1;
                d.torn = p.uv * 2.6 + p.color.a * 7.3 - float2(0, _Time.y * 1.7);
                return d;
            }

            float Hash(float2 p) { return frac(sin(dot(p, float2(127.1, 311.7))) * 43758.5453); }

            float Noise(float2 p)
            {
                float2 cell = floor(p), t = frac(p);
                t = t * t * (3 - 2 * t);
                return lerp(lerp(Hash(cell), Hash(cell + float2(1, 0)), t.x), lerp(Hash(cell + float2(0, 1)), Hash(cell + 1), t.x), t.y);
            }

            float4 Paint(Drawn d) : SV_Target
            {
                float round_ = saturate(1 - length(d.uv));
                float torn = Noise(d.torn) * 0.65 + Noise(d.torn * 2.3) * 0.35;
                float body = smoothstep(0.02, 0.75, round_ + (torn - 0.55) * 0.75 * saturate(round_ * 4));
                float much = d.color.a * body;
                return float4(d.color.rgb * much * body * _Strength, much * 0.55);
            }
            ENDCG
        }
    }
}
