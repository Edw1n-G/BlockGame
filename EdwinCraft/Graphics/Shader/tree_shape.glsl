// Where a tree's vertices are, for tree.vert and tree_depth.vert. The first draws only what is exactly as deep as the second
// left it, so both must come to the same bits: everything that decides is computed here and marked invariant.
// Positions are relative to the batch origin; uOrigin is that origin minus the camera, so coordinates stay small. Wind bends
// each vertex by its sway weight (0 at the trunk base), leaves also flutter.
layout(location = 0) in vec3 aPosition;
layout(location = 2) in vec4 aColor;    // rgb colour, a = leaf flutter
layout(location = 3) in vec2 aUv;
layout(location = 4) in uvec4 aIds;     // texture layer, tree, branch, sway (0..65535)

uniform vec3 uOrigin;
uniform mat4 uViewRotation;
uniform mat4 uProjection;
uniform float uTime;
uniform float uWind;
uniform vec3 uFadeCenter;          // the player minus the camera: distances for the fade count from there
uniform float uFadeVertical;       // vertical distance counts this many times
uniform mat4 uModel;             // extra transform in batch space (falling trees); identity otherwise

invariant gl_Position;
invariant out vec3 fragUv;
invariant out float fragFadeDistance;

// Fills in the outputs above. Returns the vertex relative to the camera; still is where it is without wind.
vec3 placeVertex(out vec3 still)
{
    vec3 p = (uModel * vec4(aPosition, 1.0)).xyz;
    still = uOrigin + p;
    float sway = float(aIds.w) / 65535.0;
    float phase = (aPosition.x * 0.7 + aPosition.z * 0.9) * 0.11;
    float gust = 0.6 + 0.4 * sin(uTime * 0.31 + phase * 0.5);
    p.x += sin(uTime * 1.3 + phase) * 0.16 * sway * uWind * gust;
    p.z += cos(uTime * 0.97 + phase * 1.3) * 0.11 * sway * uWind * gust;
    p.y += aColor.a * sin(uTime * 5.3 + phase * 9.0 + aPosition.y * 2.1) * 0.035 * uWind;
    vec3 relative = uOrigin + p;
    gl_Position = uProjection * uViewRotation * vec4(relative, 1.0);
    fragUv = vec3(aUv, float(aIds.x));
    vec3 away = relative - uFadeCenter;
    fragFadeDistance = max(length(away.xz), abs(away.y) * uFadeVertical);
    return relative;
}
