Shader "Spore/CanopyGlass"
{
    Properties
    {
        _GlassColor ("Deep coated glass", Color) = (0.015,0.035,0.055,0.94)
        _FresnelColor ("Cobalt Fresnel", Color) = (0.055,0.22,0.34,1)
        _Opacity ("Opacity", Range(0.5,1)) = 0.96
        _GlassFresnel ("Fresnel Power", Range(0.5,6)) = 3.2
        _ReflectionStrength ("Reflection Strength", Range(0,2)) = 0.36
        _HighlightStrength ("Studio Highlight", Range(0,2)) = 0.75
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" }
        LOD 200
        Blend SrcAlpha OneMinusSrcAlpha
        ZWrite Off
        Cull Back
        Pass
        {
            Tags { "LightMode"="ForwardBase" }
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "UnityCG.cginc"
            #include "Lighting.cginc"
            #include "AutoLight.cginc"
            #pragma multi_compile_fwdbase
            fixed4 _GlassColor;
            fixed4 _FresnelColor;
            float _Opacity;
            float _GlassFresnel;
            float _ReflectionStrength;
            float _HighlightStrength;
            struct appdata { float4 vertex : POSITION; float3 normal : NORMAL; float2 uv : TEXCOORD0; };
            struct v2f { float4 pos : SV_POSITION; float3 worldPos : TEXCOORD0; float3 normal : TEXCOORD1; float2 uv : TEXCOORD2; SHADOW_COORDS(3) };
            v2f vert(appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.worldPos = mul(unity_ObjectToWorld, v.vertex).xyz;
                o.normal = UnityObjectToWorldNormal(v.normal);
                o.uv = v.uv;
                TRANSFER_SHADOW(o);
                return o;
            }
            fixed4 frag(v2f i) : SV_Target
            {
                float3 n = normalize(i.normal);
                float3 v = normalize(_WorldSpaceCameraPos.xyz - i.worldPos);
                UNITY_LIGHT_ATTENUATION(atten, i, i.worldPos);
                float fresnel = pow(1.0 - saturate(dot(n, v)), _GlassFresnel);
                float3 lightDir = normalize(_WorldSpaceLightPos0.xyz);
                float diffuse = saturate(dot(n, lightDir));
                float3 reflectedLight = reflect(-lightDir, n);
                float specular = pow(saturate(dot(reflectedLight, v)), 72.0);
                float reflectionBand = pow(saturate(dot(reflectedLight, v)), 18.0) * _HighlightStrength;
                float3 ambient = max(ShadeSH9(float4(n, 1.0)), 0.0);
                float3 color = _GlassColor.rgb * (ambient + _LightColor0.rgb * diffuse * atten * 0.28);
                color += _LightColor0.rgb * specular * _HighlightStrength * 1.35 * atten;
                color += _LightColor0.rgb * _FresnelColor.rgb * fresnel * _ReflectionStrength * atten * 0.20;
                color += _LightColor0.rgb * _FresnelColor.rgb * reflectionBand * 0.12 * atten;
                return fixed4(color, saturate(_Opacity + fresnel * 0.025));
            }
            ENDCG
        }
    }
    FallBack Off
}
