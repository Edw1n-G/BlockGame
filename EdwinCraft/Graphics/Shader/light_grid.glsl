// Light of the sky and of placed lanterns around the player, see LightGridTexture.cs: four cubes, each with larger cells
// than the one before. The far ones know only the sky, and beyond the last everything is lit by it.
const float LIGHT_GRID_SIZE = 128.0;
const vec4 LIGHT_CELLS = vec4(1.0, 8.0, 16.0, 32.0); // Blocks per cell.
const float DARKEST = 0.1; // What is left of the daylight where the sky does not reach at all, by night as by day.
uniform float uGlow;       // The faint light everywhere in the deep world; 0 elsewhere.
uniform float uSky;        // How much light of the sky there can be at all: 1, and 0 in the deep world.
uniform vec4 uLightGrid[4];    // Lowest corner relative to the viewing camera, and how far the cube counts around the player.
uniform vec3 uLightGridCenter; // The player relative to the viewing camera.
uniform sampler3D uLightGridCells;
uniform sampler3D uFarSkyCells1;
uniform sampler3D uFarSkyCells2;
uniform sampler3D uFarSkyCells3;

// How much a cube counts at a distance from the player: it fades into the next one.
float lightCubeNear(int cube, float away)
{
    float reach = uLightGrid[cube].w;
    return reach <= 0.0 ? 0.0 : 1.0 - smoothstep(0.78 * reach, reach, away);
}

vec3 lightCubePlace(int cube, vec3 at) { return (at - uLightGrid[cube].xyz) / (LIGHT_GRID_SIZE * LIGHT_CELLS[cube]); }

// 240 stands for full light.
float farSky(sampler3D cells, int cube, vec3 at) { return min(textureLod(cells, lightCubePlace(cube, at), 0.0).r * 255.0 / 240.0, 1.0); }

// Light of the sky (x) and of lanterns (y) at a point relative to the viewing camera, in [0, 1]. For a surface of a block
// the point has to be half a block out of it, in the cell the light comes through.
vec2 gridLight(vec3 at)
{
    vec3 distances = abs(at - uLightGridCenter);
    float away = max(distances.x, max(distances.y, distances.z)), near = lightCubeNear(0, away);
    vec2 light = vec2(1.0, 0.0);
    if (near < 1.0)
    {
        float far1 = lightCubeNear(1, away), far2 = far1 < 1.0 ? lightCubeNear(2, away) : 0.0, far3 = far1 < 1.0 && far2 < 1.0 ? lightCubeNear(3, away) : 0.0;
        if (far3 > 0.0) light.x = mix(light.x, farSky(uFarSkyCells3, 3, at), far3);
        if (far2 > 0.0) light.x = mix(light.x, farSky(uFarSkyCells2, 2, at), far2);
        if (far1 > 0.0) light.x = mix(light.x, farSky(uFarSkyCells1, 1, at), far1);
    }
    if (near > 0.0)
    {
        // Red are the lanterns, green is the sky and blue whether a cell is open: dividing by it leaves walls out of the blend.
        vec3 cells = textureLod(uLightGridCells, lightCubePlace(0, at), 0.0).rgb;
        light = mix(light, cells.b > 0.01 ? min(cells.gr / cells.b * vec2(63.0 / 60.0, 31.0 / 30.0), 1.0) : vec2(0.0), near);
    }
    return light * vec2(uSky, 1.0);
}

// The daylight that gets to a place, by the light of the sky there.
float daylightAt(float daylight, vec2 grid) { return mix(max(min(daylight, DARKEST), uGlow), daylight, grid.x * grid.x); }

// The warm light of a lantern at a level in [0, 1]. Whichever is brighter wins, daylight or lantern light.
vec3 lanternLight(float level) { return level * level * vec3(1.0, 0.82, 0.55) * 1.1; }
