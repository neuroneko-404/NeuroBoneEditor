using NeuroBoneEditor.Armatures.Data;
using NeuroBoneEditor.Configuration.Data;
using NeuroBoneEditor.Core.Data;
using NeuroBoneEditor.Core.Helpers;
using NeuroBoneEditor.Game.Services;
using NeuroBoneEditor.GameData.Extensions;
using NeuroBoneEditor.Templates;
using NeuroBoneEditor.Templates.Data;
using NeuroBoneEditor.UI.Windows.Controls;
using Dalamud.Interface;
using Dalamud.Interface.Utility;

namespace NeuroBoneEditor.UI.Windows.MainWindow.Tabs.Templates;

/// <summary>The bone editor: this file has the character, position / rotation / scale, and precision.</summary>
public partial class BoneEditorPanel
{
    /// <summary>Goes on behind the last button, or on the next line when the window is too narrow for one more.</summary>
    private static void SameLineIfRoom(float width)
    {
        Im.Line.Same();
        if (Im.ContentRegion.Available.X < width)
            Im.Line.New();
    }

    private bool DrawEditorHeader()
    {
        DrawPreviewCharacter();
        return DrawEditorModes();
    }

    private void DrawPreviewCharacter()
    {
        string characterText = null!;

        if (_configuration.UISettings.IncognitoMode)
            characterText = "Previewing on: incognito active";
        else
            characterText = _editorManager.Character.IsValid ? $"Previewing on: {(_editorManager.Character.Type == Penumbra.GameData.Enums.IdentifierType.Owned ?
            _editorManager.Character.ToNameWithoutOwnerName() : _editorManager.Character.ToString())}" : "No valid character selected";

        UiHelpers.DrawIcon(FontAwesomeIcon.User);
        Im.Line.Same();
        Im.Text(characterText);

        Im.Separator();

        bool isShouldDraw;
        using (Im.Color.Push(ImGuiColor.Header, new Vector4(0f, 0f, 0f, 0.28f))
                   .Push(ImGuiColor.HeaderHovered, NeuroStyle.Choice with { W = 0.14f })
                   .Push(ImGuiColor.HeaderActive, NeuroStyle.Choice with { W = 0.25f }))
            isShouldDraw = Im.Tree.Header("Change preview character"u8);

        if (isShouldDraw)
        {
            var previewOnCurrent = _configuration.EditorConfiguration.PreviewOnCurrentCharacter;
            if (Im.Checkbox("Always start on my current character"u8, ref previewOnCurrent))
            {
                _configuration.EditorConfiguration.PreviewOnCurrentCharacter = previewOnCurrent;
                _configuration.Save();
            }
            CtrlHelper.AddHoverText("On: editing always starts on the character you are playing.\nOff: it starts on the character you picked here last time.\nLeave this on if unsure.");

            var width = new Vector2(Im.ContentRegion.Available.X - Im.Font.CalculateSize("Limit to my creatures"u8).X - 68, 0);

            using (var disabled = Im.Disabled(!IsEditorActive || IsEditorPaused))
            {
                if (!_configuration.UISettings.IncognitoMode)
                {
                    _actorAssignmentUi.DrawWorldCombo(width.X / 2);
                    Im.Line.Same();
                    _actorAssignmentUi.DrawPlayerInput(width.X / 2);

                    var buttonWidth = new Vector2(NeuroStyle.RoomFor("Apply to current character".Length, 165f), 0);

                    if (UiHelpers.DrawDisabledButton("Apply to player character", buttonWidth, "Shows your edits on the player you entered above.\nThis is only to look at while editing.", !_actorAssignmentUi.CanSetPlayer))
                        _editorManager.ChangeEditorCharacter(_actorAssignmentUi.PlayerIdentifier);

                    SameLineIfRoom(buttonWidth.X);

                    if (UiHelpers.DrawDisabledButton("Apply to retainer", buttonWidth, "Shows your edits on the retainer whose name you entered above.\nThis is only to look at while editing.", !_actorAssignmentUi.CanSetRetainer))
                        _editorManager.ChangeEditorCharacter(_actorAssignmentUi.RetainerIdentifier);

                    SameLineIfRoom(buttonWidth.X);

                    if (UiHelpers.DrawDisabledButton("Apply to mannequin", buttonWidth, "Shows your edits on the mannequin whose name you entered above.\nThis is only to look at while editing.", !_actorAssignmentUi.CanSetMannequin))
                        _editorManager.ChangeEditorCharacter(_actorAssignmentUi.MannequinIdentifier);

                    var currentPlayer = _gameObjectService.GetCurrentPlayerActorIdentifier().CreatePermanent();
                    if (UiHelpers.DrawDisabledButton("Apply to current character", buttonWidth, "Shows your edits on the character you are playing now.\nPress this to get back to yourself.", !currentPlayer.IsValid))
                        _editorManager.ChangeEditorCharacter(currentPlayer);

                    Im.Separator();

                    _actorAssignmentUi.DrawObjectKindCombo(width.X / 2);
                    Im.Line.Same();
                    _actorAssignmentUi.DrawNpcInput(width.X / 2);

                    if (UiHelpers.DrawDisabledButton("Apply to selected NPC", buttonWidth, "Shows your edits on the NPC you picked above. NPCs are characters that no player controls, like pets and mounts.\nThis is only to look at while editing.", !_actorAssignmentUi.CanSetNpc))
                        _editorManager.ChangeEditorCharacter(_actorAssignmentUi.NpcIdentifier);
                }
                else
                    Im.Text("Incognito active"u8);
            }
        }

        Im.Separator();
    }

    private bool DrawEditorModes()
    {
        using (var table = Im.Table.Begin("BoneEditorMenu"u8, 2))
        {
            if (!table)
                return false;

            table.SetupColumn("Attributes"u8, TableColumnFlags.WidthFixed);
            table.SetupColumn("Space"u8, TableColumnFlags.WidthStretch);

            Im.Table.NextRow();
            Im.Table.NextColumn();

            var modeChanged = false;
            if (NeuroStyle.Button("Position", "attributePosition", _editingAttribute == BoneAttribute.Position ? NeuroStyle.Selected : NeuroStyle.Choice, Vector2.Zero))
            {
                _editingAttribute = BoneAttribute.Position;
                modeChanged = true;
            }
            CtrlHelper.AddHoverText("Moves a bone to another place. 0 is the normal place.\nUse small steps, as too much can make the body look broken.\nIf you only want something bigger or smaller, use Scale.");

            Im.Line.Same();
            if (NeuroStyle.Button("Rotation", "attributeRotation", _editingAttribute == BoneAttribute.Rotation ? NeuroStyle.Selected : NeuroStyle.Choice, Vector2.Zero))
            {
                _editingAttribute = BoneAttribute.Rotation;
                modeChanged = true;
            }
            CtrlHelper.AddHoverText("Turns a bone. 0 is the normal direction.\nThis is added on top of every animation, so a big turn can look odd when your character moves.");

            Im.Line.Same();
            if (NeuroStyle.Button("Scale", "attributeScale", _editingAttribute == BoneAttribute.Scale ? NeuroStyle.Selected : NeuroStyle.Choice, Vector2.Zero))
            {
                _editingAttribute = BoneAttribute.Scale;
                modeChanged = true;
            }
            CtrlHelper.AddHoverText("Makes a bone bigger or smaller. 1 is the normal size.\nThe best one to start with if you want to change body shape.");

            // The creator has no list to search in.
            if (!_creatorView)
            {
                Im.Line.Same();
                Im.Item.SetNextWidth(200 * ImGuiHelpers.GlobalScale);
                Im.Input.Text("##BoneSearch"u8, ref _boneSearch, "Search bones..."u8, maxLength: 64);
                CtrlHelper.AddHoverText("Type a part of a name, like arm, to see only the bones with that in their name.\nEmpty the box to see all of them again.");
            }

            if (modeChanged)
            {
                _configuration.EditorConfiguration.EditorMode = _editingAttribute;
                _configuration.Save();
            }

            using (var disabled = Im.Disabled(!_isUnlocked))
            {
                Im.Line.Same();
                if (CtrlHelper.Checkbox("Show Live Bones", ref _isShowLiveBones))
                {
                    _configuration.EditorConfiguration.ShowLiveBones = _isShowLiveBones;
                    _configuration.Save();
                }
                CtrlHelper.AddHoverText("For the Classic Table.\nOn: lists every bone your character has.\nOff: lists only the bones you already changed.\nLeave this on if you want to change something new.");

                Im.Line.Same();
                using (var disabledMirrorMode = Im.Disabled(!_isShowLiveBones))
                {
                    if (CtrlHelper.Checkbox("Mirror Mode", ref _isMirrorModeEnabled))
                    {
                        _configuration.EditorConfiguration.BoneMirroringEnabled = _isMirrorModeEnabled;
                        _configuration.Save();
                    }
                    CtrlHelper.AddHoverText("The same as Mirror at the top: what you change on one side also happens on the other side.\nTurn this off to change only one arm, leg or eye.");
                }
            }

            Im.Table.NextColumn();

            DrawPrecision();
        }

        return true;
    }

    private void DrawPrecision()
    {
        if (Im.Slider("##Precision"u8, ref _precision, $"{_precision} Place{(_precision == 1 ? string.Empty : "s")}", 0, 6))
        {
            _configuration.EditorConfiguration.EditorValuesPrecision = _precision;
            _configuration.Save();
        }
        CtrlHelper.AddHoverText("How many digits you see after the dot in the numbers, for example 1.250 with 3.\nLeave it at 3 if unsure.");
    }
}
