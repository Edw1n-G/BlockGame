using System.Runtime.InteropServices;
using System.Text;

namespace EdwinCraft.Terrain.NodeEditor;

/// <summary>
/// Talks to the FastNoise2 Node Editor through the bundled <c>NodeEditorIpc</c> native library
/// (FastNoise2 tools/NodeEditorIpc): a 64 KiB shared-memory block named <c>/FastNoise2NodeEditor</c>.
/// The editor publishes the selected node tree there whenever the user selects or edits a node, and
/// accepts import requests that add a tree to its node graph.
/// </summary>
public sealed class NodeEditorLink : IDisposable
{
    private const string NativeLib = "NodeEditorIpc";
    public const int SharedMemorySize = 64 * 1024;
    /// <summary>The editor selected or modified a node; the payload is its encoded tree.</summary>
    public const int SelectedNodeMessage = 1;
    /// <summary>Environment variable with the full path of the NodeEditor executable (else the library's own search).</summary>
    public const string EditorPathVariable = "FASTNOISE_NODE_EDITOR";

    private IntPtr _ipc;
    private readonly byte[] _buffer = new byte[SharedMemorySize];

    private NodeEditorLink(IntPtr ipc) => _ipc = ipc;

    /// <summary>Opens (or creates) the shared block; null when the native library is missing or setup fails.</summary>
    /// <param name="readPrevious">When true, the first poll returns a selection published before the link existed.</param>
    public static NodeEditorLink? TryCreate(bool readPrevious = false)
    {
        try
        {
            IntPtr ipc = fnEditorIpcSetup(readPrevious);
            return ipc == IntPtr.Zero ? null : new NodeEditorLink(ipc);
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { return null; }
    }

    /// <summary>Returns a newly selected node tree, or null when nothing new arrived.</summary>
    public string? Poll()
    {
        if (_ipc == IntPtr.Zero) return null;
        int type = fnEditorIpcPollMessage(_ipc, _buffer, _buffer.Length);
        if (type != SelectedNodeMessage) return null; // Import requests are for the editor.
        int end = Array.IndexOf(_buffer, (byte)0);
        return end > 0 ? Encoding.ASCII.GetString(_buffer, 0, end) : null;
    }

    /// <summary>Asks a running editor to add this encoded tree to its node graph.</summary>
    public bool SendImportRequest(string encodedNodeTree) =>
        _ipc != IntPtr.Zero && !string.IsNullOrEmpty(encodedNodeTree) && fnEditorIpcSendImportRequest(_ipc, encodedNodeTree);

    /// <summary>Publishes a selected tree like the editor does (used by tests).</summary>
    internal bool SendSelectedNode(string encodedNodeTree) =>
        _ipc != IntPtr.Zero && fnEditorIpcSendSelectedNode(_ipc, encodedNodeTree);

    /// <summary>
    /// Starts the NodeEditor with this tree loaded. The executable comes from <see cref="EditorPathVariable"/>,
    /// else the library looks next to itself and in ../bin. Returns false when it is not found.
    /// </summary>
    public static bool StartEditor(string? encodedNodeTree)
    {
        try
        {
            fnEditorIpcSetNodeEditorPath(Environment.GetEnvironmentVariable(EditorPathVariable) is { Length: > 0 } path ? path : null);
            return fnEditorIpcStartNodeEditor(encodedNodeTree, detached: false, childProcess: false);
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { return false; }
    }

    public void Dispose()
    {
        if (_ipc == IntPtr.Zero) return;
        fnEditorIpcRelease(_ipc);
        _ipc = IntPtr.Zero;
    }

    [DllImport(NativeLib)]
    private static extern IntPtr fnEditorIpcSetup([MarshalAs(UnmanagedType.I1)] bool readPrevious);

    [DllImport(NativeLib)]
    private static extern void fnEditorIpcRelease(IntPtr ipc);

    [DllImport(NativeLib)]
    [return: MarshalAs(UnmanagedType.I1)]
    private static extern bool fnEditorIpcSendSelectedNode(IntPtr ipc, [MarshalAs(UnmanagedType.LPStr)] string encodedNodeTree);

    [DllImport(NativeLib)]
    [return: MarshalAs(UnmanagedType.I1)]
    private static extern bool fnEditorIpcSendImportRequest(IntPtr ipc, [MarshalAs(UnmanagedType.LPStr)] string encodedNodeTree);

    [DllImport(NativeLib)]
    private static extern int fnEditorIpcPollMessage(IntPtr ipc, byte[] outBuffer, int bufferSize);

    [DllImport(NativeLib)]
    private static extern void fnEditorIpcSetNodeEditorPath([MarshalAs(UnmanagedType.LPStr)] string? path);

    [DllImport(NativeLib)]
    [return: MarshalAs(UnmanagedType.I1)]
    private static extern bool fnEditorIpcStartNodeEditor([MarshalAs(UnmanagedType.LPStr)] string? encodedNodeTree,
        [MarshalAs(UnmanagedType.I1)] bool detached, [MarshalAs(UnmanagedType.I1)] bool childProcess);
}
