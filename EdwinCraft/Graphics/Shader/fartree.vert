#version 460 core

// Distant trees and bushes: one upright picture per plant (FarPlantRenderer). The records are FarPlant, 8 bytes each;
// the draw's base instance points at a tile's first record, and each record names its tile.
layout(std430, binding = 0) readonly buffer Plants { uvec2 plants[]; };
layout(std430, binding = 1) readonly buffer Tiles { vec4 tiles[]; }; // xyz: tile origin in blocks

uniform mat4 uViewRotation;
uniform mat4 uProjection;
uniform vec4 uExtents[256];  // per picture, as shares of the plant's height: half width, bottom, top
uniform vec3 uPlayer;
uniform float uPeriod;       // blocks around the world, 0 when it does not wrap
uniform vec3 uCenter;        // the player minus the camera (they differ for the debug and third-person cameras)
uniform float uNearEnd;      // the full tree meshes end here ...
uniform float uNearVertical; // ... and vertical distance counts this many times
uniform float uFarEnd;
uniform float uDepthPull;    // share of the distance a plant's depth moves towards the camera

out vec3 fragUv;
flat out float fragNear;
flat out float fragFar;
out float fragHorizontalDistance;
flat out float fragSun;

#include "sun_shadow.glsl"

const vec2 corners[4] = vec2[4](vec2(0, 0), vec2(1, 0), vec2(1, 1), vec2(0, 1));

// Whether a ball relative to the camera is beside, above or below the picture.
bool outside(vec3 middle, float radius)
{
    vec3 seen = mat3(uViewRotation) * middle;
    vec2 scale = vec2(uProjection[0][0], uProjection[1][1]);
    return any(greaterThan(scale * abs(seen.xy) + seen.z, radius * sqrt(scale * scale + 1.0)));
}

void leaveOut()
{
    gl_Position = vec4(0.0, 0.0, 0.0, -1.0); // Outside the clip volume.
    fragUv = vec3(0.0);
    fragHorizontalDistance = 0.0;
    fragSun = 1.0;
}

void main()
{
    uvec2 plant = plants[gl_InstanceIndex];
    vec3 cell = vec3(plant.x & 255u, (plant.x >> 8) & 255u, (plant.x >> 16) & 255u);
    uint picture = plant.x >> 24;
    float height = float(plant.y & 65535u) / 256.0;
    // From the player to the plant's nearest copy, then from the camera.
    vec3 away = (tiles[plant.y >> 16].xyz + cell - uPlayer) + vec3(0.5, 1.0, 0.5);
    if (uPeriod > 0.0) away.xz -= uPeriod * floor(away.xz / uPeriod + 0.5);
    vec3 base = away + uCenter;
    float near = max(length(away.xz), abs(away.y) * uNearVertical);
    fragNear = smoothstep(uNearEnd - 40.0, uNearEnd, near);
    fragFar = smoothstep(uFarEnd * 0.94, uFarEnd, length(away));
    if (fragNear <= 0.0 || fragFar >= 1.0)
    {
        leaveOut();
        return;
    }

    // Turned to the camera around the vertical axis and tilted towards it. Seen from above or below, a plant is
    // foreshortened, but never thinner than its crown.
    vec3 extents = uExtents[picture].xyz * height;
    vec3 forward = normalize(base + vec3(0.0, height * 0.5, 0.0));
    vec3 right = normalize(vec3(-forward.z, 0.0, forward.x) + vec3(1e-6, 0.0, 0.0));
    vec3 up = cross(right, forward);
    float slope = abs(forward.y), upright = sqrt(1.0 - slope * slope);
    float low = extents.y * upright - extents.x * slope * 0.5, high = extents.z * upright + extents.x * slope * 0.5;
    // Tiles are far wider than the view close by, and the ray below is what a plant costs most.
    if (outside(base + up * (low + high) * 0.5, length(vec2(extents.x, (high - low) * 0.5))))
    {
        leaveOut();
        return;
    }
    vec2 corner = corners[gl_VertexID];
    vec3 p = base + right * (corner.x * 2.0 - 1.0) * extents.x + up * mix(low, high, corner.y);

    gl_Position = uProjection * uViewRotation * vec4(p, 1.0);
    // A plant stands on the real ground, but far terrain is coarser and may cover it by up to a cell. Its depth is
    // taken from a point nearer to the camera, so that ground does not swallow it.
    vec4 pulled = uProjection * uViewRotation * vec4(p * (1.0 - uDepthPull), 1.0);
    gl_Position.z = pulled.z / pulled.w * gl_Position.w;
    fragUv = vec3(corner.x, 1.0 - corner.y, float(picture)); // the pictures' first row is their top
    fragHorizontalDistance = length(p.xz);
    // One ray from the tip for the whole plant: both triangles start with the first corner, and only that one passes its on.
    fragSun = gl_VertexID == 0 ? sunAt(base + vec3(0.0, height, 0.0), SHADOW_OF_WORLD) : 1.0;
}
