using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Terrain.Planet;
using EdwinCraft.Networking;
using EdwinCraft.Systems;
using Egui;
using EdwinCraft.Graphics.UI.Pages;
using static EdwinCraft.Core.Content.UiText;

namespace EdwinCraft.Graphics.UI.MainMenu;

/// <summary>
/// Joins a server by address. Owns the connection until the game takes it over. After a game lost its
/// connection it says so and joins again by itself where that makes sense (<see cref="Rejoin"/>).
/// </summary>
/// <param name="play">Starts the game on the joined server.</param>
internal sealed class JoinPage(GameSettings settings, Action<PendingJoin> play) : IUiPage, IDisposable
{
    // Joining a server: the typed address and name, the connection while it is being made, and the last failure.
    private string _serverText = settings.ServerAddress ?? $"127.0.0.1:{NetworkOptions.DefaultPort}";
    private string _playerName = settings.PlayerName ?? "Spieler";
    private NetworkClient? _joining;
    // Not disposed with the page: a connection that goes on in the game still holds it.
    private ClientIdentity? _identity;
    private string? _joinMessage;
    private Rejoin? _rejoin;
    // The file of the server's planet, when it was here already.
    private byte[]? _knownPlanet;

    private static double Now => System.Diagnostics.Stopwatch.GetTimestamp() / (double)System.Diagnostics.Stopwatch.Frequency;

    /// <summary>Says why the last game lost its connection and starts trying again; call once when the menu opens.</summary>
    public void TakeLost(LostConnection lost)
    {
        _serverText = lost.Server;
        _joinMessage = T(lost.Goodbye switch
        {
            GoodbyeReason.SentAway => "menu.join.sent_away",
            GoodbyeReason.JoinedElsewhere => "menu.join.joined_elsewhere",
            GoodbyeReason.Stopping => "menu.join.stopped",
            _ => "menu.join.lost",
        });
        if (lost.MayRejoin) _rejoin = new Rejoin(Now);
    }

    /// <summary>Drives a connection being made; call every update.</summary>
    public void Update()
    {
        if (_rejoin is { } rejoin && _joining == null)
        {
            if (rejoin.GivenUp(Now)) _rejoin = null;
            else if (rejoin.Due(Now))
            {
                string? message = _joinMessage;
                Join();
                if (_joining == null) _rejoin = null; // The address or the key does not work at all; the message says why.
                else _joinMessage = message;
            }
        }
        if (_joining is not { } client) return;
        client.Update();
        switch (client.State)
        {
            case ClientState.Synchronizing or ClientState.Playing:
                // Welcomed: generate the server's world and hand the connection to the game.
                var world = client.Welcome!.World;
                _joining = null;
                PlanetAtlas? planet = null;
                if (world.Planet is { } offer && (planet = ReadPlanet(client, offer)) == null)
                {
                    _joinMessage = T("menu.join.planet_unknown");
                    _rejoin = null;
                    client.Dispose();
                    break;
                }
                var restore = settings.Clone();
                PendingJoin.ApplyWorld(settings, world, _serverText.Trim());
                play(new PendingJoin(client, _serverText.Trim(), restore, planet));
                break;
            case ClientState.Failed or ClientState.Disconnected:
                // While trying again the reason of the loss stays; a server that says no is an answer.
                if (_rejoin != null && client.Rejection == null) _rejoin.Failed(Now);
                else
                {
                    _joinMessage = Explain(client);
                    _rejoin = null;
                }
                client.Dispose();
                _joining = null;
                break;
        }
    }

    // The planet that just came, or the one from an earlier visit; null when this game cannot read it.
    private PlanetAtlas? ReadPlanet(NetworkClient client, PlanetOffer offer)
    {
        string server = _serverText.Trim();
        if (client.Planet is { } fetched) PendingJoin.Planets.Keep(server, offer, fetched);
        if ((client.Planet ?? _knownPlanet) is not { } file) return null;
        _knownPlanet = null;
        try { return PlanetFile.Read(new MemoryStream(file), client.Welcome!.World.Seed, PlanetBuilder.DefaultSize, PlanetBuilder.DefaultPeriod); }
        catch (Exception e) when (e is InvalidDataException or IOException) { return null; }
    }

    // The rejections a player can do something about get their own text.
    private string Explain(NetworkClient client) => client.Rejection switch
    {
        RejectReason.NameTaken => T("menu.join.name_taken", _playerName.Trim()),
        RejectReason.InvalidName => T("menu.join.name_invalid"),
        RejectReason.NotInvited => T("menu.join.not_invited"),
        RejectReason.ServerFull => T("menu.join.full"),
        RejectReason.ModMismatch => ExplainMods(ModDifference.FromDetail(client.RejectionDetail)),
        RejectReason.ProtocolMismatch or RejectReason.ContentMismatch => T("menu.join.other_version", client.FailureReason ?? "?"),
        _ => T("menu.join.failed", client.FailureReason ?? "?"),
    };

    private static string ExplainMods(ModDifference mods) => string.Join('\n', new[]
    {
        T("menu.join.mods"),
        mods.Needed.Length > 0 ? T("menu.join.mods.needed", mods.Needed) : null,
        mods.Extra.Length > 0 ? T("menu.join.mods.extra", mods.Extra) : null,
    }.OfType<string>());

    /// <summary>The file of the key that proves the player's names, beside the saves folder.</summary>
    private static string IdentityPath => Path.Combine(Path.GetDirectoryName(GameSettings.DefaultSaveDirectory)!, ClientIdentity.FileName);

    /// <summary>Starts connecting to the typed server ("host:port", or a host for the default port).</summary>
    private void Join()
    {
        string text = _serverText.Trim();
        string host = text;
        int port = NetworkOptions.DefaultPort;
        int colon = text.LastIndexOf(':');
        if (colon > 0 && int.TryParse(text[(colon + 1)..], out int parsed) && parsed is > 0 and <= 65535)
        {
            host = text[..colon];
            port = parsed;
        }
        if (host.Length == 0 || _playerName.Trim().Length == 0) return;
        if (PlayerNames.Clean(_playerName) is not { Length: <= Protocol.MaxNameLength })
        {
            _joinMessage = T("menu.join.name_invalid");
            return;
        }
        settings.ServerAddress = text;
        settings.PlayerName = _playerName.Trim();
        try
        {
            _identity ??= ClientIdentity.LoadOrCreate(IdentityPath);
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            _joinMessage = T("menu.join.failed", e.Message);
            return;
        }
        // Not the registry of the last game: the mods may be others now.
        var registry = new BlockRegistry();
        registry.InitializeHeadless();
        var options = new NetworkOptions();
        var client = new NetworkClient(new LiteNetTransport(options), options,
            BlockManifest.From(registry).Fingerprint, identity: _identity, mods: EdwinCraft.Core.Content.ContentFolders.Mods.SharedMods)
        {
            HasPlanet = offer => (_knownPlanet = PendingJoin.Planets.Find(text, offer)) != null
        };
        try
        {
            client.Connect(host, port, _playerName.Trim());
        }
        catch (Exception e) when (e is System.Net.Sockets.SocketException or ArgumentException)
        {
            _joinMessage = T("menu.join.failed", e.Message);
            client.Dispose();
            return;
        }
        _joining = client;
        _joinMessage = null;
    }

    public void Draw(Ui ui, Action close)
    {
        ui.Horizontal(row =>
        {
            row.Heading(T("menu.join"));
            if (row.Button(T("controls.back")).Clicked) close();
        });
        ui.Separator();
        ui.ColoredLabel(UiTheme.WeakText, T("menu.join.hint"));
        ui.AddSpace(8);
        ui.Label(T("menu.join.server"));
        ui.TextEditSingleline(ref _serverText);
        ui.Label(T("menu.join.name"));
        ui.TextEditSingleline(ref _playerName);
        ui.AddSpace(8);
        if (_joining != null || _rejoin != null)
        {
            ui.Label(_joining is { State: ClientState.Downloading } fetching ? T("menu.join.planet", (int)(fetching.PlanetDone * 100))
                : T(_rejoin != null ? "menu.join.again" : "menu.join.connecting", _serverText.Trim()));
            if (ui.Button(T("menu.join.cancel")).Clicked) Cancel();
        }
        else if (ui.Button(T("menu.join.button")).Clicked) Join();
        if (_joinMessage != null) ui.ColoredLabel(UiTheme.Accent, _joinMessage);
    }

    /// <summary>Whoever leaves the page does not want to be pulled into a game later.</summary>
    public void Closed() => Cancel();

    private void Cancel()
    {
        Dispose();
        _rejoin = null;
    }

    /// <summary>Drops a half-made connection when the menu is left any other way than through a successful join.</summary>
    public void Dispose()
    {
        _joining?.Dispose();
        _joining = null;
    }
}
