using NeuroBoneEditor.UI.Windows.Controls;
using NeuroBoneEditor.Configuration.Data;
using NeuroBoneEditor.Profiles;
using NeuroBoneEditor.Templates;
using NeuroBoneEditor.Templates.Data;
using NeuroBoneEditor.Templates.Events;
using Dalamud.Interface.Utility;

namespace NeuroBoneEditor.UI.Windows.MainWindow.Tabs.Templates;

/// <summary>The page of the selected template.</summary>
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
        ProfileManager profileManager,
        TemplateHeader header)
    {
        _header = header;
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

    private readonly TemplateHeader _header;

    private static float EditorButtonWidth
        => NeuroStyle.RoomFor(21, 180f);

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
            NeuroStyle.HeaderButtons(_header, NeuroStyle.TallButton);
            Im.Line.New();
            Im.TextWrapped("Pick a template on the left, or use the buttons below the list."u8);
            Im.Line.Spacing();
            NeuroStyle.Note("A template is a body shape. To wear it, put it in a profile in the NeuroProfiles tab.");
            NeuroStyle.Note("Hold the mouse on a button below the list to see what it does.");
            return;
        }

        DrawBasicSettings();
        if (_boneEditor.Draw(Selection, Below(), CanToggleEditor().isEditorAllowed))
            _boneEditor.EnableEditor(Selection);
    }

    /// <summary>What to do now, or who uses this template.</summary>
    private string Below()
    {
        if (Selection.IsWriteProtected)
            return "This template is locked. Click the lock at the top to change it.";
        if (!_configuration.PluginEnabled)
            return "The plugin is turned off. Turn it on in the settings, at the bottom left.";

        var profiles = _profileManager.Profiles.Where(p => p.Templates.Contains(Selection)).ToList();
        if (profiles.Count == 0)
            return "Click a body part to edit it.\nNo profile uses this template yet. Add it to one in NeuroProfiles to wear it.";

        const int most = 3;
        var names = string.Join(", ", profiles.Take(most).Select(p => $"{(_configuration.UISettings.IncognitoMode ? p.Incognito : p.Name)} ({(!p.Enabled ? "off" : p.DisabledTemplates.Contains(Selection.UniqueId) ? "on, but not ticked in it" : "on")})"));
        return $"Click a body part to edit it.\nUsed by {names}{(profiles.Count > most ? $" and {profiles.Count - most} more" : string.Empty)}.";
    }

    private (bool isEditorAllowed, bool isEditorActive) CanToggleEditor()
    {
        // Finishing is always allowed, or there would be no way out of the editor.
        var active = _boneEditor.IsEditorActive;
        return (active || _configuration.PluginEnabled && _fileSystem.Selection.Selection is not null && !Selection.IsWriteProtected, active);
    }

    private void DrawBasicSettings()
    {
        NeuroStyle.HeaderButtons(_header, NeuroStyle.TallButton);
        using (Im.Style.Push(ImStyleDouble.FramePadding, Im.Style.FramePadding + new Vector2(0, (NeuroStyle.TallButton - Im.Style.FrameHeight) * 0.5f)))
        using (Im.Disabled(Selection.IsWriteProtected && !_boneEditor.IsEditorActive))
            DrawTemplateNameControl();

        Im.Line.Same();
        DrawEditorToggle();
    }

    private void DrawTemplateNameControl()
    {
        var name = _newName ?? Selection.Name;
        // Leaves room for the bone editing button behind it.
        Im.Item.SetNextWidth(MathF.Max(100 * ImGuiHelpers.GlobalScale, Im.ContentRegion.Available.X - EditorButtonWidth - Im.Style.ItemSpacing.X));

        if (!_configuration.UISettings.IncognitoMode)
        {
            if (Im.Input.Text("##Name"u8, ref name, "Template name..."u8, maxLength: 128))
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
            var size = new Vector2(EditorButtonWidth, NeuroStyle.TallButton);
            clicked = _boneEditor.IsEditorActive
                ? NeuroStyle.Button("Finish bone editing", "editortoggle", NeuroStyle.Action, size)
                : NeuroStyle.Button("Start bone editing", "editortoggle", NeuroStyle.Action, size);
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
