// Colors a body by the weight of layered clips per bone: one color for the pose search, one for the clip, and a gradient for weights between.
// Without a render pipeline tag, so that it is rendered in the Built-in Render Pipeline and in URP.
Shader "Hidden/Posefinder/Debug Body"
{
    Properties
    {
        _Search ("Search", Color) = (0.27, 0.52, 0.86, 1)
        _Half ("Half", Color) = (0.86, 0.80, 0.74, 1)
        _Clip ("Clip", Color) = (0.95, 0.42, 0.08, 1)
        _Picture ("Picture", 2D) = "white" {}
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
            // One weight per joint
            float _Weights[256];
            sampler2D _Picture;

            struct Point { float4 at : POSITION; float3 out_ : NORMAL; float2 uv : TEXCOORD0; float4 joints : TEXCOORD3; float4 much : TEXCOORD4; };
            struct Drawn { float4 at : SV_POSITION; float3 out_ : TEXCOORD0; float3 to : TEXCOORD1; float2 uv : TEXCOORD2; float share : TEXCOORD3; };

            Drawn Place(Point p)
            {
                Drawn d;
                d.at = UnityObjectToClipPos(p.at);
                d.out_ = UnityObjectToWorldNormal(p.out_);
                d.to = _WorldSpaceCameraPos - mul(unity_ObjectToWorld, p.at).xyz;
                d.uv = p.uv;
                int4 at = (int4)(p.joints + 0.5);
                d.share = saturate(dot(p.much, float4(_Weights[at.x], _Weights[at.y], _Weights[at.z], _Weights[at.w])));
                return d;
            }

            fixed4 Paint(Drawn d) : SV_Target
            {
                fixed3 tone = d.share < 0.5 ? lerp(_Search.rgb, _Half.rgb, d.share * 2) : lerp(_Half.rgb, _Clip.rgb, d.share * 2 - 1);
                // A part of the original texture is kept, so that the orientation of the head remains visible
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
