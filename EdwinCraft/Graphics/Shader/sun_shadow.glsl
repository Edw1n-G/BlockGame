// Shadows of the sun, see SunShadows.cs. Without a card that can trace rays uSunShadow stays 0 and
// everything is as bright as the daylight.
uniform float uSunShadow;    // Share of the daylight that shade takes; 0 at night, in the rain and when switched off.
uniform vec3 uSunDirection;  // Towards the sun, unit length.
uniform vec3 uShadowCenter;  // The player relative to the viewing camera.
uniform vec3 uShadowOrigin;  // The viewing camera where the shapes are laid out.
uniform float uShadowRadius; // They fade out over the outer half.
uniform float uFarPlantShadows; // Horizontal distance from the player at which the shadows of tree meshes end.
const float LONGEST_SHADOW = 3000.0;

// What casts a shadow; must match SunShadows.cs.
const uint SHADOW_OF_MODELS = 8u, SHADOW_OF_WORLD = 1u | SHADOW_OF_MODELS, SHADOW_OF_CHARACTERS = 2u, SHADOW_OF_FAR_PLANTS = 4u;

#ifdef RAY_QUERY
#extension GL_EXT_ray_query : require
uniform accelerationStructureEXT uShadowCasters;

// Whether a leaf card, two triangles with the corners (0,0), (1,0), (1,1) and (0,0), (1,1), (0,1), has a leaf there. Not
// the picture of TreeTextures, only as loose and as round.
bool leafAt(int triangle, vec2 weights)
{
    vec2 uv = (triangle & 1) == 0 ? vec2(weights.x + weights.y, weights.y) : vec2(weights.x, weights.x + weights.y);
    vec2 cell = floor(uv * 8.0), away = uv - 0.5;
    return dot(away, away) < 0.2 && fract(sin(dot(cell, vec2(12.9898, 78.233)) + float(triangle >> 1)) * 43758.5453) > 0.35;
}

bool sunHidden(vec3 from, uint casters)
{
    rayQueryEXT ray;
    rayQueryInitializeEXT(ray, uShadowCasters, gl_RayFlagsTerminateOnFirstHitEXT, casters, uShadowOrigin + from, 0.0, uSunDirection, min(2.0 * uShadowRadius, LONGEST_SHADOW));
    while (rayQueryProceedEXT(ray))
        if (leafAt(rayQueryGetIntersectionPrimitiveIndexEXT(ray, false), rayQueryGetIntersectionBarycentricsEXT(ray, false)))
            rayQueryConfirmIntersectionEXT(ray);
    return rayQueryGetIntersectionTypeEXT(ray, true) != gl_RayQueryCommittedIntersectionNoneEXT;
}
#endif

// How much of the daylight reaches a point (relative to the viewing camera): 1 in the sun, less in the shade, and 1 again
// where the shadows end.
float sunAt(vec3 from, uint casters)
{
#ifdef RAY_QUERY
    float near = 1.0 - smoothstep(0.5, 1.0, distance(from, uShadowCenter) / max(uShadowRadius, 1.0));
    if (uSunShadow > 0.0 && near > 0.0 && sunHidden(from, casters)) return 1.0 - uSunShadow * near;
#endif
    return 1.0;
}

// What casts shadows on the ground at a point: far plants have a rough shape there only for where the tree meshes end.
uint groundCasters(vec3 at)
{
    uint casters = SHADOW_OF_WORLD | SHADOW_OF_CHARACTERS;
    return distance(at.xz, uShadowCenter.xz) > uFarPlantShadows ? casters | SHADOW_OF_FAR_PLANTS : casters;
}

// The same for a surface. What faces away from the sun is in the shade.
float sunOn(vec3 at, vec3 normal, uint casters)
{
    if (uSunShadow <= 0.0) return 1.0;
    float towards = dot(normal, uSunDirection);
    if (towards <= 0.0) return 1.0 - uSunShadow; // As dark as it gets: no ray has to look.
    float turned = 1.0 - uSunShadow * (1.0 - smoothstep(0.0, 0.12, towards));
    // A little off the surface, so it does not shade itself; more far away, where cells are larger and numbers less exact.
    return min(turned, sunAt(at + normal * (0.01 + 0.0005 * length(at)), casters));
}
