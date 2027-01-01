Shader "Nocturne/Mobile/Surface"
{
    Properties
    {
        _Color ("Tint", Color) = (1,1,1,1)
        _MainTex ("Albedo", 2D) = "white" {}
        [Normal] _BumpMap ("Normal", 2D) = "bump" {}
        _BumpScale ("Normal strength", Range(0,2)) = 1
        _MetallicGlossMap ("Metallic (R), smoothness (A)", 2D) = "white" {}
        _Metallic ("Metallic", Range(0,1)) = 0
        _Glossiness ("Smoothness", Range(0,1)) = .5
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" }
        LOD 200
        CGPROGRAM
        #pragma target 3.0
        // One forward lighting pass; no extra per-pixel lights or deferred variants.
        #pragma surface surf Standard noforwardadd noshadow exclude_path:deferred exclude_path:prepass
        #include "UnityStandardUtils.cginc"
        sampler2D _MainTex, _BumpMap, _MetallicGlossMap;
        fixed4 _Color;
        half _BumpScale, _Metallic, _Glossiness;
        struct Input { float2 uv_MainTex; };
        void surf(Input IN, inout SurfaceOutputStandard o)
        {
            fixed4 albedo=tex2D(_MainTex, IN.uv_MainTex)*_Color;
            fixed4 mask=tex2D(_MetallicGlossMap, IN.uv_MainTex);
            o.Albedo=albedo.rgb;
            o.Alpha=1;
            o.Normal=UnpackScaleNormal(tex2D(_BumpMap, IN.uv_MainTex), _BumpScale);
            o.Metallic=mask.r*_Metallic;
            o.Smoothness=mask.a*_Glossiness;
            o.Occlusion=1;
        }
        ENDCG
    }
    Fallback "Mobile/Diffuse"
}
