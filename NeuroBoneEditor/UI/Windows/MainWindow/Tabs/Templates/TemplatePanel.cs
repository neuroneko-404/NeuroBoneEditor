using NeuroBoneEditor.UI.Windows.Controls;
using NeuroBoneEditor.Configuration.Data;
using NeuroBoneEditor.Profiles;
using NeuroBoneEditor.Templates;
using NeuroBoneEditor.Templates.Data;
using NeuroBoneEditor.Templates.Events;
using Dalamud.Interface.Utility;

namespace NeuroBoneEditor.UI.Windows.MainWindow.Tabs.Templates;

public class TemplatePanel : IPanel, IDisposable
{
    private readonly TemplateFileSystem _fileSystem;
    private readonly TemplateManager _manager;
    private readonly BoneEditorPanel _boneEditor;
    private readonly PluginConfiguration _configuration;
    private readonly MultiTemplatePanel _multiTemplatePanel;
    private readonly FrameworkManager _frameworkManager;
    private readonly ProfileManager _profileManager;

    private readonly TemplateEditorEvent _editorEvent;

    private string? _newName;
    private Template? _changedTemplate;

    /// <summary>
    /// Set to true if we received OnEditorEvent EditorEnableRequested and waiting for selector value to be changed.
    /// </summary>
    private bool _isEditorEnablePending = false;

    public ReadOnlySpan<byte> Id
        => "TemplatePanel"u8;

    public TemplatePanel(
        TemplateFileSystem fileSystem,
        TemplateManager manager,
        BoneEditorPanel boneEditor,
        PluginConfiguration configuration,
        TemplateEditorEvent editorEvent,
        MultiTemplatePanel multiTemplatePanel,
        FrameworkManager frameworkManager,
        ProfileManager profileManager)
    {
        _fileSystem = fileSystem;
        _manager = manager;
        _boneEditor = boneEditor;
        _configuration = configuration;
        _multiTemplatePanel = multiTemplatePanel;
        _frameworkManager = frameworkManager;
        _profileManager = profileManager;

        _editorEvent = editorEvent;

        _editorEvent.Subscribe(OnEditorEvent, TemplateEditorEvent.Priority.TemplatePanel);

        fileSystem.Selection.Changed += SelectorSelectionChanged;
    }

    private static float EditorButtonWidth
        => 180 * ImGuiHelpers.GlobalScale;

    private Template Selection
        => (Template)_fileSystem.Selection.Selection!.Value;

    public void Draw()
    {
        if (_fileSystem.Selection.OrderedNodes.Count > 1)
        {
            _multiTemplatePanel.Draw();
            return;
        }

        DrawPanel();
    }

    public void Dispose()
    {
        _editorEvent.Unsubscribe(OnEditorEvent);
        _fileSystem.Selection.Changed -= SelectorSelectionChanged;
    }

    private void DrawPanel()
    {
        if (_fileSystem.Selection.Selection is null)
        {
            Im.TextWrapped("Pick a template on the left, or press + below the list to make one."u8);
            Im.Line.Spacing();
            NeuroStyle.Note("A template is a body shape. To wear it, put it in a profile in the NeuroProfiles tab.");
            return;
        }

        using (var disabled = Im.Disabled(Selection.IsWriteProtected && !_boneEditor.IsEditorActive))
        {
            DrawBasicSettings();
        }

        if (!_boneEditor.IsEditorActive && Selection.IsWriteProtected)
            NeuroStyle.Note("This template is locked. Unlock it with the lock at the top right to change it.");
        else if (!_boneEditor.IsEditorActive && !_configuration.PluginEnabled)
            NeuroStyle.Note("The plugin is turned off. Turn it on in the settings, the cogwheel at the top right.");

        _boneEditor.Draw();
        if (!_boneEditor.IsEditorActive && _boneEditor.IsCreatorView)
            DrawOverview();
    }

    /// <summary>What is in this template and who uses it, to see before editing.</summary>
    private void DrawOverview()
    {
        var changed = Selection.Bones.Values.Count(b => b.IsEdited());
        NeuroStyle.Section("What it changes", string.Empty, NeuroStyle.Selected);
        NeuroStyle.Note(changed switch
        {
            0 => "Nothing yet. Pick a part of the body to start.",
            1 => "1 bone. Pick a part of the body to edit it.",
            _ => $"{changed} bones. Pick a part of the body to edit it."
        });
        var start = false;
        using (Im.Disabled(!CanToggleEditor().isEditorAllowed))
            start = _boneEditor.DrawPartChoice(Selection);

        NeuroStyle.Section("Used by", string.Empty, NeuroStyle.Choice);
        var profiles = _profileManager.Profiles.Where(p => p.Templates.Contains(Selection)).ToList();
        if (profiles.Count == 0)
            NeuroStyle.Note("No profile yet. To wear it, add it to a profile in the NeuroProfiles tab.");
        const int most = 10;
        foreach (var profile in profiles.Take(most))
        {
            Im.Text(_configuration.UISettings.IncognitoMode ? profile.Incognito : profile.Name);
            Im.Line.Same();
            NeuroStyle.Note(!profile.Enabled ? "profile is off" : profile.DisabledTemplates.Contains(Selection.UniqueId) ? "profile is on, but this template is not ticked in it" : "profile is on");
        }

        if (profiles.Count > most)
            NeuroStyle.Note($"and {profiles.Count - most} more");

        if (start)
            _boneEditor.EnableEditor(Selection);
    }

    private (bool isEditorAllowed, bool isEditorActive) CanToggleEditor()
    {
        // Finishing is always allowed, or there would be no way out of the editor.
        var active = _boneEditor.IsEditorActive;
        return (active || _configuration.PluginEnabled && _fileSystem.Selection.Selection is not null && !Selection.IsWriteProtected, active);
    }

    private void DrawBasicSettings()
    {
        using (Im.Group())
        {
            UiHelpers.DrawPropertyLabel("Template Name");
            Im.Line.Same();
            DrawTemplateNameControl();

            Im.Line.Same();
            DrawEditorToggle();
        }
    }

    private void DrawTemplateNameControl()
    {
        var name = _newName ?? Selection.Name;
        // Leaves room for the bone editing button behind it.
        Im.Item.SetNextWidth(MathF.Max(100 * ImGuiHelpers.GlobalScale, Im.ContentRegion.Available.X - EditorButtonWidth - Im.Style.ItemSpacing.X));

        if (!_configuration.UISettings.IncognitoMode)
        {
            if (Im.Input.Text("##Name"u8, ref name, maxLength: 128))
            {
                _newName = name;
                _changedTemplate = Selection;
            }

            if (Im.Item.DeactivatedAfterEdit && _changedTemplate != null)
            {
                _manager.Rename(_changedTemplate, name);
                _newName = null;
                _changedTemplate = null;
            }
        }
        else
        {
            Im.Cursor.FrameAlign();
            Im.Text(Selection.Incognito);
        }
    }

    private void DrawEditorToggle()
    {
        (bool isEditorAllowed, bool isEditorActive) = CanToggleEditor();

        bool clicked;
        using (Im.Disabled(!isEditorAllowed))
        {
            // Always pink: it is the first thing to press, and the last.
            var size = new Vector2(EditorButtonWidth, 0);
            clicked = _boneEditor.IsEditorActive
                ? NeuroStyle.Button("Finish bone editing", "editortoggle", NeuroStyle.Selected, size)
                : NeuroStyle.Button("Start bone editing", "editortoggle", NeuroStyle.Selected, size);
        }

        Im.Tooltip.OnHover(_boneEditor.IsEditorActive ? "Stops editing and shows your character as normal again."
            : "Click this first to change the body in this template.\nYou see the changes on your character right away.", HoveredFlags.AllowWhenDisabled);
        if (clicked)
        {
            if (!isEditorActive)
                _boneEditor.EnableEditor(Selection);
            else
                _boneEditor.DisableEditor();
        }
    }

    private void SelectorSelectionChanged()
    {
        if (!_isEditorEnablePending)
            return;

        _isEditorEnablePending = false;

        //Ugly hack because selection isn't yet changed at the time this is executed.
        //I don't like it, but I'm dealing with rewriting the entire UI right now, this isn't a priority.
        _frameworkManager.RegisterDelayed("editorenable", () =>
        {
            // Something else can be selected by now, or nothing.
            if (_fileSystem.Selection.Selection is not null && !Selection.IsWriteProtected)
                _boneEditor.EnableEditor(Selection);
        }, TimeSpan.FromMilliseconds(500));
    }

    private void OnEditorEvent(in TemplateEditorEvent.Arguments args)
    {
        var (type, template) = args;
        if (type != TemplateEditorEvent.Type.EditorEnableRequestedStage2)
            return;

        if (template == null)
            return;

        if (!_configuration.PluginEnabled || template.IsWriteProtected || _boneEditor.IsEditorActive)
            return;

        if (_fileSystem.Selection.Selection == null || Selection != template)
        {
            _isEditorEnablePending = true;

            _fileSystem.Selection.Select(template.Node!, true);
        }
        else
            _boneEditor.EnableEditor(Selection);
    }
}
