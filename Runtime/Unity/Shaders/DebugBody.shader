// Paints a body by who moves it: one color for the search, one for the clips laid over it, and everything between for a mix.
// No tag for a render pipeline, so that it shows in the built-in one and in URP.
Shader "Hidden/Posefinder/Debug Body"
{
    Properties
    {
        _Search ("Search", Color) = (0.27, 0.52, 0.86, 1)
        _Half ("Half", Color) = (0.86, 0.80, 0.74, 1)
        _Clip ("Clip", Color) = (0.95, 0.42, 0.08, 1)
        _Picture ("Picture", 2D) = "white" {}
        _Shares ("Left arm, right arm, chest, legs", Vector) = (0, 0, 0, 0)
        _More ("Left hand, right hand, head", Vector) = (0, 0, 0, 0)
    }
    SubShader
    {
        Pass
        {
            CGPROGRAM
            #pragma vertex Place
            #pragma fragment Paint
            #include "UnityCG.cginc"

            fixed4 _Search, _Half, _Clip;
            float4 _Shares, _More;
            sampler2D _Picture;

            struct Point { float4 at : POSITION; float3 out_ : NORMAL; float2 uv : TEXCOORD0; float4 parts : TEXCOORD3; float4 more : TEXCOORD4; };
            struct Drawn { float4 at : SV_POSITION; float3 out_ : TEXCOORD0; float3 to : TEXCOORD1; float2 uv : TEXCOORD2; float share : TEXCOORD3; };

            Drawn Place(Point p)
            {
                Drawn d;
                d.at = UnityObjectToClipPos(p.at);
                d.out_ = UnityObjectToWorldNormal(p.out_);
                d.to = _WorldSpaceCameraPos - mul(unity_ObjectToWorld, p.at).xyz;
                d.uv = p.uv;
                d.share = saturate(dot(p.parts, _Shares) + dot(p.more, _More));
                return d;
            }

            fixed4 Paint(Drawn d) : SV_Target
            {
                fixed3 tone = d.share < 0.5 ? lerp(_Search.rgb, _Half.rgb, d.share * 2) : lerp(_Half.rgb, _Clip.rgb, d.share * 2 - 1);
                // Enough of the body's own picture to tell a face from the back of a head
                float own = dot(tex2D(_Picture, d.uv).rgb, float3(0.3, 0.59, 0.11));
                tone *= lerp(1, saturate(own * 1.6 + 0.25), 0.45);
                float3 n = normalize(d.out_), to = normalize(d.to);
                float light = 0.50 + 0.62 * saturate(dot(n, normalize(float3(0.35, 0.8, -0.45))) * 0.6 + 0.4);
                float rim = pow(1 - saturate(dot(n, to)), 3) * 0.30;
                return fixed4(tone * light + rim, 1);
            }
            ENDCG
        }
        Pass
        {
            Tags { "LightMode" = "ShadowCaster" }
            CGPROGRAM
            #pragma vertex Place
            #pragma fragment Paint
            #pragma multi_compile_shadowcaster
            #include "UnityCG.cginc"

            struct Drawn { V2F_SHADOW_CASTER; };

            Drawn Place(appdata_base v)
            {
                Drawn o;
                TRANSFER_SHADOW_CASTER_NORMALOFFSET(o)
                return o;
            }

            float4 Paint(Drawn i) : SV_Target { SHADOW_CASTER_FRAGMENT(i) }
            ENDCG
        }
    }
}
