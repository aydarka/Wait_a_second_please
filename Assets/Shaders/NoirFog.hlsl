#ifndef NOIR_FOG_INCLUDED
#define NOIR_FOG_INCLUDED

// How the city fades into the black fog. One global switch for every street shader, set by NoirFogStyle:
//   0 hatching    - paper thins into diagonal screen lines (two tones only, the default)
//   1 smooth grey - paper greys out like ordinary fog
//   2 grey steps per object - each building is one flat tone: white, light grey, dark grey or black
//   3 grey steps per pixel  - the same tones, but a long facade steps through them along its length
//   4 halftone dots - paper breaks into a rotated dot screen, like old comic print
// Returns the share of paper left (0..1); the caller blends ink to paper by it.
float _NoirFogStyle;

// Hatching and dots leave pure paper or ink; the grey styles return in-between tones.
bool NoirFogIsPattern()
{
    int style = (int)round(_NoirFogStyle);
    return style == 0 || style == 4;
}

// Visibility through the fog, stretched so the first metres stay solid and the faintest part is dropped.
half NoirVisibility(float fogFactor)
{
    return saturate((ComputeFogIntensity(fogFactor) - 0.08) / 0.84);
}

// Flat tones in linear space: 0.40 and 0.10 read as about 66 % and 35 % grey on screen.
half NoirGreySteps(half visibility)
{
    return visibility >= 0.75 ? 1.0 : visibility >= 0.45 ? 0.40 : visibility >= 0.18 ? 0.10 : 0.0;
}

half NoirFog(float2 pixel, float fogFactor, float objectFogFactor, float hatchPixels)
{
    int style = (int)round(_NoirFogStyle);
    if (style == 2) return NoirGreySteps(NoirVisibility(objectFogFactor));

    half visibility = NoirVisibility(fogFactor);
    if (style == 1) return visibility;
    if (style == 3) return NoirGreySteps(visibility);

    float period = hatchPixels * max(_ScreenParams.y, 1.0) / 1080.0;
    if (style == 4)
    {
        // A 45-degree dot screen: paper dots grow with visibility and merge into paper with ink holes,
        // with no jump in the pattern at half coverage.
        float2 cell = float2(pixel.x + pixel.y, pixel.x - pixel.y) * (0.70710678 / period);
        float screen = 0.5 + 0.25 * (cos(6.2831853 * cell.x) + cos(6.2831853 * cell.y));
        return step(screen, visibility);
    }
    return step(frac((pixel.x + pixel.y) / period), visibility);
}

#endif
