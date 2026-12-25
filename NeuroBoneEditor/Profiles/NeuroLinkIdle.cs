using Dalamud.Game.ClientState.Conditions;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.System.String;
using FFXIVClientStructs.FFXIV.Client.UI;
using NeuroBoneEditor.Features;

namespace NeuroBoneEditor.Profiles;

/// <summary>
/// Puts the character in the standing idle of a NeuroLink preset. It types /cpose until that idle is there, just as a player would,
/// so everybody around sees it and nothing is sent that the game would not send itself.
/// </summary>
public sealed unsafe class NeuroLinkIdle : IDisposable
{
    // The game needs a moment to go to the next idle.
    private const int Between = 700;
    private const int GiveUp = 30000;
    private const int MostTries = 16;

    private readonly IFramework _framework;
    private readonly IObjectTable _objects;
    private readonly ICondition _condition;
    private readonly Logger _logger;

    // The idle to go to, or -1 when there is nothing to do.
    private int _wanted = -1;
    private long _until;
    private long _next;
    private int _tries;

    /// <summary>Only listens to the game. An idle is picked by <see cref="Apply"/>.</summary>
    public NeuroLinkIdle(IFramework framework, IObjectTable objects, ICondition condition, Logger logger)
    {
        (_framework, _objects, _condition, _logger) = (framework, objects, condition, logger);
        _framework.Update += OnUpdate;
    }

    public void Dispose()
        => _framework.Update -= OnUpdate;

    /// <summary>The standing idle that is picked in the game now.</summary>
    public static int Now
        => PlayerState.Instance() is var state && state == null ? 0 : Math.Clamp((int)state->CurrentPose(EmoteController.PoseType.Idle), 0, IdlePose.Last);

    /// <summary>Another preset is put on, so the idle of the one before does not matter any more.</summary>
    public void Forget()
        => _wanted = -1;

    /// <summary>Goes to an idle, as soon as the character stands still.</summary>
    /// <returns>What to tell the user.</returns>
    public string Apply(int idle)
    {
        if (idle < 0 || idle > EmoteController.GetAvailablePoses(EmoteController.PoseType.Idle))
            return $"idle {idle} is not in the game";

        // After a redraw the character is gone for a moment.
        var now = Environment.TickCount64;
        (_wanted, _until, _next, _tries) = (idle, now + GiveUp, now + Between, 0);
        return Now == idle ? $"{idle}" : $"{idle}, once you stand still";
    }

    /// <summary>One step at a time, until the right idle is there or it takes too long.</summary>
    private void OnUpdate(IFramework framework)
    {
        var now = Environment.TickCount64;
        if (_wanted < 0 || now < _next)
            return;

        _next = now + Between;
        try
        {
            var stands = CanChange();
            if (stands && Now == _wanted)
            {
                _logger.Information($"NeuroLink: standing in idle {_wanted} after {_tries} times /cpose.");
                _wanted = -1;
            }
            else if (now > _until || _tries >= MostTries)
            {
                _logger.Information($"NeuroLink: idle {_wanted} did not work after {_tries} times /cpose, now in {Now}.");
                _wanted = -1;
            }
            else if (stands)
            {
                _tries++;
                NextPose();
            }
        }
        catch (Exception ex)
        {
            _wanted = -1;
            _logger.Error($"NeuroLink could not change the idle: {ex}");
        }
    }

    /// <summary>Whether /cpose would change how you stand now. While sitting or with a weapon it changes something else, and in a dance nothing.</summary>
    private bool CanChange()
    {
        var player = (Character*)(_objects.LocalPlayer?.Address ?? 0);
        return player != null && player->GameObject.DrawObject != null && player->Mode == CharacterModes.Normal && !player->IsWeaponDrawn
            && player->EmoteController.CurrentPoseType == EmoteController.PoseType.Idle
            && !((ConditionFlag[])[ConditionFlag.BetweenAreas, ConditionFlag.BetweenAreas51, ConditionFlag.InCombat, ConditionFlag.Mounted, ConditionFlag.Casting, ConditionFlag.Occupied,
                ConditionFlag.OccupiedInCutSceneEvent, ConditionFlag.OccupiedInQuestEvent, ConditionFlag.Jumping, ConditionFlag.Swimming, ConditionFlag.Diving, ConditionFlag.InFlight]).Any(f => _condition[f]);
    }

    /// <summary>The command of the game itself, always this one text.</summary>
    private static void NextPose()
    {
        var module = UIModule.Instance();
        if (module == null)
            return;

        var text = Utf8String.FromString("/cpose");
        module->ProcessChatBoxEntry(text);
        text->Dtor(true);
    }
}
