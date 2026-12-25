using Dalamud.Plugin.Services;

namespace NeuroBoneEditor.Profiles;

/// <summary>Puts the chosen NeuroLink preset on when a character logs in. Not when the plugin restarts during the game, as that would undo what you wear.</summary>
public sealed class NeuroLinkLogin : IDisposable
{
    // Other plugins put their own things on at login first.
    private const long Settle = 3000;
    private const long GiveUp = 60000;

    private readonly IClientState _clientState;
    private readonly IPlayerState _playerState;
    private readonly IObjectTable _objects;
    private readonly IFramework _framework;
    private readonly NeuroPresetStore _store;
    private readonly NeuroLinkApplier _applier;
    private readonly Logger _logger;

    private bool _waiting;
    private long _seenAt;
    private long _nextLook;

    /// <summary>Listens for logging in.</summary>
    public NeuroLinkLogin(IClientState clientState, IPlayerState playerState, IObjectTable objects, IFramework framework, NeuroPresetStore store,
        NeuroLinkApplier applier, Logger logger)
    {
        _clientState = clientState;
        _playerState = playerState;
        _objects = objects;
        _framework = framework;
        _store = store;
        _applier = applier;
        _logger = logger;

        _clientState.Login += OnLogin;
        _clientState.Logout += OnLogout;
        _framework.Update += OnUpdate;
    }

    public void Dispose()
    {
        _clientState.Login -= OnLogin;
        _clientState.Logout -= OnLogout;
        _framework.Update -= OnUpdate;
    }

    private void OnLogin()
        => (_waiting, _seenAt) = (true, 0);

    private void OnLogout(int type, int code)
        => _waiting = false;

    /// <summary>After logging in: waits until the character and the other plugins are ready, and puts on the preset of this character.</summary>
    private void OnUpdate(IFramework framework)
    {
        if (!_waiting)
            return;

        var now = Environment.TickCount64;
        if (now < _nextLook)
            return;

        _nextLook = now + 500;
        if (!_playerState.IsLoaded || _objects.LocalPlayer == null)
            return;

        if (_seenAt == 0)
            _seenAt = now;

        // You were faster and picked a look yourself.
        if (_applier.AppliedAt >= _seenAt)
        {
            _waiting = false;
            return;
        }

        if (now - _seenAt < Settle)
            return;

        try
        {
            var preset = _store.AtLogin(_playerState.ContentId);
            if (preset != null && !_applier.IsReady(preset) && now - _seenAt < GiveUp)
                return;

            _waiting = false;
            if (preset == null)
                return;

            _applier.Apply(preset);
            _logger.Information($"NeuroLink at login: {_applier.Status}");
        }
        catch (Exception ex)
        {
            _waiting = false;
            _logger.Error($"NeuroLink could not put the preset on at login: {ex}");
        }
    }
}
