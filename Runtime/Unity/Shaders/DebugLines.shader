// Lines, arrows and points for the debug view. A vertex with a tangent is widened across the view, one without becomes a round point.
// Hidden parts are drawn faintly, so that a line behind the body can still be followed.
Shader "Hidden/Posefinder/Debug Lines"
{
    SubShader
    {
        Tags { "Queue" = "Transparent+100" }
        CGINCLUDE
        #include "UnityCG.cginc"

        struct Vertex { float4 position : POSITION; fixed4 color : COLOR; float4 tangent : TEXCOORD0; float2 corner : TEXCOORD1; };
        struct Fragment { float4 position : SV_POSITION; fixed4 color : COLOR; float3 corner : TEXCOORD0; };

        Fragment Expand(Vertex v)
        {
            Fragment f;
            float3 world = v.position.xyz, view = _WorldSpaceCameraPos - world;
            // At least about a pixel and a half wide at any distance
            float width = max(v.tangent.w, length(view) * 1.5 / (_ScreenParams.y * abs(unity_CameraProjection._m11)));
            bool isPoint = dot(v.tangent.xyz, v.tangent.xyz) < 1e-8;
            if (isPoint) world += (UNITY_MATRIX_V[0].xyz * v.corner.x + UNITY_MATRIX_V[1].xyz * v.corner.y) * width;
            else world += normalize(cross(v.tangent.xyz, view)) * v.corner.x * (v.tangent.w > 0 ? width : 0);
            f.position = mul(UNITY_MATRIX_VP, float4(world, 1));
            f.color = v.color;
            f.corner = float3(v.corner, isPoint);
            return f;
        }

        fixed4 Shade(Fragment f)
        {
            float edge = f.corner.z > 0.5 ? length(f.corner.xy) : abs(f.corner.x);
            f.color.a *= saturate((1 - edge) / max(fwidth(edge), 1e-4));
            return f.color;
        }
        ENDCG

        Pass
        {
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            ZTest Greater
            Cull Off
            CGPROGRAM
            #pragma vertex Expand
            #pragma fragment Hidden
            fixed4 Hidden(Fragment f) : SV_Target { fixed4 c = Shade(f); c.a *= 0.25; return c; }
            ENDCG
        }
        Pass
        {
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            ZTest LEqual
            Cull Off
            CGPROGRAM
            #pragma vertex Expand
            #pragma fragment Visible
            fixed4 Visible(Fragment f) : SV_Target { return Shade(f); }
            ENDCG
        }
    }
}
