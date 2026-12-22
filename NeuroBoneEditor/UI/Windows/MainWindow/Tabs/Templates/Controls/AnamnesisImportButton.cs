using NeuroBoneEditor.Anamnesis;
using NeuroBoneEditor.Armatures.Services;
using NeuroBoneEditor.Core.Data;
using NeuroBoneEditor.Features;
using NeuroBoneEditor.Features.Posing;
using NeuroBoneEditor.Templates;
using NeuroBoneEditor.Core.Helpers;
using NeuroBoneEditor.UI.Windows.Controls;
using Dalamud.Interface;
using Dalamud.Interface.ImGuiFileDialog;
using Dalamud.Interface.ImGuiNotification;
using Dalamud.Interface.Utility;
using Dalamud.Plugin.Services;

namespace NeuroBoneEditor.UI.Windows.MainWindow.Tabs.Templates.Controls;

public sealed class AnamnesisImportButton(
    TemplateManager templateManager,
    TemplateEditorManager editorManager,
    PopupSystem popupSystem,
    MessageService messageService,
    PoseFileBoneLoader poseFileBoneLoader,
    FileDialogManager fileDialogManager,
    ArmatureManager armatureManager,
    IObjectTable objects) : BaseIconButton<AwesomeIcon>
{
    private const int FirstPosingActor = 201;
    private const long LongestWait = 2000;

    private static readonly (PoseGroup Group, string Name, string Help)[] Parts =
    [
        (PoseGroup.Face, "Face", "The expression: eyes, brows, mouth, cheeks and jaw."),
        (PoseGroup.Body, "Body", "Everything from the hips to the fingers, and how the head is turned.\n\nStand still when you import. In the game the pose is added on top of every animation, so it only looks right while you stand like that.\nTurn this off if you only want an expression."),
        (PoseGroup.Hair, "Hair", "How the hair hangs. This only works for the same hairstyle."),
        (PoseGroup.EarsAndTail, "Ears + tail", "Animal ears and the tail, for characters that have them.")
    ];

    private PoseGroup _groups = PoseGroup.Face | PoseGroup.Body | PoseGroup.Hair | PoseGroup.EarsAndTail;
    private bool _sizes = true;
    private bool _ownFace;

    // The file that waits for the skeleton, which is only without edits at one moment of each frame.
    private string? _waiting;
    private long _waitingSince;
    private volatile List<BoneNode>? _nodes;

    public override AwesomeIcon Icon
        => FontAwesomeIcon.PersonFalling;

    public override bool HasTooltip
        => true;

    public override bool Enabled
        => true;

    public override void DrawTooltip()
        => Im.Text("Import a template from a pose file.\nYou can choose what to take: face, body, hair, ears, tail and sizes."u8);

    public override void OnClick()
    {
        if (editorManager.IsEditorActive)
        {
            popupSystem.ShowPopup(PopupSystem.Messages.TemplateEditorActiveWarning);
            return;
        }

        Im.Popup.Open("##PoseImport"u8);
    }

    protected override void PostDraw()
    {
        if (_waiting != null)
            FinishImport();

        using var menu = Im.Popup.Begin("##PoseImport"u8);
        if (!menu)
            return;

        NeuroStyle.Note("What to take from the pose file");
        foreach (var (group, name, help) in Parts)
        {
            var on = (_groups & group) != 0;
            if (CtrlHelper.Checkbox($"{name}##pose{group}", ref on))
                _groups ^= group;
            CtrlHelper.AddHoverText(help);
        }

        CtrlHelper.Checkbox("Sizes##posesizes", ref _sizes);
        CtrlHelper.AddHoverText("How big each bone is in the pose, for the whole character.\nTurn this off to keep your own sizes.");
        using (Im.Disabled((_groups & PoseGroup.Face) == 0))
        {
            CtrlHelper.Checkbox("Keep my face shape##poseface", ref _ownFace);
        }
        CtrlHelper.AddHoverText("Turn this on for poses made with another character, or your face takes on the shape of that one.");

        using (Im.Disabled(_groups == PoseGroup.None && !_sizes || _waiting != null))
        {
            if (!NeuroStyle.Button("Choose a pose file", "choosepose", NeuroStyle.Selected, new Vector2(200f * ImGuiHelpers.GlobalScale, 0)))
                return;
        }

        Im.Popup.CloseCurrent();
        fileDialogManager.OpenFileDialog("Import Pose File", ".pose", (chosen, paths) =>
        {
            if (chosen && paths.FirstOrDefault() is { } path)
                StartImport(path);
        }, 1, null, true);
    }

    private void StartImport(string path)
    {
        _nodes = null;
        if (_groups == PoseGroup.None)
        {
            Create(path, null);
            return;
        }

        (_waiting, _waitingSince) = (path, Environment.TickCount64);
        armatureManager.BeforeEdits(() =>
        {
            // In group pose the character on screen is another one than the one standing in the world.
            var nodes = new List<BoneNode>();
            if ((objects[FirstPosingActor] ?? objects.LocalPlayer) is { } actor && BoneSkeletonReader.Read(actor.Address, nodes))
                _nodes = nodes;
        });
    }

    private void FinishImport()
    {
        if (_nodes is { } nodes)
        {
            var path = _waiting!;
            (_waiting, _nodes) = (null, null);
            Create(path, nodes);
        }
        else if (Environment.TickCount64 - _waitingSince > LongestWait)
        {
            _waiting = null;
            messageService.NotificationMessage("Could not find your character, which is needed for a pose. Log in first, or only take the sizes.", NotificationType.Error);
        }
    }

    private void Create(string path, List<BoneNode>? nodes)
    {
        try
        {
            var bones = _sizes ? poseFileBoneLoader.LoadBoneTransformsFromFile(path) ?? [] : [];
            if (nodes != null)
            {
                foreach (var (name, edit) in PoseImport.ToEdits(nodes, PoseImport.Read(File.ReadAllText(path)), GroupOf, _groups, !_ownFace))
                {
                    if (!bones.TryGetValue(name, out var bone))
                        bones[name] = bone = new BoneTransform();
                    (bone.Translation, bone.Rotation) = (edit.Translation, edit.Rotation);
                    bone.PropagateTranslation = bone.PropagateRotation = edit.Propagate;
                }
            }

            // Some files say 0 for sizes they do not know, and that would make the bone disappear.
            foreach (var bone in bones.Values.Where(b => MathF.Min(b.Scaling.X, MathF.Min(b.Scaling.Y, b.Scaling.Z)) < 0.001f))
                bone.Scaling = Vector3.One;

            bones = bones.Where(b => b.Value.IsEdited()).ToDictionary(b => b.Key, b => b.Value);
            if (bones.Count == 0)
            {
                messageService.NotificationMessage("There is nothing to import: this pose file changes none of the parts you ticked.", NotificationType.Error);
                return;
            }

            var template = templateManager.Create(Path.GetFileNameWithoutExtension(path), bones, false);
            templateManager.SetSource(template, DataSource.PoseImport);
        }
        catch (Exception ex)
        {
            Logger.GlobalPluginLogger.Error($"Could not import a pose file: {ex}");
            messageService.NotificationMessage($"Could not read the pose file '{Path.GetFileName(path)}'.", NotificationType.Error);
        }
    }

    /// <summary>Clothing bones are left out: they belong to the outfit and swing around by themselves.</summary>
    private static PoseGroup GroupOf(string bone)
        => BoneEditorPanel.BoneCategory(bone) switch
        {
            "Face" or "Eyes" or "Cheeks" or "Lips" or "Jaw" when bone != "j_kao" => PoseGroup.Face,
            "Hair" => PoseGroup.Hair,
            "Ears" or "Tail" => PoseGroup.EarsAndTail,
            "Clothes" or "Other" => PoseGroup.None,
            _ => PoseGroup.Body
        };
}
