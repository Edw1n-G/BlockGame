using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Terrain.Chunks;
using EdwinCraft.Core.Terrain.Generation.Noise;
using EdwinCraft.Graphics.UI;
using EdwinCraft.Input;
using EdwinCraft.Player;
using EdwinCraft.Terrain.NodeEditor;
using EdwinCraft.Core.Terrain.Selection;

namespace EdwinCraft.Systems;

/// <summary>
/// The live link to the FastNoise2 Node Editor, a development tool: created only when "Live-Link" was chosen in the start
/// menu (<see cref="GameSettings.NodeEditorLink"/>), so normal play has none of it. Polls the editor's shared memory,
/// swaps the terrain's node tree, regenerates the loaded area, and handles F6 (send tree), F7 (start editor) and
/// F8 (copy tree). The first swapped tree detaches the world's save so live terrain never mixes into it.
/// </summary>
public sealed class NodeEditorSession : IGameFeature
{
    public static int Order => 300;

    public static IGameSystem? Create(GameWorld game)
    {
        // A development tool: only when "Live-Link" was chosen in the start menu.
        return !game.Settings.NodeEditorLink ? null
            : new NodeEditorSession(game.Engine.NoiseCalculator, game.Settings, game.Engine.ChunkProvider, game.Chunks, game.Input, game.Host.SavePlayer);
    }

    public void FillHud(HudState hud)
    {
        hud.NodeEditorStatus = Status;
        hud.ShowingWorldGraph = ShowingWorldGraph;
    }

    /// <summary>Seconds between checks of the editor's shared memory.</summary>
    public const double PollSeconds = 0.5;

    private readonly NoiseCalculator _noise;
    private readonly GameSettings _settings;
    private readonly ChunkProvider _chunks;
    private readonly ChunkRequestor _requestor;
    private readonly InputManager _input;
    private readonly Action _saveBeforeDetach;
    private NodeEditorLink? _link;
    private bool _linkOpened;
    private double _sincePoll;
    private System.Diagnostics.Stopwatch? _reload;

    /// <summary>The live session, or null while the link is off; read by the pause menu and the debug overlay.</summary>
    public static NodeEditorSession? Active { get; private set; }

    /// <summary>The last node tree applied from the editor this session; null when none was applied.</summary>
    public static string? LiveTree { get; internal set; }

    /// <summary>Last link event for the debug overlay.</summary>
    public string Status { get; private set; } = "off";

    /// <summary>True while the terrain shows the world graph again after live trees (pause menu).</summary>
    public bool ShowingWorldGraph { get; private set; }

    /// <summary>True once a live tree replaced the terrain: from then on nothing of this session is saved.</summary>
    public bool LiveTreeApplied { get; private set; }

    /// <param name="saveBeforeDetach">Saves the player once, before the first live tree detaches the world's save.</param>
    public NodeEditorSession(NoiseCalculator noise, GameSettings settings, ChunkProvider chunks, ChunkRequestor requestor,
        InputManager input, Action saveBeforeDetach)
    {
        _noise = noise;
        _settings = settings;
        _chunks = chunks;
        _requestor = requestor;
        _input = input;
        _saveBeforeDetach = saveBeforeDetach;
        LiveTree = null;
        input.SetActionBindings(Actions.SendToNodeEditor, SendTree);
        input.SetActionBindings(Actions.StartNodeEditor, StartEditor);
        input.SetActionBindings(Actions.CopyNodeTree, CopyTree);
        Active = this;
    }

    /// <summary>
    /// Makes the live tree the world graph for the next start (pause menu). The current session keeps running unsaved;
    /// the next start opens the world of that graph, which is separate from the old one.
    /// </summary>
    public static bool KeepLiveTreeAsWorldGraph(GameSettings settings, string? settingsPath = null)
    {
        if (LiveTree is not { } tree || !NoiseCalculator.IsValidNodeTree(tree)) return false;
        settings.Worldtype = tree;
        // Written now as well as on exit, so a crash does not lose the kept tree.
        UserSettings.From(settings).TrySave(settingsPath ?? UserSettings.DefaultPath);
        Console.WriteLine("[NodeEditor] The live tree is now the world graph for the next start.");
        return true;
    }

    // Polling is a dev-tool timer, not world simulation, so it runs per frame rather than on the simulation tick.
    public void Update(float seconds)
    {
        Poll(seconds);
        ReportReload();
    }

    /// <summary>Applies a node tree selected in a running editor and regenerates the terrain.</summary>
    private void Poll(double seconds)
    {
        _sincePoll += seconds;
        if (_sincePoll < PollSeconds) return;
        _sincePoll = 0;
        if (OpenLink()?.Poll() is not { } tree) return;
        if (!_noise.TrySetNodeTree(tree))
        {
            Console.WriteLine("[NodeEditor] Ignored a node tree that did not decode.");
            Status = $"ignored invalid tree {DateTime.Now:HH:mm:ss}";
            return;
        }
        Console.WriteLine($"[NodeEditor] Applied node tree {tree}");
        LiveTree = tree;
        ShowingWorldGraph = false;
        Regenerate("applied tree");
    }

    /// <summary>
    /// Switches the terrain back to the world graph after live editing, for comparison (pause menu).
    /// The next tree from the editor replaces it again; saving stays off for the session.
    /// </summary>
    public void ShowWorldGraph()
    {
        if (LiveTree == null || ShowingWorldGraph || !_noise.TrySetNodeTree(_settings.Worldtype)) return;
        Console.WriteLine("[NodeEditor] Showing the world graph again.");
        ShowingWorldGraph = true;
        Regenerate("world graph");
    }

    /// <summary>Regenerates the loaded area after the node tree changed; the first change detaches the save.</summary>
    private void Regenerate(string what)
    {
        if (!LiveTreeApplied)
        {
            // The world's save belongs to its own graph: from now on nothing is loaded from or written to it.
            _saveBeforeDetach();
            LiveTreeApplied = true;
            _chunks.DetachStore();
            Console.WriteLine("[NodeEditor] Saving is off for this session so the live terrain does not mix into the saved world.");
        }
        Status = $"{what} {DateTime.Now:HH:mm:ss} (saving off)";
        _reload = System.Diagnostics.Stopwatch.StartNew();
        _requestor.Reload();
    }

    /// <summary>
    /// After a live tree, reports how long the reload took until every queue (selection, generation, meshing, upload)
    /// was empty: the editing latency for the loaded area.
    /// </summary>
    private void ReportReload()
    {
        if (_reload is not { } timer) return;
        var queues = _chunks.JobScheduler!.QueueDepths;
        if (_requestor.IsUpdating || queues.Generation > 0 || queues.Mesh > 0
            || !_chunks.PendingMeshRequests.IsEmpty || !_chunks.UploadQueue.IsEmpty) return;
        _reload = null;
        double seconds = timer.Elapsed.TotalSeconds;
        Console.WriteLine($"[NodeEditor] Terrain regenerated in {seconds:0.00} s");
        Status = $"{(ShowingWorldGraph ? "world graph" : "applied tree")} {DateTime.Now:HH:mm:ss}, ready in {seconds:0.0} s (saving off)";
    }

    /// <summary>Sets up the shared memory once; null (and a status) when the native library is missing.</summary>
    private NodeEditorLink? OpenLink()
    {
        if (_linkOpened) return _link;
        _linkOpened = true;
        _link = NodeEditorLink.TryCreate();
        Status = _link == null ? "NodeEditorIpc library missing" : "listening";
        if (_link == null) Console.WriteLine("[NodeEditor] Could not load the NodeEditorIpc library; the live link is off.");
        return _link;
    }

    /// <summary>F6: adds the terrain's current tree to a running editor's graph.</summary>
    private void SendTree()
    {
        bool sent = OpenLink()?.SendImportRequest(_noise.CurrentNodeTree) == true;
        Console.WriteLine(sent ? "[NodeEditor] Sent the terrain tree to the editor." : "[NodeEditor] Could not send the terrain tree.");
        Status = sent ? $"sent tree {DateTime.Now:HH:mm:ss}" : "could not send";
    }

    /// <summary>F8: copies the terrain's current encoded tree to the clipboard and the log, so a live-edited tree can be kept.</summary>
    private void CopyTree()
    {
        string tree = _noise.CurrentNodeTree;
        bool copied = _input.SetClipboardText(tree);
        Console.WriteLine($"[NodeEditor] Current node tree{(copied ? " (copied to the clipboard)" : "")}: {tree}");
        Status = copied ? $"copied tree {DateTime.Now:HH:mm:ss}" : "tree written to the log";
    }

    /// <summary>F7: starts the editor with the terrain's current tree.</summary>
    private void StartEditor()
    {
        OpenLink();
        bool started = NodeEditorLink.StartEditor(_noise.CurrentNodeTree);
        Console.WriteLine(started
            ? "[NodeEditor] Started the Node Editor."
            : $"[NodeEditor] NodeEditor executable not found: put it next to the game or set {NodeEditorLink.EditorPathVariable}.");
        Status = started ? $"started editor {DateTime.Now:HH:mm:ss}" : "editor executable not found";
    }

    public void Exit()
    {
        // The bindings would otherwise keep calling this closed session from the next world.
        _input.SetActionBindings(Actions.SendToNodeEditor, () => { });
        _input.SetActionBindings(Actions.StartNodeEditor, () => { });
        _input.SetActionBindings(Actions.CopyNodeTree, () => { });
        _link?.Dispose();
        _link = null;
        LiveTree = null;
        if (Active == this) Active = null;
    }
}
