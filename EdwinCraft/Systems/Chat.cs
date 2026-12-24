using EdwinCraft.Graphics.UI;
using EdwinCraft.Input;
using EdwinCraft.Networking;
using Silk.NET.Input;
using static EdwinCraft.Core.Content.UiText;

namespace EdwinCraft.Systems;

/// <summary>
/// The chat on a server: the lines that arrived, who came and went, and the line being typed. While it is open the keyboard
/// belongs to it, so writing a word does not walk or open the map. <see cref="Graphics.UI.Hud.ChatView"/> draws it.
/// </summary>
public sealed class Chat : IGameFeature
{
    public static int Order => 30;

    public static IGameSystem? Create(GameWorld game)
    {
        if (game.Multiplayer is not { } server) return null;
        var chat = new Chat(game.Input, server.SendChat);
        chat.Done += game.Host.Resume;
        server.ChatReceived += chat.OnLine;
        server.PlayersChanged += chat.OnPlayers;
        return chat;
    }

    public void CloseMenu() => Close();

    public void FillHud(HudState hud) => hud.Chat = this;

    /// <summary>Lines kept to look back at.</summary>
    public const int MaxLines = 100;

    /// <param name="Name">Who said it; null for a note about the server.</param>
    public sealed class Line(string? name, string text)
    {
        public string? Name { get; } = name;
        public string Text { get; } = text;
        /// <summary>Seconds since it arrived.</summary>
        public float Age { get; internal set; }
    }

    private readonly InputManager _input;
    private readonly Func<string, bool> _send;
    private readonly List<Line> _lines = new();
    private IReadOnlyList<(int PlayerId, string Name)>? _players;
    private bool _submit;

    /// <param name="send">Sends a line to the server; false once the connection ended.</param>
    public Chat(InputManager input, Func<string, bool> send)
    {
        _input = input;
        _send = send;
    }

    /// <summary>Oldest first.</summary>
    public IReadOnlyList<Line> Lines => _lines;

    public bool IsOpen { get; private set; }

    /// <summary>The line being typed; the text field writes it.</summary>
    public string Draft { get; set; } = "";

    /// <summary>Raised when the player is done with the chat (sent a line or gave up); the game then closes it.</summary>
    public event Action? Done;

    public void Open()
    {
        IsOpen = true;
        _submit = false;
        Draft = "";
        _input.RawInput = OnInput;
    }

    public void Close()
    {
        if (!IsOpen) return;
        IsOpen = false;
        _input.RawInput = null;
    }

    private void OnInput(InputButton button)
    {
        if (button == Key.Escape) Done?.Invoke();
        // The letters typed just before may still be on their way to the text field: send after it was drawn.
        else if (button == Key.Enter || button == Key.KeypadEnter) _submit = true;
    }

    /// <summary>Call after the text field took this frame's letters.</summary>
    public void AfterTyping()
    {
        if (!_submit) return;
        _submit = false;
        string text = Draft.Trim();
        if (text.Length > Protocol.MaxChatLength) text = text[..Protocol.MaxChatLength];
        if (text.Length > 0 && !_send(text)) Add(null, T("chat.not_connected"));
        Done?.Invoke();
    }

    public void OnLine(ChatLinePacket line) => Add(line.Name.Length == 0 ? null : line.Name, line.Text);

    public void OnPlayers(PlayerListPacket list)
    {
        if (_players is { } before)
        {
            foreach (var (id, name) in before)
                if (list.Players.All(p => p.PlayerId != id)) Add(null, T("chat.left", name));
            foreach (var (id, name) in list.Players)
                if (before.All(p => p.PlayerId != id)) Add(null, T("chat.joined", name));
        }
        else Add(null, T("chat.here", string.Join(", ", list.Players.Select(p => p.Name))));
        _players = list.Players;
    }

    private void Add(string? name, string text)
    {
        _lines.Add(new Line(name, text));
        if (_lines.Count > MaxLines) _lines.RemoveAt(0);
    }

    public void Update(float seconds)
    {
        foreach (var line in _lines) line.Age += seconds;
    }

    public void Exit() => Close();
}
