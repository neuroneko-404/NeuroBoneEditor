using ECommonsLite.EzIpcManager;
using Dalamud.Game.ClientState.Objects.Types;
using NeuroBoneEditor.Profiles.Enums;

namespace NeuroBoneEditor.Api;

/// <summary>
/// Customize+ uses the same names. In Dalamud a name has one answer: the last plugin that registers it gives it, and when either of
/// the two is turned off it is gone, also when it was the one of the other plugin.
/// </summary>
public partial class NeuroBoneEditorIpc
{
    public enum Answering
    {
        Nobody,
        Us,
        CustomizePlus,
    }

    private bool _wasAsked;

    /// <summary>Asks the way another plugin does, and sees whether the question comes in here.</summary>
    public Answering WhoAnswers()
    {
        _wasAsked = false;
        try
        {
            _pluginInterface.GetIpcSubscriber<(int, int)>("CustomizePlus.General.GetApiVersion").InvokeFunc();
        }
        catch (Dalamud.Plugin.Ipc.Exceptions.IpcNotReadyError)
        {
            return Answering.Nobody;
        }
        catch (Exception ex)
        {
            _logger.Debug($"Asking who answers went wrong: {ex.Message}");
        }

        return _wasAsked ? Answering.Us : Answering.CustomizePlus;
    }

    /// <summary>From now on this plugin gives the answers, and plugins like Lightless are told to ask again.</summary>
    public void AnswerAgain()
    {
        EzIPC.Init(this, "CustomizePlus");

        var actor = _gameObjectService.GetLocalPlayerActor();
        if (!actor.Valid || _gameObjectService.GetDalamudGameObjectFromActor(actor) is not ICharacter player)
            return;

        var profile = _profileManager.GetActiveProfileByActor(actor);
        if (profile?.ProfileType != ProfileType.Editor)
            OnProfileUpdateInternal(player, profile);
    }
}
