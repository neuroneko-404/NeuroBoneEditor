using NeuroBoneEditor.Configuration.Data;
using NeuroBoneEditor.Core.Data;
using NeuroBoneEditor.Core.Helpers;
using NeuroBoneEditor.GameData.Extensions;
using NeuroBoneEditor.Profiles;
using NeuroBoneEditor.Profiles.Data;
using NeuroBoneEditor.Templates;
using NeuroBoneEditor.Templates.Events;
using NeuroBoneEditor.UI.Windows.Controls;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Penumbra.GameData.Actors;

namespace NeuroBoneEditor.UI.Windows.MainWindow.Tabs.Profiles;

/// <summary>The page of the selected profile.</summary>
public class ProfilePanel : IPanel
{
    // private readonly ProfileFileSystemSelector _selector;
    private readonly ProfileFileSystem _fileSystem;
    private readonly ProfileManager _manager;
    private readonly PluginConfiguration _configuration;
    private readonly TemplateCombo _templateCombo;
    private readonly TemplateEditorManager _templateEditorManager;
    private readonly ActorAssignmentUi _actorAssignmentUi;
    private readonly ActorManager _actorManager;
    private readonly TemplateEditorEvent _templateEditorEvent;
    private readonly PopupSystem _popupSystem;
    private readonly Logger _logger;
    private readonly MultiProfilePanel _multiProfilePanel;

    private readonly ProfileHeader _header;
    private readonly Templates.BoneEditorPanel _body;

    private string? _newName;
    private int? _newPriority;
    private Profile? _changedProfile;

    private Action? _endAction;

    private int _dragIndex = -1;

    public ReadOnlySpan<byte> Id
        => "ProfilePanel"u8;

    public bool Collapsed
        => false;

    public ProfilePanel(
        ProfileFileSystem fileSystem,
        ProfileManager manager,
        PluginConfiguration configuration,
        TemplateCombo templateCombo,
        TemplateEditorManager templateEditorManager,
        ActorAssignmentUi actorAssignmentUi,
        ActorManager actorManager,
        TemplateEditorEvent templateEditorEvent,
        PopupSystem popupSystem,
        Logger logger,
        MultiProfilePanel multiProfilePanel,
        ProfileHeader header,
        Templates.BoneEditorPanel body)
    {
        (_header, _body) = (header, body);
        _fileSystem = fileSystem;
        _manager = manager;
        _configuration = configuration;
        _templateCombo = templateCombo;
        _templateEditorManager = templateEditorManager;
        _actorAssignmentUi = actorAssignmentUi;
        _actorManager = actorManager;
        _templateEditorEvent = templateEditorEvent;
        _popupSystem = popupSystem;
        _logger = logger;
        _multiProfilePanel = multiProfilePanel;
    }

    private Profile Selection
        => (Profile)_fileSystem.Selection.Selection!.Value;

    public void Draw()
    {
        if (_fileSystem.Selection.OrderedNodes.Count > 1)
        {
            _multiProfilePanel.Draw();
            return;
        }

        DrawPanel();
    }

    private void DrawPanel()
    {
        if (_fileSystem.Selection.Selection is null)
        {
            NeuroStyle.HeaderButtons(_header, NeuroStyle.TallButton);
            Im.Line.New();
            Im.TextWrapped("Pick a profile on the left, or press + below the list to make one."u8);
            return;
        }

        using var style = Im.Style.Push(ImStyleSingle.FrameRounding, 6f * ImGuiHelpers.GlobalScale)
            .Push(ImStyleDouble.ButtonTextAlign, new Vector2(0.5f, 0.5f));

        DrawBasicSettings();
        DrawStatus();

        // What you choose on the left, and what that looks like next to it. In a narrow window only the choices.
        var room = Im.ContentRegion.Available;
        var choices = NeuroStyle.RoomFor(44, 360f);
        if (room.X >= 1.7f * choices)
        {
            using (var left = Im.Child.Begin("profilechoices"u8, new Vector2(MathF.Max(choices, room.X * 0.46f), room.Y), false))
            {
                if (left)
                    DrawChoices();
            }

            Im.Line.Same();
            using var group = Im.Group();
            _body.DrawPreview(Selection.Templates.Where(t => !Selection.DisabledTemplates.Contains(t.UniqueId)), "How this profile looks on you. Drag to turn, scroll to zoom.", ruler: true);
        }
        else
        {
            DrawChoices();
        }

        // Changes to the lists wait until nothing goes through them anymore.
        _endAction?.Invoke();
        _endAction = null;
    }

    private void DrawChoices()
    {
        using var disabled = Im.Disabled(Selection.IsWriteProtected);
        DrawTemplates();
        DrawWearers();
    }

    private void DrawTemplates()
    {
        NeuroStyle.Section("Templates", string.Empty, NeuroStyle.Selected);
        if (Selection.Templates.Count == 0)
            NeuroStyle.Note("Which templates does this profile use? Pick the first one here.");
        else if (Selection.Templates.Count > 1)
            NeuroStyle.Note("If two change the same bone, the lower one wins. Drag a number to move it.");
        DrawTemplateArea();
    }

    private void DrawWearers()
    {
        NeuroStyle.Section("Who wears it", string.Empty, NeuroStyle.Choice);
        if (_manager.DefaultProfile != Selection && _manager.DefaultLocalPlayerProfile != Selection)
        {
            if (Selection.Characters.Count == 0)
                NeuroStyle.Note("No characters yet. Add yours here.");
            DrawCharacters();
            DrawAddCharacters();
            Im.Line.Spacing();
            NeuroStyle.Note("Or give it to all of them at once:");
        }
        else
        {
            NeuroStyle.Note("The pink button decides who wears it. Click it again to pick single characters.");
        }

        DrawEveryoneToggles();
    }

    /// <summary>One line that says whether this profile does something now, and if not, what is missing.</summary>
    private void DrawStatus()
    {
        if (IsEditing)
            return;

        if (Selection.IsWriteProtected)
            NeuroStyle.Note("This profile is locked. Unlock it with the lock at the top right to change it.");

        if (Selection.Templates.Count == 0)
        {
            NeuroStyle.Note("This profile does nothing yet: it has no template.");
            return;
        }

        if (Selection.Characters.Count == 0 && _manager.DefaultProfile != Selection && _manager.DefaultLocalPlayerProfile != Selection)
        {
            NeuroStyle.Note("This profile does nothing yet: nobody wears it.");
            return;
        }

        if (!Selection.Enabled)
        {
            NeuroStyle.Note("Nobody sees this now. Press the button above to turn it on.");
            return;
        }

        var me = _actorManager.GetCurrentPlayer();
        var mine = me.IsValid ? _manager.GetEnabledProfilesByActor(me).FirstOrDefault() : null;
        if (mine == Selection)
        {
            using var color = Im.Color.Push(ImGuiColor.Text, NeuroStyle.View);
            Im.TextWrapped("You are wearing this now."u8);
        }
        else
        {
            NeuroStyle.Note(!me.IsValid ? "This profile is on."
                : mine == null || mine.IsTemporary ? "This profile is on, but not on the character you are playing."
                : $"This profile is on, but the character you are playing uses \"{NameOf(mine)}\".");
        }
    }

    private bool IsEditing
        => _templateEditorManager.IsEditorActive || _templateEditorManager.IsEditorPaused;

    private void DrawBasicSettings()
    {
        var scale = ImGuiHelpers.GlobalScale;
        var enabled = Selection.Enabled;
        NeuroStyle.HeaderButtons(_header, NeuroStyle.TallButton);
        using (Im.Disabled(IsEditing))
        {
            if (NeuroStyle.Button(enabled ? "Profile is ON" : "Profile is OFF", "enabled", enabled ? NeuroStyle.Selected : NeuroStyle.Choice,
                    new Vector2(150f * scale, NeuroStyle.TallButton)))
                _manager.SetEnabled(Selection, !enabled);
        }

        Im.Tooltip.OnHover("Click to turn this profile on or off.");
        Im.Line.Same();
        using (Im.Group())
        {
            // The same height as the big button next to it.
            using var taller = Im.Style.Push(ImStyleDouble.FramePadding, Im.Style.FramePadding + new Vector2(0, (NeuroStyle.TallButton - Im.Style.FrameHeight) * 0.5f));
            var priorityWidth = 90f * scale;
            var labelWidth = Im.Font.CalculateSize("Priority"u8).X;
            DrawProfileNameControl(MathF.Max(100f * scale, Im.ContentRegion.Available.X - priorityWidth - labelWidth - 2 * Im.Style.ItemSpacing.X));
            Im.Line.Same();
            Im.Cursor.FrameAlign();
            Im.Text("Priority"u8);
            Im.Tooltip.OnHover(PriorityHelp);
            Im.Line.Same();
            DrawPriorityControl(priorityWidth);
        }

        if (IsEditing)
        {
            using var color = ImGuiColor.Text.Push(Constants.Colors.Warning);
            Im.TextWrapped("You are editing bones right now. Press Finish bone editing in the NeuroTemplates tab to turn profiles on or off."u8);
        }
    }

    private void DrawProfileNameControl(float width)
    {
        using var disabled = Im.Disabled(Selection.IsWriteProtected);
        var name = _newName ?? Selection.Name;
        Im.Item.SetNextWidth(width);

        if (!_configuration.UISettings.IncognitoMode)
        {
            if (Im.Input.Text("##ProfileName"u8, ref name, "Profile name..."u8, maxLength: 128))
            {
                _newName = name;
                _changedProfile = Selection;
            }

            if (Im.Item.DeactivatedAfterEdit && _changedProfile != null)
            {
                _manager.Rename(_changedProfile, name);
                _newName = null;
                _changedProfile = null;
            }
        }
        else
        {
            Im.Cursor.FrameAlign();
            Im.Text(Selection.Incognito);
        }
    }

    private const string PriorityHelp =
        "If several profiles change the same character, the one with the highest number is used.";

    private void DrawPriorityControl(float width)
    {
        using var disabled = Im.Disabled(Selection.IsWriteProtected);
        var priority = _newPriority ?? Selection.Priority;

        Im.Item.SetNextWidth(width);
        if (Im.Input.Scalar("##Priority"u8, ref priority, "%d"u8, 0, 0))
        {
            _newPriority = priority;
            _changedProfile = Selection;
        }

        if (Im.Item.DeactivatedAfterEdit && _changedProfile != null)
        {
            _manager.SetPriority(_changedProfile, priority);
            _newPriority = null;
            _changedProfile = null;
        }

        Im.Tooltip.OnHover(PriorityHelp);
    }

    private void ExportToClipboard()
    {
        try
        {
            Im.Clipboard.Set(Base64Helper.ExportProfileToBase64(Selection));
            _popupSystem.ShowPopup(PopupSystem.Messages.ClipboardDataNotLongTerm);
        }
        catch (Exception ex)
        {
            _logger.Error($"Could not copy data from profile {Selection.UniqueId} to clipboard: {ex}");
            _popupSystem.ShowPopup(PopupSystem.Messages.ActionError);
        }
    }

    private void DrawEveryoneToggles()
    {
        // Next to each other only if both texts fit.
        var room = Im.ContentRegion.Available.X;
        var half = MathF.Floor((room - Im.Style.ItemSpacing.X) * 0.5f);
        var together = half >= NeuroStyle.RoomFor(30, 0f);
        var width = new Vector2(MathF.Max(together ? half : room, 1f), NeuroStyle.TallButton);
        var mine = _manager.DefaultLocalPlayerProfile;
        if (DrawEveryoneToggle("Every character I log in with", "everyMine", mine, width,
                "Uses this profile on whichever character you are playing. Only one profile can do this."))
            _manager.SetDefaultLocalPlayerProfile(mine == Selection ? null : Selection);

        if (together)
            Im.Line.Same();
        var all = _manager.DefaultProfile;
        if (DrawEveryoneToggle("All players and retainers", "everyPlayer", all, width,
                "Uses this profile on every player and retainer that has no profile of their own. Only one profile can do this."))
            _manager.SetDefaultProfile(all == Selection ? null : Selection);
    }

    /// <summary>A switch that only one profile can have on. It can be changed while this profile and the one that has it are both off.</summary>
    private bool DrawEveryoneToggle(string label, string id, Profile? holder, Vector2 size, string help)
    {
        var blocker = Selection.Enabled ? "this profile" : holder is { Enabled: true } ? $"the profile \"{NameOf(holder)}\"" : null;
        bool clicked;
        using (Im.Disabled(blocker != null))
            clicked = NeuroStyle.Button(label, id, holder == Selection ? NeuroStyle.Selected : NeuroStyle.Choice, size);

        Im.Tooltip.OnHover(blocker == null ? help : $"{help}\n\nTurn {blocker} off first to change this.", HoveredFlags.AllowWhenDisabled);
        return clicked;
    }

    private string NameOf(Profile profile)
        => _configuration.UISettings.IncognitoMode ? profile.Incognito : profile.Name;

    private bool RemoveButton(string what)
    {
        var keyValid = _configuration.UISettings.MayDelete();
        var help = keyValid ? $"Remove this {what} from the profile." : $"Remove this {what} from the profile.\nHold {_configuration.UISettings.DeleteModifier} to remove.";
        return UiHelpers.DrawIconButton(FontAwesomeIcon.Trash, new Vector2(Im.Style.FrameHeight), help, !keyValid);
    }

    private void DrawCharacters()
    {
        for (var i = 0; i < Selection.Characters.Count; i++)
        {
            var character = Selection.Characters[i];
            using var id = Im.Id.Push(i);
            if (RemoveButton("character"))
                _endAction = () => _manager.DeleteCharacter(Selection, character);

            Im.Line.Same();
            Im.Cursor.FrameAlign();
            Im.Text(!_configuration.UISettings.IncognitoMode ? $"{character.ToNameWithoutOwnerName()}{character.TypeToString()}" : "Incognito");
            DrawCharacterState(character);
        }
    }

    /// <summary>Says in words whether the character really gets this profile.</summary>
    private void DrawCharacterState(ActorIdentifier character)
    {
        if (!Selection.Enabled)
            return;

        var active = _manager.GetEnabledProfilesByActor(character).ToList();
        if (active.Count == 0)
            return;

        Im.Line.Same();
        if (active.Any(p => p.IsTemporary))
        {
            using var color = ImGuiColor.Text.Push(Constants.Colors.Error);
            Im.TextWrapped("- another plugin is changing this character, so this profile is not used"u8);
        }
        else if (active[0] == Selection)
        {
            using var color = Im.Color.Push(ImGuiColor.Text, NeuroStyle.View);
            Im.Text("- in use"u8);
        }
        else
        {
            using var color = ImGuiColor.Text.Push(Constants.Colors.Warning);
            Im.TextWrapped(active[0] == _templateEditorManager.EditorProfile
                ? "- showing the bone editor's preview right now"
                : $"- uses \"{NameOf(active[0])}\" instead, as it goes first");
        }
    }

    private void AddButton(string label, string id, bool possible, ActorIdentifier character, string why)
    {
        var added = possible && Selection.Characters.Contains(character);
        using (Im.Disabled(!possible || added))
        {
            if (NeuroStyle.Button(label, id, NeuroStyle.View, new Vector2(0, NeuroStyle.TallButton)))
                _endAction = () => _manager.AddCharacter(Selection, character);
        }

        if (!possible || added)
            Im.Tooltip.OnHover(added ? "Already in the list." : why, HoveredFlags.AllowWhenDisabled);
    }

    private void DrawAddCharacters()
    {
        Im.Line.Spacing();
        var currentPlayer = _actorManager.GetCurrentPlayer().CreatePermanent();
        // Only while there is something to add.
        if (!currentPlayer.IsValid || !Selection.Characters.Contains(currentPlayer))
        {
            AddButton("+ Add my character", "addMine", currentPlayer.IsValid, currentPlayer, "You are not logged in on a character.");
            Im.Line.Same();
        }

        if (NeuroStyle.Button("+ Add someone else", "addother", NeuroStyle.View, new Vector2(0, NeuroStyle.TallButton)))
            Im.Popup.Open("##addother"u8);
        DrawAddSomeoneElse();
    }

    private void DrawAddSomeoneElse()
    {
        Im.Window.SetNextSize(new Vector2(MathF.Min(NeuroStyle.RoomFor(64, 520f), Im.Window.Viewport.Size.X * 0.9f), 0), Condition.Always);
        using var popup = Im.Popup.Begin("##addother"u8);
        if (!popup)
            return;

        const string typeName = "Type the full name first.";
        var width = (Im.ContentRegion.Available.X - Im.Style.ItemSpacing.X) * 0.5f;
        NeuroStyle.Note("Players, retainers and mannequins");
        _actorAssignmentUi.DrawWorldCombo(width);
        Im.Line.Same();
        _actorAssignmentUi.DrawPlayerInput(width);
        AddButton("+ Player", "addPlayer", _actorAssignmentUi.CanSetPlayer, _actorAssignmentUi.PlayerIdentifier, typeName);
        Im.Line.Same();
        AddButton("+ Retainer", "addRetainer", _actorAssignmentUi.CanSetRetainer, _actorAssignmentUi.RetainerIdentifier, typeName);
        Im.Line.Same();
        AddButton("+ Mannequin", "addMannequin", _actorAssignmentUi.CanSetMannequin, _actorAssignmentUi.MannequinIdentifier, typeName);

        Im.Line.Spacing();
        NeuroStyle.Note("Monsters, NPCs, minions, mounts and accessories");
        _actorAssignmentUi.DrawObjectKindCombo(width);
        Im.Line.Same();
        _actorAssignmentUi.DrawNpcInput(width);
        AddButton("+ This one", "addNpc", _actorAssignmentUi.CanSetNpc, _actorAssignmentUi.NpcIdentifier, "Pick one from the list first.");
    }

    private void DrawTemplateArea()
    {
        var editWidth = Im.Font.CalculateSize("Edit bones"u8).X + 2 * Im.Style.FramePadding.X;
        using (var table = Im.Table.Begin("TemplateTable"u8, 5, TableFlags.SizingFixedFit))
        {
            if (!table)
                return;

            table.SetupColumn("##Enabled"u8, TableColumnFlags.WidthFixed, Im.Style.FrameHeight);
            table.SetupColumn("##Index"u8, TableColumnFlags.WidthFixed, 30 * ImGuiHelpers.GlobalScale);
            table.SetupColumn("##Template"u8, TableColumnFlags.WidthStretch);
            table.SetupColumn("##editbtn"u8, TableColumnFlags.WidthFixed, editWidth);
            table.SetupColumn("##del"u8, TableColumnFlags.WidthFixed, Im.Style.FrameHeight);

            for (var i = 0; i < Selection.Templates.Count; i++)
            {
                var template = Selection.Templates[i];
                var index = i;
                using var id = Im.Id.Push(i);
                table.NextColumn();
                var enabled = !Selection.DisabledTemplates.Contains(template.UniqueId);
                if (Im.Checkbox("##EnableCheckbox"u8, ref enabled))
                    _endAction = () => _manager.ToggleTemplate(Selection, index);
                UiHelpers.DrawHoverTooltip("Whether this template is used.");

                table.NextColumn();
                Im.Cursor.FrameAlign();
                Im.Selectable($"#{index + 1:D2}");
                DrawDragDrop(Selection, index);

                table.NextColumn();
                _templateCombo.Draw(Selection, template, index);
                DrawDragDrop(Selection, index);

                table.NextColumn();
                using (Im.Disabled(_templateEditorManager.IsEditorActive || template.IsWriteProtected))
                {
                    if (NeuroStyle.Button("Edit bones", "edit", NeuroStyle.View, new Vector2(editWidth, 0)))
                        _templateEditorEvent.Invoke(new TemplateEditorEvent.Arguments(TemplateEditorEvent.Type.EditorEnableRequested, template));
                }

                Im.Tooltip.OnHover(_templateEditorManager.IsEditorActive ? "You are already editing bones. Finish that first in the NeuroTemplates tab."
                    : template.IsWriteProtected ? "This template is locked."
                    : "Open this template in the bone editor.", HoveredFlags.AllowWhenDisabled);

                table.NextColumn();
                if (RemoveButton("template"))
                    _endAction = () => _manager.DeleteTemplate(Selection, index);
            }
        }

        // Outside the table, so the picker is as wide as the whole column.
        _templateCombo.Draw(Selection, null, -1);
        Im.Tooltip.OnHover("Pick a template here to add it to the profile.");
    }

    private void DrawDragDrop(Profile profile, int index)
    {
        const string dragDropLabel = "TemplateDragDrop";
        using (var target = Im.DragDrop.Target())
        {
            if (target.Success && UiHelpers.IsDragDropPayload(dragDropLabel))
            {
                if (_dragIndex >= 0)
                {
                    var idx = _dragIndex;
                    _endAction = () => _manager.MoveTemplate(profile, idx, index);
                }

                _dragIndex = -1;
            }
        }

        using (var source = Im.DragDrop.Source())
        {
            if (source)
            {
                Im.Text($"Moving template #{index + 1:D2}...");
                if (source.SetPayload("TemplateDragDrop"u8))
                {
                    _dragIndex = index;
                }
            }
        }
    }
}
