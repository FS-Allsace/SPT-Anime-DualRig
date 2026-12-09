Shader "SPT/GFL2/Face 6000"
{
    Properties
    {
        _MainTex ("Color", 2D) = "white" {}
        _Surface ("Surface (0 skin, 1 hair, 2 eye, 3 iris, 4 ornament, 5 cloth, 6 stocking, 7 metal)", Float) = 0
        _Cull ("Cull", Float) = 2
        _Cutoff ("Alpha Cutoff", Float) = 0.0
        _IrisUv ("Iris UV bounds", Vector) = (0,0,1,1)
        _VepleyHead ("Head lighting variant", Float) = 1
        _RMO ("Roughness / Metalness / AO", 2D) = "white" {}
        _HasRMO ("Use packed RMO", Float) = 0
        _BumpMap ("Normal Map", 2D) = "bump" {}
        _HasBump ("Use Normal Map", Float) = 0
        _BumpScale ("Normal Scale", Float) = 0.30
        _HairSpecTex ("Hair Specular Mask", 2D) = "black" {}
        _HasHairSpec ("Use Hair Specular Mask", Float) = 0
        _HairColorize ("Silver/Pink Kuro Hair Tint", Float) = 0.0
        _UseGIFlatten ("Use GI Flatten", Float) = 1.0
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" }
        LOD 200

        CGINCLUDE
        #include "Gfl2SoftShadow.cginc"
        #include "UnityCG.cginc"
        #include "UnityGBuffer.cginc"

        sampler2D _MainTex;
        float4 _MainTex_ST;
        sampler2D _RMO;
        sampler2D _BumpMap;
        sampler2D _HairSpecTex;

        float _Surface;
        float _Cull;
        float _Cutoff;
        float4 _IrisUv;
        float _VepleyHead;
        float _HasRMO;
        float _HasBump;
        float _BumpScale;
        float _HasHairSpec;
        float _HairColorize;
        float _UseGIFlatten;

        static const half3 LUMA_W = half3(0.2126729, 0.7151522, 0.0721750);

        struct PlanASurface
        {
            half3 albedo;
            half3 specular;
            half smoothness;
            half occlusion;
            half3 extraEmission;
            half3 worldNormal;
            float3 worldPos;
            half3 viewDir;
            half3 viewDirOS;
        };

        half3 EvalDominantSHDir()
        {
            half3 shVec = half3(
                dot(unity_SHAr.xyz, LUMA_W),
                dot(unity_SHAg.xyz, LUMA_W),
                dot(unity_SHAb.xyz, LUMA_W));
            half lenSq = dot(shVec, shVec);
            return lenSq > 1e-4 ? (shVec * rsqrt(lenSq)) : normalize(half3(0.32, 0.84, 0.44));
        }

        half3 EvalFlattenedSH(half3 worldNormal, half flattenAmount)
        {
            half3 shRaw = max(half3(0, 0, 0), ShadeSH9(half4(worldNormal, 1.0)));
            half3 shSafe = max(shRaw, half3(0.001, 0.001, 0.001));
            half shLuma = dot(shSafe, LUMA_W);
            half3 shDC = max(half3(0, 0, 0),
                half3(unity_SHAr.w, unity_SHAg.w, unity_SHAb.w) +
                half3(unity_SHBr.z, unity_SHBg.z, unity_SHBb.z) * 0.3333);
            half dcLuma = max(dot(shDC, LUMA_W), 0.001);
            half3 shFlat = (shSafe / shLuma) * dcLuma;
            return lerp(shRaw, shFlat, saturate(flattenAmount));
        }

        PlanASurface EvalPlanASurface(
            float2 uv,
            half3 geomNormal,
            half3 geomTangent,
            half3 geomBitangent,
            float3 worldPos,
            half3 viewDirOS)
        {
            half4 texel = tex2Dbias(_MainTex, float4(uv, 0, abs(_Surface - 1.0) < 0.1 ? 1.15 : 0));
            if (_Cutoff > 0.001)
            {
                clip(texel.a - _Cutoff);
            }

            PlanASurface s;
            half3 baseN = normalize(geomNormal);
            half3 rawT = geomTangent - baseN * dot(geomTangent, baseN);
            half tLenSq = dot(rawT, rawT);
            half3 baseT = tLenSq > 1e-5 ? (rawT * rsqrt(tLenSq)) : normalize(cross(baseN, abs(baseN.y) < 0.9 ? half3(0, 1, 0) : half3(1, 0, 0)));
            half bLenSq = dot(geomBitangent, geomBitangent);
            half3 baseB = bLenSq > 1e-5 ? normalize(geomBitangent) : normalize(cross(baseN, baseT));

            if (_HasBump > 0.5)
            {
                half3 nTS = UnpackNormal(tex2D(_BumpMap, uv));
                nTS.xy *= _BumpScale;
                s.worldNormal = normalize(baseT * nTS.x + baseB * nTS.y + baseN * nTS.z);
            }
            else
            {
                s.worldNormal = baseN;
            }
            s.worldPos = worldPos;
            s.viewDir = normalize((half3)UnityWorldSpaceViewDir(worldPos));
            s.viewDirOS = viewDirOS;

            half3 color = texel.rgb;
            half baseLuma = dot(color, LUMA_W);
            half3 rmo = lerp(half3(0.64, 0.0, 1.0), tex2D(_RMO, uv).rgb, saturate(_HasRMO));

            half3 emission = half3(0, 0, 0);
            half3 specColor = half3(0.03, 0.03, 0.03);
            half smoothness = 0.10;
            half ndv = saturate(dot(s.worldNormal, s.viewDir));
            half rim = pow(1.0 - ndv, 2.8);

            if (_Surface < 0.5) // Face / Neck Skin
            {
                half skinBand = smoothstep(0.28, 0.78, baseLuma);
                color = lerp(color, color * half3(1.03, 0.96, 0.96), skinBand * 0.26);
                emission += color * half3(0.085, 0.048, 0.046) * rim;
                smoothness = 0.08;
                specColor = half3(0.025, 0.022, 0.022);
            }
            else if (abs(_Surface - 1.0) < 0.1) // Hair (preserves character native hair palette when _HairColorize=0)
            {
                if (_HairColorize > 0.5)
                {
                    half3 silver = lerp(half3(0.46, 0.50, 0.62), half3(0.92, 0.95, 1.00), smoothstep(0.08, 0.85, baseLuma));
                    half pink = smoothstep(0.06, 0.30, color.r - color.g);
                    color = lerp(lerp(color, silver, 0.48), color, pink);
                }
                half hairSpc = _HasHairSpec > 0.5 ? tex2D(_HairSpecTex, uv).r : 0.0;
                half ring = smoothstep(0.18, 0.75, hairSpc) * saturate(ndv * 0.7 + 0.3);
                emission += color * half3(0.14, 0.15, 0.18) * ring;
                emission += color * half3(0.050, 0.056, 0.080) * rim;
                smoothness = lerp(0.20, 0.44, hairSpc);
                specColor = lerp(half3(0.065, 0.072, 0.095), half3(0.18, 0.20, 0.24), hairSpc);
            }
            else if (abs(_Surface - 3.0) < 0.1) // Iris
            {
                float2 eyeUv = saturate((uv - _IrisUv.xy) * _IrisUv.zw);
                if (_VepleyHead > 0.5)
                {
                    half3 localView = normalize(viewDirOS + half3(0, 0, 1e-5));
                    eyeUv += clamp(localView.xy, -0.6, 0.6) * 0.055;
                }
                half spot = 1.0 - smoothstep(0.62, 1.0, length((eyeUv - float2(0.63, 0.70)) / float2(0.085, 0.10)));
                half glint = 1.0 - smoothstep(0.45, 1.0, length((eyeUv - float2(0.35, 0.31)) / float2(0.035, 0.05)));
                color *= lerp(1.02, 0.77, smoothstep(0.35, 0.98, eyeUv.y));
                emission += half3(0.95, 0.98, 1.0) * (0.72 * spot + 0.32 * glint);
                smoothness = 0.58;
                specColor = half3(0.14, 0.14, 0.16);
            }
            else if (abs(_Surface - 2.0) < 0.1) // EyeWhite
            {
                smoothness = 0.15;
                specColor = half3(0.03, 0.03, 0.03);
            }
            else if (_Surface > 6.5) // Metallic Tiara / Gems
            {
                half metal = saturate(rmo.g);
                smoothness = lerp(0.45, 0.85, saturate(1.0 - rmo.r));
                specColor = lerp(half3(0.10, 0.11, 0.13), color * 0.78, metal);
            }
            else // Ornament / Lashes / Brows / Cloth
            {
                smoothness = saturate(1.0 - rmo.r) * 0.35;
                specColor = lerp(half3(0.045, 0.048, 0.058), color * 0.25, saturate(rmo.g));
            }

            s.albedo = color;
            s.specular = specColor;
            s.smoothness = smoothness;
            s.occlusion = lerp(0.85, 1.0, rmo.b);
            s.extraEmission = emission;
            return s;
        }
        ENDCG

        Pass
        {
            Name "DEFERRED"
            Tags { "LightMode" = "Deferred" }
            Blend Off
            ZWrite On
            ZTest LEqual
            Cull [_Cull]
            ColorMask RGBA

            CGPROGRAM
            #pragma target 3.0
            #pragma vertex vertDeferred
            #pragma fragment fragDeferred
            #pragma multi_compile_prepassfinal

            struct a2vDef
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                float4 tangent : TANGENT;
                float2 texcoord : TEXCOORD0;
            };

            struct v2fDef
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                half3 worldNormal : TEXCOORD1;
                half3 worldTangent : TEXCOORD2;
                half3 worldBitangent : TEXCOORD3;
                float3 worldPos : TEXCOORD4;
                half3 viewDirOS : TEXCOORD5;
            };

            v2fDef vertDeferred(a2vDef v)
            {
                v2fDef o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = TRANSFORM_TEX(v.texcoord, _MainTex);
                o.worldNormal = UnityObjectToWorldNormal(v.normal);
                o.worldTangent = UnityObjectToWorldDir(v.tangent.xyz);
                o.worldBitangent = cross(o.worldNormal, o.worldTangent) * (v.tangent.w * unity_WorldTransformParams.w);
                o.worldPos = mul(unity_ObjectToWorld, v.vertex).xyz;
                o.viewDirOS = ObjSpaceViewDir(v.vertex);
                return o;
            }

            void fragDeferred(
                v2fDef i,
                fixed facing : VFACE,
                out half4 outGBuffer0 : SV_Target0,
                out half4 outGBuffer1 : SV_Target1,
                out half4 outGBuffer2 : SV_Target2,
                out half4 outEmission : SV_Target3)
            {
                half signFace = facing < 0 ? -1.0h : 1.0h;
                PlanASurface s = EvalPlanASurface(
                    i.uv,
                    i.worldNormal * signFace,
                    i.worldTangent,
                    i.worldBitangent,
                    i.worldPos,
                    i.viewDirOS);

                half isSkin = (_Surface < 0.5) ? 1.0 : 0.0;
                half isHair = (abs(_Surface - 1.0) < 0.1) ? 1.0 : 0.0;
                half isEye  = (abs(_Surface - 2.0) < 0.1 || abs(_Surface - 3.0) < 0.1) ? 1.0 : 0.0;

                half deferredShare = isEye  > 0.5 ? 0.05
                                   : isSkin > 0.5 ? 0.11
                                   : isHair > 0.5 ? 0.22
                                   :                0.35;

                half3 shLight = EvalFlattenedSH(s.worldNormal, max(_UseGIFlatten, isSkin));
                half shLuma = dot(shLight, LUMA_W);
                half stylizedShare = 1.0 - deferredShare;

                UnityStandardData data;
                data.diffuseColor  = s.albedo * deferredShare;
                data.occlusion     = s.occlusion;
                data.specularColor = s.specular;
                data.smoothness    = s.smoothness;
                data.normalWorld   = s.worldNormal;
                UnityStandardDataToGbuffer(data, outGBuffer0, outGBuffer1, outGBuffer2);

                half3 keyDir = EvalDominantSHDir();
                half ndotl = dot(s.worldNormal, keyDir);
                half band = smoothstep(0.18, 0.72, smoothstep(-0.75, 0.75, ndotl));
                half3 rampTint = isSkin > 0.5 ? lerp(half3(0.95, 0.85, 0.85), half3(1.00, 0.96, 0.94), band)
                               : isHair > 0.5 ? lerp(half3(0.80, 0.82, 0.88), half3(1.00, 0.99, 1.00), band)
                               :                lerp(half3(0.88, 0.88, 0.92), half3(1.00, 1.00, 1.00), band);

                half dayFloor = isEye > 0.5 ? 0.68 : isSkin > 0.5 ? 0.56 : 0.40;
                half envFloor = Gfl2AnimeFloor(shLuma, dayFloor);
                rampTint = Gfl2AnimeRamp(rampTint, shLuma, 0.16);
                half ambientScale = clamp(shLuma * 1.15 + envFloor, envFloor, 1.05);

                half3 stylizedBase = s.albedo * rampTint * stylizedShare * s.occlusion * ambientScale;
                half emitScale = isEye > 0.5 ? max(0.68, ambientScale) : ambientScale;
                half3 emissiveColor = stylizedBase + s.extraEmission * emitScale;

                #ifndef UNITY_HDR_ON
                    emissiveColor = exp2(-emissiveColor);
                #endif

                outEmission = half4(emissiveColor, 1.0);
            }
            ENDCG
        }

        Pass
        {
            Name "FORWARDBASE"
            Tags { "LightMode" = "ForwardBase" }
            Blend Off
            ZWrite On
            ZTest LEqual
            Cull [_Cull]
            ColorMask RGBA

            CGPROGRAM
            #pragma target 3.0
            #pragma vertex vertFwd
            #pragma fragment fragFwd
            #pragma multi_compile_fwdbase
            #include "Lighting.cginc"
            #include "AutoLight.cginc"

            struct a2vFwd
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                float4 tangent : TANGENT;
                float2 texcoord : TEXCOORD0;
            };

            struct v2fFwd
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                half3 worldNormal : TEXCOORD1;
                half3 worldTangent : TEXCOORD2;
                half3 worldBitangent : TEXCOORD3;
                float3 worldPos : TEXCOORD4;
                half3 viewDirOS : TEXCOORD5;
                SHADOW_COORDS(6)
            };

            v2fFwd vertFwd(a2vFwd v)
            {
                v2fFwd o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = TRANSFORM_TEX(v.texcoord, _MainTex);
                o.worldNormal = UnityObjectToWorldNormal(v.normal);
                o.worldTangent = UnityObjectToWorldDir(v.tangent.xyz);
                o.worldBitangent = cross(o.worldNormal, o.worldTangent) * (v.tangent.w * unity_WorldTransformParams.w);
                o.worldPos = mul(unity_ObjectToWorld, v.vertex).xyz;
                o.viewDirOS = ObjSpaceViewDir(v.vertex);
                TRANSFER_SHADOW(o);
                return o;
            }

            fixed4 fragFwd(v2fFwd i, fixed facing : VFACE) : SV_Target
            {
                half signFace = facing < 0 ? -1.0h : 1.0h;
                PlanASurface s = EvalPlanASurface(
                    i.uv,
                    i.worldNormal * signFace,
                    i.worldTangent,
                    i.worldBitangent,
                    i.worldPos,
                    i.viewDirOS);

                half3 l = normalize((half3)UnityWorldSpaceLightDir(s.worldPos) + half3(0, 0, 1e-5));
                half3 h = normalize(s.viewDir + l);
                half ndotl = dot(s.worldNormal, l);
                half atten = SHADOW_ATTENUATION(i);

                half isSkin = (_Surface < 0.5) ? 1.0 : 0.0;
                half isHair = (abs(_Surface - 1.0) < 0.1) ? 1.0 : 0.0;
                half isEye  = (abs(_Surface - 2.0) < 0.1 || abs(_Surface - 3.0) < 0.1) ? 1.0 : 0.0;

                half shadowMix = isSkin > 0.5 ? lerp(0.84, 1.0, atten) : lerp(0.72, 1.0, atten);
                half band = smoothstep(0.18, 0.72, smoothstep(-0.75, 0.75, ndotl * shadowMix));
                half3 ramp = isSkin > 0.5 ? lerp(half3(0.95, 0.85, 0.85), half3(1.00, 0.96, 0.94), band)
                           : isHair > 0.5 ? lerp(half3(0.80, 0.82, 0.88), half3(1.00, 0.99, 1.00), band)
                           :                lerp(half3(0.88, 0.88, 0.92), half3(1.00, 1.00, 1.00), band);

                half3 shLight = EvalFlattenedSH(s.worldNormal, max(_UseGIFlatten, isSkin));
                half3 directLight = (half3)_LightColor0.rgb;
                half sceneLuma = max(dot(shLight, LUMA_W), dot(max(directLight, 0.0), LUMA_W) * 0.45);
                half dayFloor = isEye > 0.5 ? 0.68 : isSkin > 0.5 ? 0.56 : 0.40;
                half envFloor = Gfl2AnimeFloor(sceneLuma, dayFloor);
                ramp = Gfl2AnimeRamp(ramp, sceneLuma, 0.16);
                half envLuma = clamp(dot(shLight, LUMA_W) * 0.9 + dot(directLight, LUMA_W) * 0.35 + envFloor, envFloor, 1.12);

                half specPow = lerp(18.0, 84.0, s.smoothness);
                half spec = pow(saturate(dot(s.worldNormal, h)), specPow);
                half specRamp = smoothstep(0.24, 0.66, spec) * saturate(ndotl * atten);
                half3 specContrib = s.specular * specRamp * directLight * (isSkin > 0.5 ? 0.05 : 0.20);

                half emitScale = isEye > 0.5 ? max(0.68, envLuma) : envLuma;
                return fixed4(s.albedo * ramp * s.occlusion * envLuma + specContrib + s.extraEmission * emitScale, 1.0);
            }
            ENDCG
        }

        Pass
        {
            Name "FORWARDADD"
            Tags { "LightMode" = "ForwardAdd" }
            Blend One One, Zero One
            ZWrite Off
            ZTest LEqual
            Cull [_Cull]
            ColorMask RGBA

            CGPROGRAM
            #pragma target 3.0
            #pragma vertex vertAdd
            #pragma fragment fragAdd
            #pragma multi_compile_fwdadd_fullshadows
            #include "Lighting.cginc"
            #include "AutoLight.cginc"

            struct a2vAdd
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                float4 tangent : TANGENT;
                float2 texcoord : TEXCOORD0;
            };

            struct v2fAdd
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                half3 worldNormal : TEXCOORD1;
                half3 worldTangent : TEXCOORD2;
                half3 worldBitangent : TEXCOORD3;
                float3 worldPos : TEXCOORD4;
                half3 viewDirOS : TEXCOORD5;
                LIGHTING_COORDS(6, 7)
            };

            v2fAdd vertAdd(a2vAdd v)
            {
                v2fAdd o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = TRANSFORM_TEX(v.texcoord, _MainTex);
                o.worldNormal = UnityObjectToWorldNormal(v.normal);
                o.worldTangent = UnityObjectToWorldDir(v.tangent.xyz);
                o.worldBitangent = cross(o.worldNormal, o.worldTangent) * (v.tangent.w * unity_WorldTransformParams.w);
                o.worldPos = mul(unity_ObjectToWorld, v.vertex).xyz;
                o.viewDirOS = ObjSpaceViewDir(v.vertex);
                TRANSFER_VERTEX_TO_FRAGMENT(o);
                return o;
            }

            fixed4 fragAdd(v2fAdd i, fixed facing : VFACE) : SV_Target
            {
                half signFace = facing < 0 ? -1.0h : 1.0h;
                PlanASurface s = EvalPlanASurface(
                    i.uv,
                    i.worldNormal * signFace,
                    i.worldTangent,
                    i.worldBitangent,
                    i.worldPos,
                    i.viewDirOS);

                half3 l = normalize((half3)UnityWorldSpaceLightDir(s.worldPos) + half3(0, 0, 1e-5));
                half3 h = normalize(s.viewDir + l);
                UNITY_LIGHT_ATTENUATION(atten, i, s.worldPos);

                half ndotl = saturate(dot(s.worldNormal, l));
                half isSkin = (_Surface < 0.5) ? 1.0 : 0.0;
                half specPow = lerp(18.0, 84.0, s.smoothness);
                half spec = pow(saturate(dot(s.worldNormal, h)), specPow) * ndotl;

                half3 contrib = (s.albedo * ndotl * 0.42 + s.specular * spec * (isSkin > 0.5 ? 0.05 : 0.18)) * (half3)_LightColor0.rgb * atten;
                return fixed4(contrib, 1.0);
            }
            ENDCG
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }
            Blend Off
            ZWrite On
            ZTest LEqual
            Cull [_Cull]
            ColorMask RGBA

            CGPROGRAM
            #pragma target 3.0
            #pragma vertex vertShadow
            #pragma fragment fragShadow
            #pragma multi_compile_shadowcaster

            struct a2vShadow
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                float2 texcoord : TEXCOORD0;
            };

            struct v2fShadow
            {
                V2F_SHADOW_CASTER;
                float2 uv : TEXCOORD1;
            };

            v2fShadow vertShadow(a2vShadow v)
            {
                v2fShadow o;
                TRANSFER_SHADOW_CASTER_NORMALOFFSET(o)
                o.uv = TRANSFORM_TEX(v.texcoord, _MainTex);
                return o;
            }

            fixed4 fragShadow(v2fShadow i) : SV_Target
            {
                if (abs(_Surface - 1.0) < 0.1)
                {
                    clip(-1);
                }
                if (_Cutoff > 0.001)
                {
                    half a = tex2D(_MainTex, i.uv).a;
                    clip(a - _Cutoff);
                }
                SHADOW_CASTER_FRAGMENT(i)
            }
            ENDCG
        }
    }
    FallBack Off
}
