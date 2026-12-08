Shader "Spore/ShipHull"
{
    Properties
    {
        [MainColor] _BaseColor ("Armor Base Color", Color) = (0.34,0.39,0.45,1)
        _StructureColor ("Structural Metal", Color) = (0.105,0.13,0.16,1)
        _PanelColor ("Panel Variation", Color) = (0.42,0.47,0.53,1)
        _DetailMap ("Panel / Grain / Scratch Map", 2D) = "gray" {}
        _DetailNormalMap ("Micro Normal Map", 2D) = "bump" {}
        _Metallic ("Metallic", Range(0,1)) = 0.78
        _Smoothness ("Smoothness", Range(0,1)) = 0.48
        _PanelScale ("Panel Scale", Range(0.1,24)) = 4.0
        _PanelContrast ("Panel Contrast", Range(0,2)) = 0.55
        _MicroNormalStrength ("Micro Normal Strength", Range(0,1)) = 0.22
        _EdgeWearStrength ("Edge Wear", Range(0,1)) = 0.24
        _AOStrength ("Baked AO", Range(0,1)) = 0.55
        _RoughnessVariation ("Roughness Variation", Range(0,1)) = 0.18
        _VertexColorInfluence ("Vertex Color Influence", Range(0,1)) = 0.0
        _PartCoatColor ("Paint Coat Color", Color) = (0.12,0.16,0.20,1)
        _PartDetailColor ("Paint Detail Color", Color) = (0.85,0.68,0.24,1)
        _PartPattern ("Paint Pattern", Range(0,4)) = 0
        _PartCoatAmount ("Paint Pattern Amount", Range(0,1)) = 0
    }

    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" }
        LOD 300
        Cull Back
        ZWrite On

        CGPROGRAM
        #pragma target 3.0
        #pragma surface surf Standard fullforwardshadows
        #pragma vertex vert
        #include "UnityCG.cginc"

        sampler2D _DetailMap;
        sampler2D _DetailNormalMap;
        fixed4 _BaseColor;
        fixed4 _StructureColor;
        fixed4 _PanelColor;
        half _Metallic;
        half _Smoothness;
        half _PanelScale;
        half _PanelContrast;
        half _MicroNormalStrength;
        half _EdgeWearStrength;
        half _AOStrength;
        half _RoughnessVariation;
        half _VertexColorInfluence;
        fixed4 _PartCoatColor;
        fixed4 _PartDetailColor;
        half _PartPattern;
        half _PartCoatAmount;

        struct Input
        {
            float3 objectPos;
            float3 objectNormal;
            float2 uv3_paintCoord;
            float4 color : COLOR;
        };

        void vert(inout appdata_full v, out Input o)
        {
            UNITY_INITIALIZE_OUTPUT(Input, o);
            o.objectPos = v.vertex.xyz;
            o.objectNormal = normalize(v.normal);
            o.uv3_paintCoord = v.texcoord2.xy;
            o.color = v.color;
        }

        inline half HashPatternCell(float2 p)
        {
            return frac(sin(dot(p, float2(127.1, 311.7))) * 43758.5453);
        }

        inline half3 TriplanarWeights(float3 n)
        {
            half3 w = pow(abs(n), 4.0h);
            return w / max(w.x + w.y + w.z, 1e-4h);
        }

        inline fixed4 SampleTri(sampler2D tex, float3 p, half3 w)
        {
            fixed4 x = tex2D(tex, p.zy);
            fixed4 y = tex2D(tex, p.xz);
            fixed4 z = tex2D(tex, p.xy);
            return x * w.x + y * w.y + z * w.z;
        }

        void surf(Input IN, inout SurfaceOutputStandard o)
        {
            float3 n = normalize(IN.objectNormal);
            half3 weights = TriplanarWeights(n);
            float3 p = IN.objectPos * max(_PanelScale, 0.001h);
            fixed4 detail = SampleTri(_DetailMap, p, weights);

            // Texture contract: R=panel boundaries, G=grain, B=scratches, A=fasteners.
            half panel = saturate((detail.r - 0.42h) * (1.0h + _PanelContrast * 5.0h));
            half grain = (detail.g - 0.5h) * 0.045h;
            half scratch = saturate(detail.b * _PanelContrast) * 0.12h;
            half fastener = saturate((detail.a - 0.68h) * 3.0h);

            half edgeWear = saturate(IN.color.r * _EdgeWearStrength);
            half ao = lerp(1.0h, saturate(IN.color.g), _AOStrength);
            half authoredTint = saturate(IN.color.b);
            fixed3 armor = lerp(_BaseColor.rgb, _PanelColor.rgb, panel * 0.16h);
            armor = lerp(armor, _StructureColor.rgb, edgeWear * 0.45h);
            armor *= 1.0h + grain;
            armor *= 1.0h - scratch;
            armor = lerp(armor, saturate(armor * 1.12h + 0.025h), fastener * 0.35h);

            // Vertex B is metadata, not a hidden cyan/blue paint channel. Its influence is opt-in.
            armor = lerp(armor, armor * authoredTint, _VertexColorInfluence);

            // Native ShipDocument paint patterns. Pattern IDs match PartPaintPattern:
            // 0 Solid, 1 Stripes, 2 Panels, 3 Camo, 4 Warning.
            half paintAmount = saturate(_PartCoatAmount);
            // UV3 carries the pre-transform part-local XZ coordinates. This stays stable when
            // a nested subassembly is translated, rotated, mirrored or baked into a Prefab.
            float2 paintPosition = IN.uv3_paintCoord;
            if (_PartPattern > 0.5h && _PartPattern < 1.5h)
            {
                half stripe = step(0.5h, frac((paintPosition.x + paintPosition.y * 0.23) * 2.4));
                armor = lerp(armor, lerp(_PartCoatColor.rgb, _PartDetailColor.rgb, stripe * 0.18h), paintAmount);
            }
            else if (_PartPattern > 1.5h && _PartPattern < 2.5h)
            {
                float2 cell = floor(paintPosition * 1.6);
                half panelSelection = step(0.58h, HashPatternCell(cell));
                armor = lerp(armor, lerp(_PartCoatColor.rgb, _PartDetailColor.rgb, panelSelection), paintAmount);
            }
            else if (_PartPattern > 2.5h && _PartPattern < 3.5h)
            {
                float2 cell = floor(paintPosition * 2.1);
                half patch = HashPatternCell(cell);
                fixed3 camo = lerp(_PartCoatColor.rgb, _PartDetailColor.rgb, step(0.68h, patch));
                armor = lerp(armor, camo, paintAmount);
            }
            else if (_PartPattern > 3.5h)
            {
                half warningStripe = step(0.5h, frac((paintPosition.x + paintPosition.y) * 2.8));
                fixed3 warningColor = lerp(_PartCoatColor.rgb, _PartDetailColor.rgb, warningStripe);
                armor = lerp(armor, warningColor, paintAmount);
            }

            o.Albedo = armor;
            o.Metallic = saturate(_Metallic + edgeWear * 0.12h + fastener * 0.08h);
            o.Smoothness = saturate(_Smoothness - scratch * _RoughnessVariation + fastener * 0.08h);
            o.Occlusion = ao;

            // Keep the hull's macro-normal stable. Detail normal is intentionally subtle and
            // applied in tangent space only; no emission or additive lighting path exists.
            fixed3 detailNormal = UnpackNormal(SampleTri(_DetailNormalMap, p, weights));
            detailNormal.xy *= _MicroNormalStrength;
            o.Normal = normalize(detailNormal);
        }
        ENDCG
    }
    FallBack Off
}
