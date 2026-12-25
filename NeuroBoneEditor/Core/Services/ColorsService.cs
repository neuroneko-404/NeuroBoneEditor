using NeuroBoneEditor.Game.Services;
using NeuroBoneEditor.GameData.Extensions;
using NeuroBoneEditor.Profiles;
using NeuroBoneEditor.Profiles.Data;
using NeuroBoneEditor.Templates.Data;

namespace NeuroBoneEditor.Core.Services;

/// <summary>Which color a profile or template has in the lists.</summary>
public sealed class ColorsService : IService
{
    private readonly GameObjectService _gameObjectService;
    private readonly ProfileManager _profileManager;

    public ColorsService(GameObjectService gameObjectService, ProfileManager profileManager)
    {
        _gameObjectService = gameObjectService;
        _profileManager = profileManager;
    }

    public Rgba32 GetProfileColor(Profile profile)
    {
        if (profile.IsTemporary)
            return Colors.Value(ColorId.DisabledProfile);

        var identifier = _gameObjectService.GetCurrentPlayerActorIdentifier();
        if (profile.Enabled)
            return Colors.Value(profile.Characters.Any(x => x.MatchesIgnoringOwnership(identifier)) ? ColorId.LocalCharacterEnabledProfile : ColorId.EnabledProfile);
        else
            return Colors.Value(profile.Characters.Any(x => x.MatchesIgnoringOwnership(identifier)) ? ColorId.LocalCharacterDisabledProfile : ColorId.DisabledProfile);
    }

    /// <summary>Whether the character that is logged in is one of the characters of this profile.</summary>
    public bool IsOnLocalCharacter(Profile profile)
    {
        var identifier = _gameObjectService.GetCurrentPlayerActorIdentifier();
        return profile.Characters.Any(x => x.MatchesIgnoringOwnership(identifier));
    }

    public Rgba32 GetTemplateColor(Template template)
    {
        return Colors.Value(_profileManager.GetProfilesUsingTemplate(template).Any() ? ColorId.UsedTemplate : ColorId.UnusedTemplate);
    }
}
