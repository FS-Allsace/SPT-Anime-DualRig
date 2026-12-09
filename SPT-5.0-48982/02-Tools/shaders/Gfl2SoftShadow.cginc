#ifndef GFL2_SOFT_SHADOW_INCLUDED
#define GFL2_SOFT_SHADOW_INCLUDED

// Open dim, lit scenes while keeping the no-light floor.
half Gfl2AmbientFloor(half sceneLuma, half nightFloor, half dayFloor, out half fill)
{
    fill = pow(smoothstep(0.003, 0.030, sceneLuma), 0.60);
    return lerp(nightFloor, dayFloor, fill);
}

half3 Gfl2SoftenRamp(half3 ramp, half fill, half dayMix, half strength)
{
    return lerp(ramp, half3(1.0, 1.0, 1.0), strength * fill * (1.0 - dayMix));
}

// A missing ambient probe and a dark raid can both yield zero SH.
// Keep most of the authored color in either case and let lighting add contrast.
half Gfl2AnimeFloor(half luma, half normalFloor)
{
    return normalFloor * lerp(0.82, 1.0, smoothstep(0.0, 0.075, luma));
}

half3 Gfl2AnimeRamp(half3 ramp, half luma, half strength)
{
    return lerp(ramp, half3(1.0, 1.0, 1.0), strength * (1.0 - smoothstep(0.0, 0.12, luma)));
}

#endif
