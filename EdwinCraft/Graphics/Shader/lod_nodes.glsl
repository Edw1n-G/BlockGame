// Finds a chunk in the node array by the cells of the LodGrid. Include after the node buffer (nodes[]), the cell buffer
// (cells[], an entry + 1 or 0) and uWrapPeriod.
uniform ivec4 uLevels[9]; // first cell, size x, y, z

const uint OCCUPIED = 1u << 31, KEY = OCCUPIED | 0xFFFFFu;

// GLSL leaves % undefined for negative operands, so it only ever sees non-negative ones.
int floorMod(int value, int size) { return value >= 0 ? value % size : size - 1 - (-1 - value) % size; }

// Canonical coordinate, as in WorldWrap.Chunk.
ivec3 canonical(ivec3 coord, int level)
{
    if (uWrapPeriod > 0.0)
    {
        int period = int(uWrapPeriod) >> (4 + level), halfPeriod = period >> 1;
        coord.x = floorMod(coord.x + halfPeriod, period) - halfPeriod;
        coord.z = floorMod(coord.z + halfPeriod, period) - halfPeriod;
    }
    return coord;
}

uint packXZ(ivec3 coord) { return (uint(coord.x) & 0xFFFFu) | (uint(coord.z) << 16); }
uint packYL(ivec3 coord, int level) { return (uint(level) << 16) | (uint(coord.y) & 0xFFFFu); }

// Entry of a canonical coordinate, or -1 when that node is not resident.
int find(ivec3 coord, int level)
{
    ivec4 grid = uLevels[level];
    int index = int(cells[grid.x + (floorMod(coord.x, grid.y) * grid.z + floorMod(coord.y, grid.z)) * grid.w + floorMod(coord.z, grid.w)]) - 1;
    return index >= 0 && nodes[index].keyXZ == packXZ(coord) && (nodes[index].keyYL & KEY) == (OCCUPIED | packYL(coord, level)) ? index : -1;
}
