using Silk.NET.OpenGL;

namespace EdwinCraft.Graphics.Chunks;

/// <summary>Driver memory hints for idle buffer retention; queried only on the graphics thread.</summary>
internal sealed class GlGpuMemory
{
    private readonly GL _gl;
    private readonly bool _nvx, _ati;

    public GlGpuMemory(GL gl)
    {
        _gl = gl;
        int count = gl.GetInteger(GetPName.NumExtensions);
        for (uint i = 0; i < count; i++)
        {
            string extension = gl.GetStringS(StringName.Extensions, i);
            _nvx |= extension == "GL_NVX_gpu_memory_info";
            _ati |= extension == "GL_ATI_meminfo";
        }
    }

    public unsafe ulong? AvailableBytes()
    {
        int free;
        if (_nvx)
            free = _gl.GetInteger((GetPName)0x9049); // CURRENT_AVAILABLE_VIDMEM_NVX, KiB.
        else if (_ati)
        {
            int* values = stackalloc int[4];
            _gl.GetInteger((GetPName)0x87FB, values); // VBO_FREE_MEMORY_ATI; exclude auxiliary memory.
            free = values[0];
        }
        else return null;
        return free < 0 ? null : (ulong)free * 1024;
    }
}
