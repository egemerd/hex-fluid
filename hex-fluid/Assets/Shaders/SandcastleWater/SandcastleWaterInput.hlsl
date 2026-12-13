// SandcastleWater - every property the shader reads, in one place.
// UnityPerMaterial keeps the material SRP Batcher compatible. The values marked
// "set by WaterBody" are per renderer and come in through a MaterialPropertyBlock.
#ifndef SANDCASTLE_WATER_INPUT_INCLUDED
#define SANDCASTLE_WATER_INPUT_INCLUDED

CBUFFER_START(UnityPerMaterial)
    // 1. Depth colour
    half4  _ShallowColor;
    half4  _DeepColor;
    half4  _WaterTint;
    float  _Absorption;
    float  _DepthCap;

    // Basin: the water sits inside the hex walls
    float  _WallInset;       // gap between the water and a wall, in hex sizes
    float  _EdgeSoftness;    // fade of the water's edge, in hex sizes
    float  _EdgeDarken;      // the water gets a little darker / deeper-looking against a wall

    // 2a. Surface simulation (WaterSurfaceSim): waves that run into the walls and bounce back
    float  _SimHeightScale;
    float  _SimNormalStrength;
    float  _SimCrestShade;   // crests lighter, troughs darker
    float  _SlopeShade;      // slopes facing the light lighter, the far sides darker
    half4  _CrestColor;      // glow on steep / raised water (splashes, rings)
    float  _CrestGlow;

    // 2b. Gerstner swell (board space). Per wave: xy = direction, z = amplitude weight, w = wavelength weight
    float  _WaveAmplitude;
    float  _WaveLength;
    float  _WaveSpeed;
    float  _WaveSteepness;
    float4 _WaveA;
    float4 _WaveB;
    float4 _WaveC;
    float  _WallWaveDamp;

    // 3. Detail ripples
    float  _NormalStrength;
    float  _DetailScale;
    float  _DetailSpeed;
    float  _FlowCycle;

    // Flow / debi
    float  _FlowRate;
    float4 _FlowDirection;
    float  _FlowDirectionBias;

    // 5. Reflection / light
    half4  _SkyColor;
    float  _ReflectionStrength;
    float  _FresnelPower;
    float  _Gloss;
    float  _SpecStrength;
    float4 _LightDir;

    // 6. Refraction
    float  _Refraction;

    // 7. Glints
    half4  _GlintColor;
    float  _GlintIntensity;
    float  _GlintScale;
    float  _GlintThreshold;
    float  _GlintSpeed;

    // Flood reveal
    float  _FrontSoftness;
    float  _FrontWobble;
    float  _FilmFade;
    float  _SurgeHeight;
    float  _FillDrop;

    // Set by WaterBody
    float4 _FloodRect;     // xy = board-space min corner, zw = 1 / size
    float4 _HexRect;       // xy = (qMin, rMin) of _HexData, zw = its width / height in hexes
    float  _HexSize;       // hex radius (centre to corner), board units
    float4 _SimRect;       // _SimMap: xy = board-space min corner, zw = 1 / size
    float4 _SimTexel;      // xy = 1 / resolution, z = cell size (board units)
    float4 _FloodMap_ST;
    float4 _HexData_ST;
    float4 _SimMap_ST;
CBUFFER_END

// Set by WaterBody:
//   _FloodMap: R = arrival (tiles), G = signed distance to dry ground, BA = current (board XZ)
//   _HexData : one texel per hex (q - qMin, r - rMin), point-loaded:
//              R = _EdgeMask: bit d set = edge d is a wall for good (barricade / map wall /
//                  neighbour never gets water / off the board). Directions as in HexCoord.
//              G = debi (flow rate) of the tile: sources 1, halves on a split, adds on a merge
//              B = the step the water reaches the tile (sources -1, dry tiles 1e4)
//              A = 1 if the tile gets water at all
//   _SimMap  : surface height from WaterSurfaceSim, board units, updated every frame
TEXTURE2D(_FloodMap);
SAMPLER(sampler_FloodMap);
TEXTURE2D(_HexData);
TEXTURE2D(_SimMap);
SAMPLER(sampler_SimMap);

// Shared playback clock, set by WaterSimulation (in tiles).
float _HexWaterTime;

#endif
