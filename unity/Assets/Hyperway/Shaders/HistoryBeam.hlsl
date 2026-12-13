#ifndef HYPERWAY_HISTORY_BEAM_INCLUDED
#define HYPERWAY_HISTORY_BEAM_INCLUDED

// All distances and positions are in metres along the three corridor axes.
float BeamTransmission(float distanceMetres)
{
    return exp(-.000060 * distanceMetres * distanceMetres / (5.5 * 5.5));
}

float BeamHash(float lane, float seed)
{
    float h = frac(lane * .1031 + seed * .0973);
    return frac(h * (h + 33.33) * (h + h));
}

TEXTURE2D(_HistorySceneLight);
SAMPLER(sampler_HistorySceneLight);
float3 _BeamLatticeOrigin, _BeamLatticePitch;
float4 _BeamEpochOffset; // Original X/Y/half-layer address and authored stage count.

// Address a real three-dimensional crossing on this run, using the same stagger
// and bounded, non-repeating timeline as ReferenceFiberLayout.EpochAt.
int BeamSource(float3 grid, float3 axis, float index)
{
    float layer = axis.z > .5 ? index : round(grid.z);
    float shift = frac(layer * .5);
    int site;
    if (axis.x > .5) { grid.x = shift + index * .5; site = frac(index * .5) > .25 ? 1 : 0; }
    else if (axis.y > .5) { grid.y = shift + index * .5; site = frac(index * .5) > .25 ? 2 : 0; }
    else site = abs(grid.x - shift - round(grid.x - shift)) > .25 ? 1 : 2;
    float age = site == 0 ? round(grid.x-shift) : site == 1 ? floor(layer*.5)+2 : round(grid.y-shift-.5)+2;
    age += site == 0 ? _BeamEpochOffset.x : site == 1 ? _BeamEpochOffset.z : _BeamEpochOffset.y;
    int count = (int)_BeamEpochOffset.w;
    return site * count + (int)clamp(age, 0, count - 1);
}

float3 SampleBeamSource(int slot, float2 uv)
{
    int count = max(1, (int)_BeamEpochOffset.w);
    float2 tile = float2(slot % count, slot / count);
    return SAMPLE_TEXTURE2D_LOD(_HistorySceneLight, sampler_HistorySceneLight,
        (tile + clamp(uv, .016, .984)) / float2(8,4), 0).rgb;
}

float3 SceneLightAlongBeam(float3 hit, float3 centre, float3 axis, float2 uv)
{
    if (_BeamLatticePitch.z <= 0) return 0;
    float3 grid = (centre - _BeamLatticeOrigin) / _BeamLatticePitch;
    float3 hitGrid = (hit - _BeamLatticeOrigin) / _BeamLatticePitch;
    float pos = axis.z > .5 ? hitGrid.z
              : 2 * (dot(hitGrid, axis) - frac(round(grid.z) * .5));
    float first = floor(pos), last = first + 1;
    int a = BeamSource(grid, axis, first), b = BeamSource(grid, axis, last);
    float blend = smoothstep(first, last, pos);
    return lerp(SampleBeamSource(max(a,0), uv), SampleBeamSource(max(b,0), uv), blend);
}


// Gaussian widths are in lane units; include the pixel footprint before filtering.
float BeamGlow(float distanceFromLine, float sigma, float footprint)
{
    float pixel = min(footprint, 1.0);
    float filtered = sqrt(sigma*sigma + pixel*pixel / 12.0);
    float x = distanceFromLine / filtered;
    float local = exp2(-.72135*x*x) * sigma / filtered;
    return lerp(local, 2.5066*sigma, smoothstep(.55, 1.1, footprint));
}

float3 HistoryBeam(float3 relativeEye, float3 ray, float3 runCentre, float3 halfSize,
                   float3 axis, float rayLimit, float transmission, out float3 sourceLight, out float veil)
{
    float3 u = axis.yzx, v = axis.zxy;
    float2 dir = float2(dot(ray, u), dot(ray, v));
    float2 origin = float2(dot(relativeEye, u), dot(relativeEye, v));
    float depth = dot(axis, float3(.46, 1.35, 2.35));
    float2 radius = float2(dot(halfSize, u), dot(halfSize, v)) - depth;
    float2 safeDir = lerp(-1.0, 1.0, step(0.0, dir)) * max(abs(dir), .00001);
    float2 t0 = (-radius - origin) / safeDir, t1 = (radius - origin) / safeDir;
    float2 nearT = min(t0, t1), farT = max(t0, t1);
    float entry = max(nearT.x, nearT.y), exit = min(farT.x, farT.y);
    float t = entry > 0 ? entry : exit;
    bool faceU = entry > 0 ? nearT.x > nearT.y : farT.x < farT.y;
    float3 across = faceU ? v : u;
    float visible = step(entry, exit) * step(0.0, t) * step(t, rayLimit);
    visible *= smoothstep(.018, .12, abs(faceU ? dir.x : dir.y));

    // The transverse run address and the absolute lane survive seams and streaming.
    float3 hit = runCentre + relativeEye + clamp(t, 0.0, rayLimit) * ray;
    float pitch = dot(axis, float3(1.12, .96, 1.22));
    float coord = dot(hit, across) / pitch;
    float lane = floor(coord + .5);
    float seed = dot(axis, float3(2.31, 4.17, 7.19))
               + round(dot(runCentre, u)) * .031 + round(dot(runCentre, v)) * .057;
    float id = BeamHash(lane, seed);
    float offset = (id - .5) * .41;
    float distanceFromLine = abs(coord - lane - offset);
    float footprint = fwidth(coord);
    // Closely spaced filaments travel along each broad ribbon. Lane addresses
    // are metric and shared by the opaque run and the transmitting intersection.
    float width = lerp(.032, .062, id);
    float mainLine = .18 * BeamGlow(distanceFromLine, width, footprint)
                   + .23 * BeamGlow(distanceFromLine, 2.4 * width, footprint);
    float fineCoord = 3.65 * coord + seed;
    float fineLane = floor(fineCoord + .5);
    float fineId = BeamHash(fineLane, seed + 13.2);
    float fineDistance = abs(fineCoord - fineLane - .32 * (fineId - .5));
    float fineWidth = lerp(.064, .115, fineId);
    float fineCore = BeamGlow(fineDistance, fineWidth, footprint * 3.65);
    float halo = BeamGlow(fineDistance, fineWidth * 2.15, footprint * 3.65);
    // Vary whole packets smoothly across a ribbon without interrupting a line along it.
    float packet = fineLane / 6.5;
    float packetLight = lerp(BeamHash(floor(packet), seed + 8.3), BeamHash(floor(packet) + 1.0, seed + 8.3),
                             smoothstep(0.0, 1.0, frac(packet)));
    float grouping = lerp(.24, 1.22, smoothstep(.18, .80, packetLight));
    float filaments = grouping * (.48 * fineCore + .52 * halo);
    veil = visible * (filaments * .31 + mainLine * .16);
    float transverse = dot(hit - runCentre, across) / dot(halfSize, across);
    float2 sampleUV = float2(.5 + .47 * transverse, .07 + .86 * BeamHash(lane, seed + 4.7));
    sourceLight = SceneLightAlongBeam(hit, runCentre, axis, sampleUV);
    float peak = max(sourceLight.r, max(sourceLight.g, sourceLight.b));
    // Compress the sampled radiance without introducing a replacement hue.
    float3 colour = sourceLight * ((.38 + .65 * sqrt(peak)) / (.19 + peak));
    float intensity = .044 + .080 * id + .38 * smoothstep(.78,.98,id);
    float fineLight = filaments * (.032 + .085 * fineId) * lerp(.10, 1.0, transmission);
    return visible * (mainLine * intensity + fineLight) * colour;
}

#endif
