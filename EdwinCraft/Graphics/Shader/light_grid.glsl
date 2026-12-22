// Light of the sky and of placed lanterns in the open cells around the player, see LightGridTexture.cs. Farther away
// everything is lit by the sky, as if there were no caves.
const float LIGHT_GRID_SIZE = 128.0;
const float DARKEST = 0.1; // What is left of the daylight where the sky does not reach at all, by night as by day.
uniform vec4 uLightGrid;       // Lowest corner relative to the viewing camera, and how far the grid counts around the player.
uniform vec3 uLightGridCenter; // The player relative to the viewing camera.
uniform sampler3D uLightGridCells;

// Light of the sky (x) and of lanterns (y) at a point relative to the viewing camera, in [0, 1]. For a surface of a block
// the point has to be half a block out of it, in the cell the light comes through.
vec2 gridLight(vec3 at)
{
    vec3 away = abs(at - uLightGridCenter);
    float near = 1.0 - smoothstep(uLightGrid.w - 12.0, uLightGrid.w, max(away.x, max(away.y, away.z)));
    if (uLightGrid.w <= 0.0 || near <= 0.0) return vec2(1.0, 0.0);
    // Red is the sky, green the lanterns and alpha whether a cell is open: dividing by it leaves walls out of the blend.
    vec4 cells = textureLod(uLightGridCells, (at - uLightGrid.xyz) / LIGHT_GRID_SIZE, 0.0);
    return mix(vec2(1.0, 0.0), cells.a > 0.01 ? cells.rg / cells.a : vec2(0.0), near);
}

// The daylight that gets to a place, by the light of the sky there.
float daylightAt(float daylight, vec2 grid) { return mix(min(daylight, DARKEST), daylight, grid.x * grid.x); }

// The warm light of a lantern at a level in [0, 1]. Whichever is brighter wins, daylight or lantern light.
vec3 lanternLight(float level) { return level * level * vec3(1.0, 0.82, 0.55) * 1.1; }
