using NeuroBoneEditor.UI.Windows.Controls;
using NeuroBoneEditor.Configuration.Data;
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
        FrameworkManager frameworkManager)
    {
        _fileSystem = fileSystem;
        _manager = manager;
        _boneEditor = boneEditor;
        _configuration = configuration;
        _multiTemplatePanel = multiTemplatePanel;
        _frameworkManager = frameworkManager;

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
            return;

        using (var disabled = Im.Disabled(Selection.IsWriteProtected && !_boneEditor.IsEditorActive))
        {
            DrawBasicSettings();
        }

        _boneEditor.Draw();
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
            // Pink while editing, so it is clear that it is on.
            var size = new Vector2(EditorButtonWidth, 0);
            clicked = _boneEditor.IsEditorActive
                ? NeuroStyle.Button("Finish bone editing", "editortoggle", NeuroStyle.Selected, size)
                : Im.Button("Start bone editing###editortoggle"u8, size);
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
