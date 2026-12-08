using System.IO.MemoryMappedFiles;
using System.Runtime.Versioning;
using System.Text;

namespace EdwinCraft.Core.Terrain.Generation.Noise;

/// <summary>
/// Reads node trees that the FastNoise2 Node Editor publishes over its shared-memory IPC
/// (tools/NodeEditorIpc in the FastNoise2 repository): a 64 KiB block named
/// <c>/FastNoise2NodeEditor</c> whose byte 0 is a message counter, byte 1 the message type
/// and bytes 2.. a NUL-terminated encoded node tree. The editor writes it whenever the user
/// selects or edits a node. This is a read-only C# port of <c>fnEditorIpcPollMessage</c>, so
/// no extra native library is needed.
/// </summary>
public sealed class NodeEditorLink : IDisposable
{
    public const string SharedMemoryName = "/FastNoise2NodeEditor";
    public const int SharedMemorySize = 64 * 1024;
    /// <summary>The editor selected or modified a node; the payload is its encoded tree.</summary>
    public const byte SelectedNodeMessage = 1;

    private readonly Func<byte[]?> _read;
    private readonly IDisposable? _owned;
    private int? _lastCounter;

    /// <param name="read">Returns the current shared block, or null while the editor is not running.</param>
    /// <param name="readPrevious">When false, a message already present at creation is skipped (like the native setup).</param>
    public NodeEditorLink(Func<byte[]?> read, bool readPrevious = false, IDisposable? owned = null)
    {
        _read = read;
        _owned = owned;
        if (!readPrevious && read() is { Length: >= 2 } current) _lastCounter = current[0];
    }

    /// <summary>Opens the platform's shared block (Linux /dev/shm, Windows named mapping); null elsewhere.</summary>
    public static NodeEditorLink? TryCreate(bool readPrevious = false)
    {
        if (OperatingSystem.IsLinux())
        {
            string path = "/dev/shm" + SharedMemoryName;
            return new NodeEditorLink(() => ReadFile(path), readPrevious);
        }
        if (OperatingSystem.IsWindows())
        {
            var mapping = new WindowsMapping();
            return new NodeEditorLink(mapping.Read, readPrevious, mapping);
        }
        return null;
    }

    /// <summary>Returns a newly published node tree, or null when nothing new arrived.</summary>
    public string? Poll()
    {
        byte[]? block;
        try { block = _read(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
        if (block is not { Length: >= 3 }) return null;
        if (_lastCounter == block[0]) return null;
        _lastCounter = block[0];
        if (block[1] != SelectedNodeMessage) return null;
        int end = Array.IndexOf(block, (byte)0, 2);
        if (end < 0) end = block.Length;
        if (end == 2) return null;
        return Encoding.ASCII.GetString(block, 2, end - 2);
    }

    public void Dispose() => _owned?.Dispose();

    private static byte[]? ReadFile(string path)
    {
        if (!File.Exists(path)) return null;
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        var buffer = new byte[SharedMemorySize];
        int read = stream.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
        return read == buffer.Length ? buffer : buffer[..read];
    }

    [SupportedOSPlatform("windows")]
    private sealed class WindowsMapping : IDisposable
    {
        private MemoryMappedFile? _file;
        private MemoryMappedViewAccessor? _view;

        public byte[]? Read()
        {
            if (_view == null)
            {
                try
                {
                    _file = MemoryMappedFile.OpenExisting(SharedMemoryName, MemoryMappedFileRights.Read);
                    _view = _file.CreateViewAccessor(0, SharedMemorySize, MemoryMappedFileAccess.Read);
                }
                catch (FileNotFoundException) { _file?.Dispose(); _file = null; return null; }
            }
            var buffer = new byte[SharedMemorySize];
            _view.ReadArray(0, buffer, 0, buffer.Length);
            return buffer;
        }

        public void Dispose() { _view?.Dispose(); _file?.Dispose(); }
    }
}
