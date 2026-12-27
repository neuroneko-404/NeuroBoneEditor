using NeuroBoneEditor.Api.Data;
using NeuroBoneEditor.Api.Enums;
using NeuroBoneEditor.Armatures.Events;
using NeuroBoneEditor.Core.Data;
using NeuroBoneEditor.Core.Extensions;
using NeuroBoneEditor.GameData.Extensions;
using NeuroBoneEditor.Profiles.Data;
using NeuroBoneEditor.Profiles.Enums;
using NeuroBoneEditor.Profiles.Exceptions;
using NeuroBoneEditor.Templates.Events;
using Dalamud.Game.ClientState.Objects.Types;
using ECommonsLite.EzIpcManager;
using Newtonsoft.Json;
using Penumbra.GameData.Actors;
using Penumbra.GameData.Enums;
using Penumbra.GameData.Structs;
using Penumbra.String;

namespace NeuroBoneEditor.Api;

/// <summary>What other plugins can ask: this file has everything about profiles. Sync plugins use this, so what goes in and out has to stay the same.</summary>
public partial class NeuroBoneEditorIpc
{
    private static JsonSerializerSettings _ipcProfileSerializerSettings = new JsonSerializerSettings { DefaultValueHandling = DefaultValueHandling.Ignore };

    /// <summary>
    /// Triggered when changes in currently active profiles are detected. (like changing active profile or making any changes to it)
    /// Not triggered if any changes happen due to character no longer existing.
    /// Right now ignores every character but local player. It is not recommended to assume that this will always be the case and not perform any checks on your side.
    /// Ignores temporary profiles.
    /// Returns game object table index and profile id
    /// /!\ If no profile is set on specified character profile id will be equal to Guid.Empty
    /// </summary>
    [EzIPCEvent("Profile.OnUpdate")]
    private Action<ushort, Guid> OnProfileUpdate;

    /// <summary>
    /// Retrieve list of all user profiles
    /// /!\ This might be somewhat heavy method to call, so please use with caution.
    /// </summary>
    [EzIPC("Profile.GetList")]
    private IList<IPCProfileDataTuple> GetProfileList()
    {
        return _profileManager.Profiles
            .Where(x => x.ProfileType == ProfileType.Normal)
            .Select(x =>
            {
                var path = x.Node?.FullPath ?? x.Name;
                var charactersList = new List<IPCCharacterDataTuple>(x.Characters.Count);

                foreach (var character in x.Characters)
                {
                    var tuple = new IPCCharacterDataTuple();
                    tuple.Name = character.ToNameWithoutOwnerName();
                    tuple.CharacterType = (byte)character.Type;
                    tuple.WorldId = character.Type == IdentifierType.Player || character.Type == IdentifierType.Owned ? character.HomeWorld.Id : WorldId.AnyWorld.Id;
                    tuple.CharacterSubType = character.Type == IdentifierType.Retainer ? (ushort)character.Retainer : (ushort)0;

                    charactersList.Add(tuple);
                }

                return (x.UniqueId, x.Name, path, charactersList, x.Priority, x.Enabled);
            })
            .ToList();
    }

    /// <summary>
    /// Get JSON copy of profile with specified unique id
    /// </summary>
    [EzIPC("Profile.GetByUniqueId")]
    private (int, string?) GetProfileByUniqueId(Guid uniqueId)
    {
        if (uniqueId == Guid.Empty)
            return ((int)ErrorCode.ProfileNotFound, null);

        var profile = _profileManager.Profiles.Where(x => x.UniqueId == uniqueId && !x.IsTemporary).FirstOrDefault(); //todo: move into profile manager

        if (profile == null)
            return ((int)ErrorCode.ProfileNotFound, null);

        var convertedProfile = IPCCharacterProfile.FromFullProfile(profile);

        if (convertedProfile == null)
        {
            _logger.Error($"IPCCharacterProfile.FromFullProfile returned empty converted profile for id: {uniqueId}");
            return ((int)ErrorCode.UnknownError, null);
        }

        try
        {
            var asking = AskingPlugin();
            TidyRoot(convertedProfile, asking);
            // Others only get the height of "Feet always on the ground" from Simple Heels, so the turn of the ankles goes along with the own body.
            if (OwnProfile()?.UniqueId == profile.UniqueId)
                _feet.Shared.AddTo(convertedProfile);
            var json = JsonConvert.SerializeObject(convertedProfile, _ipcProfileSerializerSettings);
            // So the log tells what other players are shown, when they see something else than the user does. Some ask every frame, so only what is new.
            var told = $"{asking} asked for profile {profile.UniqueId}: gave {convertedProfile.Bones.Count} bones, {convertedProfile.Bones.Keys.Count(b => b.StartsWith("j_f_", StringComparison.Ordinal))} of the face.";
            if (!_told.TryGetValue(asking, out var before) || before != told)
            {
                _told[asking] = told;
                _logger.Information(told);
            }

            return ((int)ErrorCode.Success, json);
        }
        catch (Exception ex)
        {
            _logger.Error($"Exception in IPCCharacterProfile.FromFullProfile for id {uniqueId}: {ex}");
            return ((int)ErrorCode.UnknownError, null);
        }
    }

    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> _told = new();

    /// <summary>The profile the own character wears now.</summary>
    private Profile? OwnProfile()
    {
        var actor = _gameObjectService.GetLocalPlayerActor();
        return actor.Valid ? _profileManager.GetActiveProfileByActor(actor) : null;
    }

    /// <summary>The ankles stand differently now, so sync plugins have to ask for the profile again.</summary>
    private void OnFeetChanged()
    {
        if (OwnProfile() is { } profile && _gameObjectService.GetDalamudGameObjectFromActor(_gameObjectService.GetLocalPlayerActor()) is ICharacter player)
            OnProfileUpdateInternal(player, profile);
    }

    /// <summary>The internal name of the plugin that is asking for a profile now.</summary>
    private string AskingPlugin()
    {
        try
        {
            return _pluginInterface.GetIpcProvider<Guid, (int, string?)>("CustomizePlus.Profile.GetByUniqueId").GetContext()?.SourcePlugin?.InternalName ?? "Another plugin";
        }
        catch (Exception)
        {
            return "Another plugin";
        }
    }

    /// <summary>
    /// The root bone holds the size of the whole character and where it stands. Moving it is only passed on when that is allowed in the settings.
    /// Simple Heels says it does not work as soon as there is a root bone, also if that only has a size, which it can work with.
    /// </summary>
    private void TidyRoot(IPCCharacterProfile profile, string asking)
    {
        if (!profile.Bones.TryGetValue(Constants.RootBoneName, out var root))
            return;

        if (!_configuration.EditorConfiguration.RootPositionEditingEnabled)
            (root.Translation, root.Rotation) = (Vector3.Zero, Vector3.Zero);
        if (asking == "SimpleHeels" && root.Translation == Vector3.Zero)
            profile.Bones.Remove(Constants.RootBoneName);
    }

    /// <summary>
    /// Adds a player character to a specified profile.
    /// </summary>
    [EzIPC("Profile.AddPlayerCharacter")]
    private int AddPlayerCharacterToProfile(Guid uniqueId, string name, ushort worldId)
    {
        if (uniqueId == Guid.Empty)
            return (int)ErrorCode.ProfileNotFound;

        var profile = _profileManager.Profiles.FirstOrDefault(x => x.UniqueId == uniqueId && !x.IsTemporary);
        if (profile == null)
            return (int)ErrorCode.ProfileNotFound;

        if (!ByteString.FromString(name, out var byteString))
            return (int)ErrorCode.InvalidCharacter;

        var playerIdentifier = _actorManager.CreatePlayer(byteString, worldId);
        if (playerIdentifier == ActorIdentifier.Invalid)
            return (int)ErrorCode.InvalidCharacter;

        if (!_profileManager.AddCharacter(profile, playerIdentifier))
            return (int)ErrorCode.InvalidArgument; //Returned if character is already associated with provided profile

        return (int)ErrorCode.Success;
    }

    /// <summary>
    /// Removes a player character to a specified profile.
    /// </summary>
    [EzIPC("Profile.RemovePlayerCharacter")]
    private int RemovePlayerCharacterToProfile(Guid uniqueId, string name, ushort worldId)
    {
        if (uniqueId == Guid.Empty)
            return (int)ErrorCode.ProfileNotFound;

        var profile = _profileManager.Profiles.FirstOrDefault(x => x.UniqueId == uniqueId && !x.IsTemporary);
        if (profile == null)
            return (int)ErrorCode.ProfileNotFound;

        if (!ByteString.FromString(name, out var byteString))
            return (int)ErrorCode.InvalidCharacter;

        var playerIdentifier = _actorManager.CreatePlayer(byteString, worldId);
        if (playerIdentifier == ActorIdentifier.Invalid)
            return (int)ErrorCode.InvalidCharacter;

        if (!_profileManager.DeleteCharacter(profile, playerIdentifier))
            return (int)ErrorCode.InvalidArgument; //Returned if character is not associated with provided profile

        return (int)ErrorCode.Success;
    }

    /// <summary>
    /// Enable profile using its Unique ID. Does not work on temporary profiles.
    /// </summary>
    [EzIPC("Profile.EnableByUniqueId")]
    private int EnableProfileByUniqueId(Guid uniqueId)
    {
        return (int)SetProfileStateInternal(uniqueId, true);
    }

    /// <summary>
    /// Disable profile using its Unique ID. Does not work on temporary profiles.
    /// </summary>
    [EzIPC("Profile.DisableByUniqueId")]
    private int DisableProfileByUniqueId(Guid uniqueId)
    {
        return (int)SetProfileStateInternal(uniqueId, false);
    }

    /// <summary>Turns a saved profile on or off for another plugin.</summary>
    private ErrorCode SetProfileStateInternal(Guid uniqueId, bool state)
    {
        if (uniqueId == Guid.Empty)
            return ErrorCode.ProfileNotFound;

        try
        {
            _profileManager.SetEnabled(uniqueId, state);
            return ErrorCode.Success;
        }
        catch (ProfileNotFoundException ex)
        {
            return ErrorCode.ProfileNotFound;
        }
        catch (Exception ex)
        {
            _logger.Error($"Exception in SetProfileStateInternal. Unique id: {uniqueId}, state: {state}, exception: {ex}.");
            return ErrorCode.UnknownError;
        }
    }

    /// <summary>
    /// Set profile priority by Unique ID. Does not work on temporary profiles.
    /// </summary>
    [EzIPC("Profile.SetPriorityByUniqueId")]
    private int SetProfilePriorityByUniqueId(Guid uniqueId, int priority)
    {
        if (uniqueId == Guid.Empty)
            return (int)ErrorCode.ProfileNotFound;

        try
        {
            _profileManager.SetPriority(uniqueId, priority);
            return (int)ErrorCode.Success;
        }
        catch (ProfileNotFoundException ex)
        {
            return (int)ErrorCode.ProfileNotFound;
        }
        catch (Exception ex)
        {
            _logger.Error($"Exception in SetProfilePriorityByUniqueId. Unique id: {uniqueId}, priority: {priority}, exception: {ex}.");
            return (int)ErrorCode.UnknownError;
        }
    }

    /// <summary>The templates of a saved profile, and whether each is on. Temporary profiles do not count.</summary>
    [EzIPC("Profile.GetTemplates")]
    private (int, List<IPCTemplateStatusTuple>?) GetTemplates(Guid uniqueId)
    {
        if (uniqueId == Guid.Empty)
            return ((int)ErrorCode.ProfileNotFound, null);

        var profile = _profileManager.Profiles.FirstOrDefault(x => x.UniqueId == uniqueId && !x.IsTemporary);
        if (profile == null)
            return ((int)ErrorCode.ProfileNotFound, null);

        var list = new List<IPCTemplateStatusTuple>();
        foreach (var template in profile.Templates)
        {
            var bones = template.Bones.Select(kvp => (
                kvp.Key,
                kvp.Value.Translation,
                kvp.Value.Rotation,
                kvp.Value.Scaling,
                kvp.Value.PropagateTranslation,
                kvp.Value.PropagateRotation,
                kvp.Value.PropagateScale,
                kvp.Value.ChildScaling,
                kvp.Value.ChildScalingIndependent)).ToList();

            list.Add(
                new IPCTemplateStatusTuple(
                template.UniqueId,
                template.Name,
                bones,
                !profile.DisabledTemplates.Contains(template.UniqueId)));
        }


        return ((int)ErrorCode.Success, list);
    }

    /// <summary>Turns one template of a saved profile on.</summary>
    [EzIPC("Profile.EnableTemplateByUniqueId")]
    private int EnableTemplateByUniqueId(Guid profileId, Guid templateId)
    {
        if (profileId == Guid.Empty)
            return (int)ErrorCode.ProfileNotFound;

        var profile = _profileManager.Profiles.FirstOrDefault(x => x.UniqueId == profileId && !x.IsTemporary);
        if (profile == null)
            return (int)ErrorCode.ProfileNotFound;

        if (_profileManager.EnableTemplate(profile, templateId))
            return (int)ErrorCode.Success;

        return (int)ErrorCode.InvalidArgument;
    }

    /// <summary>Turns one template of a saved profile off.</summary>
    [EzIPC("Profile.DisableTemplateByUniqueId")]
    private int DisableTemplateByUniqueId(Guid profileId, Guid templateId)
    {
        if (profileId == Guid.Empty)
            return (int)ErrorCode.ProfileNotFound;

        var profile = _profileManager.Profiles.FirstOrDefault(x => x.UniqueId == profileId && !x.IsTemporary);
        if (profile == null)
            return (int)ErrorCode.ProfileNotFound;

        if (_profileManager.DisableTemplate(profile, templateId))
            return (int)ErrorCode.Success;

        return (int)ErrorCode.InvalidArgument;
    }

    /// <summary>
    /// Get unique id of currently active profile for character using its game object table index.
    /// </summary>
    [EzIPC("Profile.GetActiveProfileIdOnCharacter")]
    private (int, Guid?) GetActiveProfileIdOnCharacter(ushort gameObjectIndex)
    {
        var actor = _gameObjectService.GetActorByObjectIndex(gameObjectIndex);

        if (actor == null || !actor.Value.Valid || !actor.Value.IsCharacter)
            return ((int)ErrorCode.InvalidCharacter, null);

        var profile = _profileManager.GetActiveProfileByActor(actor.Value);

        if (profile == null)
            return ((int)ErrorCode.ProfileNotFound, null);

        return ((int)ErrorCode.Success, profile.UniqueId);
    }

    /// <summary>
    /// Apply provided profile as temporary profile on specified character using its game object table index.
    /// Returns profile's unique id which can be used to manipulate it at a later date.
    /// </summary>
    [EzIPC("Profile.SetTemporaryProfileOnCharacter")]
    private (int, Guid?) SetTemporaryProfileOnCharacter(ushort gameObjectIndex, string profileJson)
    {
        var actor = _gameObjectService.GetActorByObjectIndex(gameObjectIndex);

        //todo: do not allow to set temporary profile on reserved actors (examine, etc)
        if (actor == null || !actor.Value.Valid || !actor.Value.IsCharacter)
            return ((int)ErrorCode.InvalidCharacter, null);

        try
        {
            IPCCharacterProfile? profile;
            try
            {
                profile = JsonConvert.DeserializeObject<IPCCharacterProfile>(profileJson);
            }
            catch (Exception ex)
            {
                _logger.Error($"IPCCharacterProfile deserialization issue. Character: {actor.Value.Utf8Name.ToString().Incognify()}, exception: {ex}.");
                return ((int)ErrorCode.CorruptedProfile, null);
            }

            if (profile == null)
            {
                _logger.Error($"IPCCharacterProfile is null after deserialization. Character: {actor.Value.Utf8Name.ToString().Incognify()}.");
                return ((int)ErrorCode.CorruptedProfile, null);
            }

            //todo: ideally we'd probably want to make sure ID returned by that function does not have collision with other profiles
            var fullProfile = IPCCharacterProfile.ToFullProfile(profile).Item1;

            _profileManager.AddTemporaryProfile(fullProfile, actor.Value);
            return ((int)ErrorCode.Success, fullProfile.UniqueId);

        }
        catch (Exception ex)
        {
            _logger.Error($"Unable to set temporary profile. Character: {actor.Value.Utf8Name.ToString().Incognify()}, exception: {ex}.");
            return ((int)ErrorCode.UnknownError, null);
        }
    }

    /// <summary>
    /// Delete temporary profile currently active on character using its game object table index.
    /// </summary>
    [EzIPC("Profile.DeleteTemporaryProfileOnCharacter")]
    private int DeleteTemporaryProfileOnCharacter(ushort gameObjectIndex)
    {
        var actor = _gameObjectService.GetActorByObjectIndex(gameObjectIndex);

        if (actor == null || !actor.Value.Valid || !actor.Value.IsCharacter)
            return (int)ErrorCode.InvalidCharacter;

        try
        {
            _profileManager.RemoveTemporaryProfile(actor.Value);
            return (int)ErrorCode.Success;
        }
        catch (ProfileException ex)
        {
            switch (ex)
            {
                case ActorNotFoundException _:
                    return (int)ErrorCode.InvalidCharacter;
                case ProfileNotFoundException:
                    return (int)ErrorCode.ProfileNotFound;
                default:
                    _logger.Error($"Exception in DeleteTemporaryProfileOnCharacter. Character: {actor.Value.Utf8Name.ToString().Incognify()}. Exception: {ex}");
                    return (int)ErrorCode.UnknownError;
            }
        }
        catch (InvalidOperationException)
        {
            return (int)ErrorCode.InvalidArgument; //Sanity check therefore should never be returned, but if returned means that profile associated with character is not temporary
        }
        catch (Exception ex)
        {
            _logger.Error($"Exception in DeleteTemporaryProfileOnCharacter. Character: {actor.Value.Utf8Name.ToString().Incognify()}. Exception: {ex}");
            return (int)ErrorCode.UnknownError;
        }
    }

    /// <summary>
    /// Delete temporary profile using its unique id.
    /// </summary>
    [EzIPC("Profile.DeleteTemporaryProfileByUniqueId")]
    private int DeleteTemporaryProfileByUniqueId(Guid uniqueId)
    {
        if (uniqueId == Guid.Empty)
            return (int)ErrorCode.ProfileNotFound;

        try
        {
            _profileManager.RemoveTemporaryProfile(uniqueId);
            return (int)ErrorCode.Success;
        }
        catch (ProfileException ex)
        {
            switch (ex)
            {
                case ActorNotFoundException _:
                    return (int)ErrorCode.InvalidCharacter; //note: this is not considered an error for this case, returned just so external caller knows what is going on
                case ProfileNotFoundException:
                    return (int)ErrorCode.ProfileNotFound;
                default:
                    _logger.Error($"Exception in DeleteTemporaryProfileOnCharacter. Unique id: {uniqueId}. Exception: {ex}");
                    return (int)ErrorCode.UnknownError;
            }
        }
        catch (InvalidOperationException)
        {
            return (int)ErrorCode.InvalidArgument; //Sanity check therefore should never be returned, but if returned means that profile is not temporary
        }
        catch (Exception ex)
        {
            _logger.Error($"Exception in DeleteTemporaryProfileOnCharacter. Unique id: {uniqueId}. Exception: {ex}");
            return (int)ErrorCode.UnknownError;
        }
    }

    //Send profile update if any of the templates were changed in currently active profile
    private void OnTemplateChanged(in TemplateChanged.Arguments args)
    {
        var (type, template, arg3) = args;
        if (type != TemplateChanged.Type.EditorDisabled)
            return;

        (ActorIdentifier actorIdentifier, bool hasChanges) = ((ActorIdentifier, bool))arg3;

        if (!hasChanges || actorIdentifier.Type != IdentifierType.Player)
            return;

        var actor = _gameObjectService.GetLocalPlayerActor();
        if (!actor.Valid || !actorIdentifier.PlayerName.EqualsCi(actor.Utf8Name))
            return;

        var profile = _profileManager.GetActiveProfileByActor(actor);
        if (profile == null) //safety check
            return;

        if (!profile.Templates.Contains(template!))
            return;

        ICharacter? localPlayerCharacter = (ICharacter?)_gameObjectService.GetDalamudGameObjectFromActor(actor);
        if (localPlayerCharacter == null)
            return;

        OnProfileUpdateInternal(localPlayerCharacter, profile);
    }

    //warn: intended limitation - ignores default profiles because why you would use default profile on your own character
    private void OnArmatureChanged(in ArmatureChanged.Arguments args)
    {
        var (type, armature, arg3) = args;
        if (armature.ActorIdentifier != _gameObjectService.GetCurrentPlayerActorIdentifier())
            return;

        if (armature.ActorIdentifier.HomeWorld == WorldId.AnyWorld) //Only Cutscene/GPose actors have world set to AnyWorld
            return;

        ICharacter? localPlayerCharacter = (ICharacter?)_gameObjectService.GetDalamudGameObjectFromActor(_gameObjectService.GetLocalPlayerActor());
        if (localPlayerCharacter == null)
            return;

        if (type == ArmatureChanged.Type.Created ||
            type == ArmatureChanged.Type.Updated)
        {
            if (armature.Profile == null)
                _logger.Fatal("INTEGRITY ERROR: Armature created/updated and profile is null");

            (Profile? activeProfile, Profile? oldProfile) = (null, null);
            if (type == ArmatureChanged.Type.Created)
                (activeProfile, oldProfile) = ((Profile?)arg3, null);
            else
                (activeProfile, oldProfile) = ((Profile?, Profile?))arg3;

            //do not send event if we are entering editor
            if (activeProfile != null && activeProfile.ProfileType == ProfileType.Editor)
                return;

            //do not send event if we are exiting editor
            if (oldProfile != null && oldProfile.ProfileType == ProfileType.Editor)
                return;

            OnProfileUpdateInternal(localPlayerCharacter, activeProfile);
            return;
        }

        if (type == ArmatureChanged.Type.Deleted)
        {
            //Do not send event if editor profile was used
            //todo: never send if ProfileType != normal?
            if (armature.Profile.ProfileType == ProfileType.Editor)
                return;

            OnProfileUpdateInternal(localPlayerCharacter, null);
            return;
        }
    }

    /// <summary>Tells other plugins, such as sync plugins, that the profile of a character changed. Not for temporary ones: those came from them.</summary>
    private void OnProfileUpdateInternal(ICharacter character, Profile? profile)
    {
        if (character == null)
            return;

        if (profile != null && profile.IsTemporary)
            return;

        _logger.Debug($"Sending player update message: Character: {character.Name.ToString().Incognify()}, Profile: {(profile != null ? profile.ToString() : "no profile")}");

        OnProfileUpdate(character.ObjectIndex, profile != null ? profile.UniqueId : Guid.Empty);
    }
}
