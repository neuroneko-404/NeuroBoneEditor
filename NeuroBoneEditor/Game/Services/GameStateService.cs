using NeuroBoneEditor.Game.Services.GPose;
using NeuroBoneEditor.Game.Services.GPose.ExternalTools;

namespace NeuroBoneEditor.Game.Services;

/// <summary>Whether the game is in a state for posing, in which bones may not be changed.</summary>
public class GameStateService
{
    private readonly GPoseService _gposeService;
    private readonly PosingModeDetectService _posingModeDetectService;

    public GameStateService(GPoseService gposeService, PosingModeDetectService posingModeDetectService)
    {
        _gposeService = gposeService;
        _posingModeDetectService = posingModeDetectService;
    }

    public bool GameInPosingMode()
    {
        return _gposeService.GPoseState == GPoseState.Inside || _posingModeDetectService.IsInPosingMode;
    }
}
