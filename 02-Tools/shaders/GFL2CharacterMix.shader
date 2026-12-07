Shader "SPT/GFL2/Character Mix 6000"
{
    Properties
    {
        _MainTex ("Color", 2D) = "white" {}
        _Surface ("Surface (0 skin, 1 hair, 2 eye, 3 iris, 4 ornament, 5 cloth, 6 stocking, 7 metal/gem)", Float) = 0
        _Cull ("Cull", Float) = 2
        _Cutoff ("Alpha Cutoff (0=off, >0=opaque cutout)", Float) = 0.0
        _IrisUv ("Iris UV bounds", Vector) = (0,0,1,1)
        _RMO ("Roughness / Metalness / AO", 2D) = "white" {}
        _HasRMO ("Use packed RMO", Float) = 0
        _BumpMap ("Normal Map", 2D) = "bump" {}
        _HasBump ("Use Normal Map", Float) = 0
        _BumpScale ("Normal Scale", Float) = 0.5
        _HairSpecTex ("Hair Specular Mask", 2D) = "black" {}
        _HasHairSpec ("Use Hair Specular Mask", Float) = 0
        _MatcapTex ("MatCap", 2D) = "black" {}
        _HasMatcap ("Use MatCap", Float) = 0
        _MatcapIntensity ("MatCap Intensity", Float) = 0.22
        _StockingMode ("Stocking Mode (0=Dark, 1=White/Light)", Float) = 0.0
        _StockingSkinColor ("Stocking Sheer Skin Target", Color) = (0.94, 0.75, 0.68, 1.0)
        _StockingCenterColor ("Stocking Center Color", Color) = (1.0, 0.8929, 0.8752, 1.0)
        _StockingFalloffColor ("Stocking Falloff Color", Color) = (0.4496, 0.4530, 0.5040, 1.0)
        _StockingFalloffPower ("Stocking Falloff Power", Float) = 2.02
        _StockingSheer ("Stocking Sheer Skin Transmission", Float) = 0.62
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
        sampler2D _MatcapTex;

        float _Surface;
        float _Cull;
        float _Cutoff;
        float4 _IrisUv;
        float _HasRMO;
        float _HasBump;
        float _BumpScale;
        float _HasHairSpec;
        float _HasMatcap;
        float _MatcapIntensity;
        float _StockingMode;
        float4 _StockingSkinColor;
        float4 _StockingCenterColor;
        float4 _StockingFalloffColor;
        float _StockingFalloffPower;
        float _StockingSheer;
        float _UseGIFlatten;

        static const half3 LUMA_W = half3(0.2126729, 0.7151522, 0.0721750);

        struct MixSurface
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

        MixSurface EvalMixSurface(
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

            MixSurface s;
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
            half3 specColor = half3(0.035, 0.035, 0.035);
            half smoothness = 0.14;
            half occlusion = lerp(0.66, 1.0, rmo.b);

            half ndv = saturate(dot(s.worldNormal, s.viewDir));
            half rim = pow(1.0 - ndv, 2.5);

            if (_Surface < 0.5) // Fair Peach Body Skin matching GFL2 Face
            {
                half skinBand = smoothstep(0.28, 0.78, baseLuma);
                color = lerp(color, color * half3(1.03, 0.96, 0.96), skinBand * 0.25);
                emission += color * half3(0.075, 0.038, 0.034) * rim;
                smoothness = saturate(1.0 - rmo.r) * 0.26;
                specColor = lerp(half3(0.030, 0.025, 0.025), color * 0.08, saturate(rmo.g));
                occlusion = lerp(0.86, 1.0, rmo.b);
            }
            else if (abs(_Surface - 6.0) < 0.25) // Stockings: Dark (Kuro) or White/Light Silk (Clukay Dress)
            {
                half centerFactor = pow(max(ndv, 1e-4), max(_StockingFalloffPower, 0.1));
                half3 stockingCurve = lerp(_StockingFalloffColor.rgb, _StockingCenterColor.rgb, centerFactor);

                if (_StockingMode < 0.5) // Dark / patterned stockings
                {
                    half sheerMask = smoothstep(0.042, 0.105, baseLuma);
                    half3 sheerSkinBounce = color * 1.40 + half3(0.148, 0.092, 0.076);
                    color = lerp(color, sheerSkinBounce, centerFactor * sheerMask * saturate(_StockingSheer));
                }
                else // White / ivory / light silk stockings (avoid >1.0 blowout and muddy dark edges)
                {
                    // Denser cuffs/lace (high roughness or very high pure-white luma) resist skin tinting
                    half knitOpacity = smoothstep(0.50, 0.78, rmo.r) * smoothstep(0.84, 0.96, baseLuma);
                    half sheerMask = 1.0 - knitOpacity * 0.72;
                    half3 sheerSkinTint = color * lerp(half3(1.0, 1.0, 1.0), _StockingSkinColor.rgb * 1.04, 0.62);
                    color = lerp(color, sheerSkinTint, centerFactor * sheerMask * saturate(_StockingSheer));
                }
                color *= stockingCurve;

                half matcapSheen = 0.0;
                if (_HasMatcap > 0.5)
                {
                    float2 mcUv = mul((float3x3)UNITY_MATRIX_V, (float3)s.worldNormal).xy * 0.48 + 0.5;
                    half3 mc = tex2D(_MatcapTex, mcUv).rgb;
                    matcapSheen = dot(mc, LUMA_W) * _MatcapIntensity;
                }
                half edgeSilk = pow(1.0 - ndv, 2.6);
                half3 rimTint = _StockingMode < 0.5 ? half3(0.46, 0.49, 0.58) : half3(0.60, 0.63, 0.72);
                half rimGain = _StockingMode < 0.5 ? 0.105 : 0.085;
                emission += rimTint * (edgeSilk * rimGain + matcapSheen * (0.38 + 0.62 * edgeSilk));

                smoothness = lerp(0.24, 0.58, saturate((1.0 - rmo.r) * 1.45));
                specColor = lerp(half3(0.075, 0.080, 0.100), color * 0.22, saturate(rmo.g));
                occlusion = lerp(0.78, 1.0, rmo.b);
            }
            else if (_Surface > 6.5) // Metallic / Jewelry / Pearl / Diamond
            {
                half metal = saturate(rmo.g);
                smoothness = lerp(0.42, 0.84, saturate(1.0 - rmo.r));
                specColor = lerp(half3(0.10, 0.11, 0.13), color * 0.78, metal);
                if (_HasMatcap > 0.5)
                {
                    float2 mcUv = mul((float3x3)UNITY_MATRIX_V, (float3)s.worldNormal).xy * 0.48 + 0.5;
                    half3 mc = tex2D(_MatcapTex, mcUv).rgb;
                    emission += color * mc * (_MatcapIntensity * (0.55 + 0.45 * metal));
                }
                occlusion = lerp(0.75, 1.0, rmo.b);
            }
            else // Cloth / Lace / Leather / Shoes
            {
                half metal = saturate(rmo.g);
                smoothness = saturate(1.0 - rmo.r) * lerp(0.46, 0.76, metal);
                specColor = lerp(half3(0.045, 0.048, 0.058), color * 0.55, metal);
                if (_HasMatcap > 0.5 && abs(_Surface - 5.0) < 0.1)
                {
                    float2 mcUv = mul((float3x3)UNITY_MATRIX_V, (float3)s.worldNormal).xy * 0.48 + 0.5;
                    half3 mc = tex2D(_MatcapTex, mcUv).rgb;
                    emission += color * mc * (_MatcapIntensity * 0.34) * (0.4 + 0.6 * rim);
                }
            }

            s.albedo = color;
            s.specular = specColor;
            s.smoothness = smoothness;
            s.occlusion = occlusion;
            s.extraEmission = emission;
            return s;
        }
        ENDCG

        // Pass 0: Deferred G-Buffer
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
                MixSurface s = EvalMixSurface(
                    i.uv,
                    i.worldNormal * signFace,
                    i.worldTangent,
                    i.worldBitangent,
                    i.worldPos,
                    i.viewDirOS);

                half isSkin = (_Surface < 0.5) ? 1.0 : 0.0;
                half isStocking = (abs(_Surface - 6.0) < 0.25) ? 1.0 : 0.0;
                half isMetal = (_Surface > 6.5) ? 1.0 : 0.0;

                half deferredShare = isSkin > 0.5     ? 0.14
                                   : isStocking > 0.5 ? (_StockingMode > 0.5 ? 0.28 : 0.30)
                                   : isMetal > 0.5    ? 0.52
                                   :                    0.40;

                half3 shLight = EvalFlattenedSH(s.worldNormal, max(_UseGIFlatten, isSkin * 0.85));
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
                half band = smoothstep(0.22, 0.72, smoothstep(-0.75, 0.75, ndotl));

                half3 skinRamp = lerp(half3(0.90, 0.77, 0.79), half3(1.00, 0.95, 0.93), band);
                half3 stockRamp = lerp(half3(0.80, 0.80, 0.87), half3(1.00, 0.99, 1.00), band);
                half3 clothRamp = lerp(half3(0.78, 0.80, 0.86), half3(0.99, 0.99, 1.00), band);

                half3 rampTint = isSkin > 0.5     ? skinRamp
                               : isStocking > 0.5 ? stockRamp
                               :                    clothRamp;

                half dayFloor = isSkin > 0.5 ? 0.52 : isStocking > 0.5 ? 0.44 : 0.34;
                half envFloor = Gfl2AnimeFloor(shLuma, dayFloor);
                half ambientScale = clamp(shLuma * 1.15 + envFloor, envFloor, 1.05);
                rampTint = Gfl2AnimeRamp(rampTint, shLuma, 0.18);

                half3 stylizedBase = s.albedo * rampTint * stylizedShare * s.occlusion * ambientScale;
                half3 emissiveColor = stylizedBase + s.extraEmission * ambientScale;

                #ifndef UNITY_HDR_ON
                    emissiveColor = exp2(-emissiveColor);
                #endif

                outEmission = half4(emissiveColor, 1.0);
            }
            ENDCG
        }

        // Pass 1: ForwardBase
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
                MixSurface s = EvalMixSurface(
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
                half isStocking = (abs(_Surface - 6.0) < 0.25) ? 1.0 : 0.0;
                half shadowMix = isSkin > 0.5 ? lerp(0.80, 1.0, atten) : lerp(0.64, 1.0, atten);
                half band = smoothstep(0.22, 0.72, smoothstep(-0.75, 0.75, ndotl * shadowMix));

                half3 ramp = isSkin > 0.5     ? lerp(half3(0.90, 0.77, 0.79), half3(1.00, 0.95, 0.93), band)
                           : isStocking > 0.5 ? lerp(half3(0.80, 0.80, 0.87), half3(1.00, 0.99, 1.00), band)
                           :                    lerp(half3(0.78, 0.80, 0.86), half3(0.99, 0.99, 1.00), band);

                half3 shLight = EvalFlattenedSH(s.worldNormal, max(_UseGIFlatten, isSkin * 0.85));
                half3 directLight = (half3)_LightColor0.rgb;
                half sceneLuma = max(dot(shLight, LUMA_W), dot(max(directLight, 0.0), LUMA_W) * 0.45);
                half dayFloor = isSkin > 0.5 ? 0.52 : isStocking > 0.5 ? 0.44 : 0.34;
                half envFloor = Gfl2AnimeFloor(sceneLuma, dayFloor);
                half envLuma = clamp(dot(shLight, LUMA_W) * 0.9 + dot(directLight, LUMA_W) * 0.35 + envFloor, envFloor, 1.08);
                ramp = Gfl2AnimeRamp(ramp, sceneLuma, 0.18);

                half specPow = lerp(18.0, 84.0, s.smoothness);
                half spec = pow(saturate(dot(s.worldNormal, h)), specPow);
                half specRamp = smoothstep(0.24, 0.66, spec) * saturate(ndotl * atten);
                half3 specContrib = s.specular * specRamp * directLight * (isSkin > 0.5 ? 0.06 : 0.22);

                return fixed4(s.albedo * ramp * s.occlusion * envLuma + specContrib + s.extraEmission * envLuma, 1.0);
            }
            ENDCG
        }

        // Pass 2: ForwardAdd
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
                MixSurface s = EvalMixSurface(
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

                half3 contrib = (s.albedo * ndotl * 0.45 + s.specular * spec * (isSkin > 0.5 ? 0.06 : 0.22)) * (half3)_LightColor0.rgb * atten;
                return fixed4(contrib, 1.0);
            }
            ENDCG
        }

        // Pass 3: ShadowCaster (with UV alpha clip when _Cutoff > 0)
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
