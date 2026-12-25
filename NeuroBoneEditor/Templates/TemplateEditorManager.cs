using NeuroBoneEditor.Configuration.Data;
using NeuroBoneEditor.Core.Data;
using NeuroBoneEditor.Game.Services;
using NeuroBoneEditor.GameData.Extensions;
using NeuroBoneEditor.Profiles.Data;
using NeuroBoneEditor.Profiles.Enums;
using NeuroBoneEditor.Templates.Data;
using NeuroBoneEditor.Templates.Events;
using Dalamud.Plugin.Services;
using Penumbra.GameData.Actors;

namespace NeuroBoneEditor.Templates;

/// <summary>Editing a template: what is changed is shown on a character, and only saved at the end.</summary>
public class TemplateEditorManager : IDisposable
{
    private readonly TemplateChanged _event;
    private readonly Logger _logger;
    private readonly GameObjectService _gameObjectService;
    private readonly TemplateManager _templateManager;
    private readonly IClientState _clientState;
    private readonly PluginConfiguration _configuration;
    private readonly TemplateEditorHistory _history = new();
    private TemplateEditorSnapshot? _sessionBaseline;

    /// <summary>
    /// Reference to the original template which is currently being edited, should not be edited!
    /// </summary>
    private Template _currentlyEditedTemplateOriginal;

    /// <summary>
    /// Internal profile for the editor
    /// </summary>
    public Profile EditorProfile { get; private set; }

    /// <summary>
    /// Original ID of the template which is currently being edited
    /// </summary>
    public Guid CurrentlyEditedTemplateId { get; private set; }

    /// <summary>
    /// A copy of currently edited template, all changes must be done on this template
    /// </summary>
    public Template? CurrentlyEditedTemplate { get; private set; }

    public bool IsEditorActive { get; private set; }

    /// <summary>
    /// Is editor currently paused? Happens automatically when editor is not compatible with the current game state.
    /// Keeps editor state frozen and prevents any changes to it, also sets editor profile as disabled.
    /// </summary>
    public bool IsEditorPaused { get; private set; }

    /// <summary>
    /// Indicates if there are any changes in current editing session or not
    /// </summary>
    public bool HasChanges { get; private set; }

    public bool CanUndo => IsEditorActive && !IsEditorPaused && _history.CanUndo;

    public bool CanRedo => IsEditorActive && !IsEditorPaused && _history.CanRedo;

    /// <summary>
    /// Name of the preview character for the editor
    /// </summary>
    public ActorIdentifier Character => EditorProfile.Characters[0];

    /// <summary>
    /// Checks if preview character exists at the time of call
    /// </summary>
    public bool IsCharacterFound
    {
        get
        {
            var playerName = _gameObjectService.GetCurrentPlayerName();
            return _gameObjectService.FindActorsByIdentifierIgnoringOwnership(Character)
                .Where(x => x.Item1.Type != Penumbra.GameData.Enums.IdentifierType.Owned || x.Item1.IsOwnedByLocalPlayer())
                .Any();
        }
    }

    public bool IsKeepOnlyEditorProfileActive { get; set; } //todo

    public TemplateEditorManager(
        TemplateChanged @event,
        Logger logger,
        TemplateManager templateManager,
        GameObjectService gameObjectService,
        IClientState clientState,
        PluginConfiguration configuration)
    {
        _event = @event;
        _logger = logger;
        _templateManager = templateManager;
        _gameObjectService = gameObjectService;
        _clientState = clientState;
        _configuration = configuration;

        _clientState.Login += OnLogin;

        EditorProfile = new Profile()
        {
            Templates = new List<Template>(),
            Enabled = false,
            Name = "Template editor profile",
            ProfileType = ProfileType.Editor,
        };

        EditorProfile.Characters.Add(configuration.EditorConfiguration.PreviewCharacter);
    }

    public void Dispose()
    {
        _clientState.Login -= OnLogin;
    }

    /// <summary>
    /// Turn on editing of a specific template. If character name not set will default to local player.
    /// </summary>
    internal bool EnableEditor(Template template)
    {
        if (IsEditorActive || IsEditorPaused)
            return false;

        _logger.Debug($"Enabling editor profile for {template.Name} via character {Character.Incognito(null)}");

        CurrentlyEditedTemplateId = template.UniqueId;
        _currentlyEditedTemplateOriginal = template;
        CurrentlyEditedTemplate = new Template(template)
        {
            CreationDate = DateTimeOffset.UtcNow,
            ModifiedDate = DateTimeOffset.UtcNow,
            UniqueId = Guid.NewGuid(),
            Name = "Template editor temporary template"
        };

        if (_configuration.EditorConfiguration.PreviewOnCurrentCharacter || !Character.IsValid)
        {
            var currentPlayer = _gameObjectService.GetCurrentPlayerActorIdentifier().CreatePermanent();
            if (currentPlayer.IsValid && Character != currentPlayer)
                ChangeEditorCharacterInternal(currentPlayer); //will set EditorProfile.Character
        }

        EditorProfile.Templates.Clear(); //safeguard
        EditorProfile.Templates.Add(CurrentlyEditedTemplate);
        EditorProfile.Enabled = true;
        _history.Reset();
        _sessionBaseline = CaptureEditorState();
        HasChanges = false;
        IsEditorActive = true;

        _event.Invoke(new TemplateChanged.Arguments(TemplateChanged.Type.EditorEnabled, template, Character));

        return true;
    }

    /// <summary>
    /// Turn off editing of a specific template
    /// </summary>
    internal bool DisableEditor()
    {
        if (!IsEditorActive || IsEditorPaused)
            return false;

        _logger.Debug($"Disabling editor profile");

        //todo: can be optimized by storing actual reference to original template somewhere
        var template = _templateManager.GetTemplate(CurrentlyEditedTemplateId);
        var hasChanges = HasChanges;

        CurrentlyEditedTemplateId = Guid.Empty;
        CurrentlyEditedTemplate = null;
        _history.Reset();
        _sessionBaseline = null;
        EditorProfile.Enabled = false;
        EditorProfile.Templates.Clear();
        IsEditorActive = false;
        HasChanges = false;

        _event.Invoke(new TemplateChanged.Arguments(TemplateChanged.Type.EditorDisabled, template, (Character, hasChanges)));

        return true;
    }

    public void SaveChangesAndDisableEditor(bool asCopy = false)
    {
        if (!IsEditorActive || IsEditorPaused)
            return;

        if (!HasChanges)
        {
            DisableEditor();
            return;
        }

        var targetTemplate = _templateManager.GetTemplate(CurrentlyEditedTemplateId);
        if (targetTemplate == null)
        {
            // Another plugin removed it meanwhile. Keep the work as a new template, instead of leaving the user stuck in the editor.
            _logger.Warning($"Template {CurrentlyEditedTemplateId} was deleted while it was edited, saving the changes as a new one");
            _templateManager.Create(_currentlyEditedTemplateOriginal.Name, CurrentlyEditedTemplate!.Bones, false);
            HasChanges = false;
            DisableEditor();
            return;
        }

        if (asCopy)
        {
            targetTemplate = _templateManager.Clone(targetTemplate, $"{targetTemplate.Name} - Copy {Guid.NewGuid().ToString().Substring(0, 4)}", false);
            HasChanges = false; //do this so EditorDisabled event sends proper info about the state of *currently edited* template
        }

        _templateManager.ApplyBoneChangesAndSave(targetTemplate, CurrentlyEditedTemplate!);

        DisableEditor();
    }

    public bool ChangeEditorCharacter(ActorIdentifier character)
    {
        if (!IsEditorActive || Character == character || IsEditorPaused || !character.IsValid)
            return false;

        return ChangeEditorCharacterInternal(character);
    }

    private bool ChangeEditorCharacterInternal(ActorIdentifier character)
    {
        _logger.Debug($"Changing character name for editor profile from {EditorProfile.Characters.FirstOrDefault().Incognito(null)} to {character.Incognito(null)}");

        EditorProfile.Characters.Clear();
        EditorProfile.Characters.Add(character);

        _configuration.EditorConfiguration.PreviewCharacter = character;
        _configuration.Save();

        _event.Invoke(new TemplateChanged.Arguments(TemplateChanged.Type.EditorCharacterChanged, CurrentlyEditedTemplate, (character, EditorProfile)));

        return true;
    }

    /// <summary>
    /// Resets changes in currently edited template to default values
    /// </summary>
    public bool ResetBoneAttributeChanges(string boneName, BoneAttribute attribute)
    {
        if (!IsEditorActive || IsEditorPaused)
            return false;

        if (!CurrentlyEditedTemplate!.Bones.ContainsKey(boneName))
            return false;

        var resetValue = GetResetValueForAttribute(attribute);
        var defaultPropagationState = false;

        switch (attribute)
        {
            case BoneAttribute.Position:
                if ((resetValue == CurrentlyEditedTemplate!.Bones[boneName].Translation) &&
                    (defaultPropagationState == CurrentlyEditedTemplate!.Bones[boneName].PropagateTranslation))
                    return false;
                break;
            case BoneAttribute.Rotation:
                if ((resetValue == CurrentlyEditedTemplate!.Bones[boneName].Rotation) &&
                    (defaultPropagationState == CurrentlyEditedTemplate!.Bones[boneName].PropagateRotation))
                    return false;
                break;
            case BoneAttribute.Scale:
                if ((resetValue == CurrentlyEditedTemplate!.Bones[boneName].Scaling) &&
                    (defaultPropagationState == CurrentlyEditedTemplate!.Bones[boneName].PropagateScale) &&
                    (Vector3.One == CurrentlyEditedTemplate!.Bones[boneName].ChildScaling) &&
                    (false == CurrentlyEditedTemplate!.Bones[boneName].ChildScalingIndependent))
                    return false;
                break;
        }

        CurrentlyEditedTemplate!.Bones[boneName].UpdateAttribute(attribute, resetValue, defaultPropagationState);

        if (!HasChanges) //todo: safeguard, can be removed once/if this function itself is wrapped in historical edit calls
            HasChanges = true;

        return true;
    }

    /// <summary>
    /// Reverts changes in currently edited template to values set in saved copy of the template.
    /// Resets to default value if saved copy doesn't have that bone edited
    /// </summary>
    public bool RevertBoneAttributeChanges(string boneName, BoneAttribute attribute)
    {
        if (!IsEditorActive || IsEditorPaused)
            return false;

        // A bone that was dragged back to nothing is gone from the edited copy, but can still be in the saved one.
        if (!CurrentlyEditedTemplate!.Bones.ContainsKey(boneName))
            return _currentlyEditedTemplateOriginal.Bones.TryGetValue(boneName, out var saved) && ModifyBoneTransform(boneName, OnlyAttribute(saved, attribute));

        Vector3? originalValue = null!;
        bool originalPropagationState = false;

        if (_currentlyEditedTemplateOriginal.Bones.ContainsKey(boneName))
        {
            switch (attribute)
            {
                case BoneAttribute.Position:
                    originalValue = _currentlyEditedTemplateOriginal.Bones[boneName].Translation;
                    originalPropagationState = _currentlyEditedTemplateOriginal.Bones[boneName].PropagateTranslation;
                    if ((originalValue == CurrentlyEditedTemplate!.Bones[boneName].Translation) &&
                        (originalPropagationState == CurrentlyEditedTemplate!.Bones[boneName].PropagateTranslation))
                        return false;
                    break;
                case BoneAttribute.Rotation:
                    originalValue = _currentlyEditedTemplateOriginal.Bones[boneName].Rotation;
                    originalPropagationState = _currentlyEditedTemplateOriginal.Bones[boneName].PropagateRotation;
                    if ((originalValue == CurrentlyEditedTemplate!.Bones[boneName].Rotation) &&
                        (originalPropagationState == CurrentlyEditedTemplate!.Bones[boneName].PropagateRotation))
                        return false;
                    break;
                case BoneAttribute.Scale:
                    originalValue = _currentlyEditedTemplateOriginal.Bones[boneName].Scaling;
                    originalPropagationState = _currentlyEditedTemplateOriginal.Bones[boneName].PropagateScale;
                    var originalChildScaling = _currentlyEditedTemplateOriginal.Bones[boneName].ChildScaling;
                    var originalChildScalingIndependent = _currentlyEditedTemplateOriginal.Bones[boneName].ChildScalingIndependent;
                    if ((originalValue == CurrentlyEditedTemplate!.Bones[boneName].Scaling) &&
                        (originalPropagationState == CurrentlyEditedTemplate!.Bones[boneName].PropagateScale) &&
                        (originalChildScaling == CurrentlyEditedTemplate!.Bones[boneName].ChildScaling) &&
                        (originalChildScalingIndependent == CurrentlyEditedTemplate!.Bones[boneName].ChildScalingIndependent))
                        return false;

                    CurrentlyEditedTemplate!.Bones[boneName].ChildScaling = originalChildScaling;
                    CurrentlyEditedTemplate!.Bones[boneName].ChildScalingIndependent = originalChildScalingIndependent;
                    break;
            }
        }
        else
        {
            originalValue = GetResetValueForAttribute(attribute);
            originalPropagationState = false;
        }

        CurrentlyEditedTemplate!.Bones[boneName].UpdateAttribute(attribute, originalValue.Value, originalPropagationState);

        if (!HasChanges) //todo: safeguard, can be removed once/if this function itself is wrapped in historical edit calls
            HasChanges = true;

        return true;
    }

    private static BoneTransform OnlyAttribute(BoneTransform saved, BoneAttribute attribute)
    {
        var transform = new BoneTransform();
        switch (attribute)
        {
            case BoneAttribute.Position:
                transform.UpdateAttribute(attribute, saved.Translation, saved.PropagateTranslation);
                break;
            case BoneAttribute.Rotation:
                transform.UpdateAttribute(attribute, saved.Rotation, saved.PropagateRotation);
                break;
            case BoneAttribute.Scale:
                transform.UpdateAttribute(attribute, saved.Scaling, saved.PropagateScale);
                transform.ChildScaling = saved.ChildScaling;
                transform.ChildScalingIndependent = saved.ChildScalingIndependent;
                break;
        }

        return transform;
    }

    public bool ModifyBoneTransform(string boneName, BoneTransform transform)
    {
        if (!IsEditorActive || IsEditorPaused)
            return false;

        if (!_templateManager.ModifyBoneTransform(CurrentlyEditedTemplate!, boneName, transform))
            return false;

        if (!HasChanges) //todo: safeguard, can be removed once/if this function itself is wrapped in historical edit calls
            HasChanges = true;

        return true;
    }

    /// <summary>
    /// Occurs when user starts editing a bone value, should be called before any changes are made to it for undo/redo functionality.
    /// </summary>
    public void BeginEdit()
    {
        if (!CanModifyEditor())
            return;

        _history.BeginEdit(CaptureEditorState());
    }

    /// <summary>
    /// Occurs when user finishes editing a bone value, should be called after all changes are made to it for undo/redo functionality.
    /// </summary>
    public void EndEdit()
    {
        if (!CanModifyEditor())
            return;

        _history.EndEdit(CaptureEditorState());
        RefreshHasChanges();
    }

    /// <summary>
    /// Executes a single atomic edit, recording the state before and after the edit for undo/redo functionality.
    /// </summary>
    public void ExecuteAtomicEdit(Action edit)
    {
        if (!CanModifyEditor())
            return;

        var before = CaptureEditorState();
        edit();
        var after = CaptureEditorState();
        _history.RecordEdit(before, after);
        RefreshHasChanges(after);
    }

    public bool Undo()
    {
        if (!CanModifyEditor())
            return false;

        var current = CaptureEditorState();
        if (!_history.TryUndo(current, out var target))
            return false;

        RestoreEditorState(target);
        return true;
    }

    public bool Redo()
    {
        if (!CanModifyEditor())
            return false;

        var current = CaptureEditorState();
        if (!_history.TryRedo(current, out var target))
            return false;

        RestoreEditorState(target);
        return true;
    }

    private bool CanModifyEditor()
        => IsEditorActive && !IsEditorPaused && CurrentlyEditedTemplate != null;

    private TemplateEditorSnapshot CaptureEditorState()
        => TemplateEditorSnapshot.Capture(CurrentlyEditedTemplate!.Bones);

    private void RestoreEditorState(TemplateEditorSnapshot snapshot)
    {
        var template = CurrentlyEditedTemplate!;
        foreach (var boneName in template.Bones.Keys.Except(snapshot.Bones.Keys).ToList())
            _templateManager.ModifyBoneTransform(template, boneName, new BoneTransform());

        foreach (var (boneName, transform) in snapshot.CreateTransforms())
            _templateManager.ModifyBoneTransform(template, boneName, transform);

        RefreshHasChanges(snapshot);
    }

    private void RefreshHasChanges(TemplateEditorSnapshot? current = null)
    {
        current ??= CaptureEditorState();
        HasChanges = _sessionBaseline != null && !_sessionBaseline.Equals(current);
    }

    private void OnLogin()
    {
        if (_configuration.EditorConfiguration.PreviewOnCurrentCharacter ||
            !_configuration.EditorConfiguration.PreviewCharacter.IsValid)
        {
            var localPlayer = _gameObjectService.GetCurrentPlayerActorIdentifier();
            if (!localPlayer.IsValid)
            {
                _logger.Warning("Can't retrieve local player on login");
                return;
            }

            localPlayer = localPlayer.CreatePermanent();

            if (_configuration.EditorConfiguration.PreviewCharacter != localPlayer)
            {
                _logger.Debug("Resetting editor character because automatic condition triggered in OnLogin");
                ChangeEditorCharacterInternal(localPlayer);
            }
        }
    }

    private Vector3 GetResetValueForAttribute(BoneAttribute attribute)
    {
        switch (attribute)
        {
            case BoneAttribute.Scale:
                return Vector3.One;
            default:
                return Vector3.Zero;
        }
    }
}
