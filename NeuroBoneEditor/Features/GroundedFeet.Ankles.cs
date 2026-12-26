using NeuroBoneEditor.Armatures.Services;
using NeuroBoneEditor.Game.Services.GPose.ExternalTools;
using NeuroBoneEditor.Templates;

namespace NeuroBoneEditor.Features;

/// <summary>
/// The part for the ankles and toes. One height is right for a foot that stands flat, but poses tip feet or put one on its toes, and with a thick sole
/// those hang above the ground or go through it. So while standing still, the ankles turn until the shoes lie on the ground.
/// </summary>
public sealed partial class GroundedFeet
{
    /// <summary>The first character of a group pose, which is a copy of the player.</summary>
    private const int GPosePlayer = 201;

    private readonly ArmatureManager _armatures;
    private readonly PosingModeDetectService _posing;
    private readonly TemplateEditorManager _editor;
    private readonly CharacterAnkles _ankles = new();

    /// <summary>Standing on a flat ground, and nothing else decides where the feet are.</summary>
    private volatile bool _onFloor;
    private bool _byHand;
    private bool _turnFailed;

    /// <summary>Every frame, right before it is drawn.</summary>
    private void OnEdited()
    {
        if (!_configuration.EditorConfiguration.FeetOnGround || _turnFailed || _soles is not { } soles)
            return;

        // Who edits a template has to see exactly those edits and nothing else, so nothing is turned from the first moment on.
        if (_editor.IsEditorActive)
        {
            _ankles.Reset();
            return;
        }

        try
        {
            var shown = _clientState.IsGPosing ? _objects[GPosePlayer] : _objects.LocalPlayer;
            if (shown != null && _ankles.Turn(shown.Address, shown.Position, soles, _onFloor && !_lifted && _offset != null && !(_clientState.IsGPosing && _posing.IsInPosingMode)) is { } told)
                _logger.Information($"Feet on the ground: {told}");
        }
        catch (Exception ex)
        {
            _turnFailed = true;
            _logger.Error($"Turning the ankles failed, so it is off until the plugin starts again: {ex}");
        }
    }
}
