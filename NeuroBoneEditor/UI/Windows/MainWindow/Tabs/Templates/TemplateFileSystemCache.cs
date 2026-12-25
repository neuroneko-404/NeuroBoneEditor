using NeuroBoneEditor.Profiles;
using NeuroBoneEditor.Profiles.Events;
using NeuroBoneEditor.Profiles.Data;
using NeuroBoneEditor.Templates.Data;
using NeuroBoneEditor.Templates.Events;
using NeuroBoneEditor.UI.Windows.Controls;
using Dalamud.Interface;
using Dalamud.Interface.Utility;

namespace NeuroBoneEditor.UI.Windows.MainWindow.Tabs.Templates;

/// <summary>What the list of templates shows in each row.</summary>
public sealed class TemplateFileSystemCache : NeuroListCache<TemplateFileSystemCache.TemplateData>
{
    public TemplateFileSystemCache(TemplateFileSystemDrawer parent)
    : base(parent)
    {
        parent.TemplateChanged.Subscribe(OnTemplateChanged, TemplateChanged.Priority.TemplateFileSystemSelector);
        parent.ProfileChanged.Subscribe(OnProfileChanged, ProfileChanged.Priority.TemplateFileSystemSelector);
    }

    private void OnColorChanged()
    {
        foreach (var node in AllNodes.Values)
            node.Dirty = true;
    }

    private void OnTemplateChanged(in TemplateChanged.Arguments arguments)
    {
        switch (arguments.Type)
        {
            case TemplateChanged.Type.Created:
            case TemplateChanged.Type.Deleted:
            case TemplateChanged.Type.Renamed:
            case TemplateChanged.Type.ReloadedAll:
                VisibleDirty = true;
                break;
        }

        if (arguments.Template?.Node is { } node && AllNodes.TryGetValue(node, out var cache))
            cache.Dirty = true;
    }

    private void OnProfileChanged(in ProfileChanged.Arguments arguments)
    {
        switch (arguments.Type)
        {
            case ProfileChanged.Type.Created:
            case ProfileChanged.Type.Deleted:
            case ProfileChanged.Type.AddedTemplate:
            case ProfileChanged.Type.ChangedTemplate:
            case ProfileChanged.Type.RemovedTemplate:
            case ProfileChanged.Type.ReloadedAll:
                VisibleDirty = true;
                break;
        }

        // These can change what the rows say about many templates at once.
        if (arguments.Type is ProfileChanged.Type.Created or ProfileChanged.Type.Deleted or ProfileChanged.Type.Toggled or ProfileChanged.Type.Renamed
            or ProfileChanged.Type.EnabledTemplate or ProfileChanged.Type.DisabledTemplate or ProfileChanged.Type.ReloadedAll)
            OnColorChanged();

        if (arguments.Profile == null) //not sure this will ever be the case, just a failsafe
        {
            OnColorChanged();
            return;
        }

        if (arguments.Type == ProfileChanged.Type.AddedTemplate || arguments.Type == ProfileChanged.Type.RemovedTemplate)
        {
            var template = (Template)arguments.Data!;

            if (template.Node is { } node && AllNodes.TryGetValue(node, out var cache))
                cache.Dirty = true;
        }

        if (arguments.Type == ProfileChanged.Type.ChangedTemplate)
        {
            var data = ((int idx, Template newTemplate, Template oldTemplate))arguments.Data;

            if (data.newTemplate.Node is { } node && AllNodes.TryGetValue(node, out var cache))
                cache.Dirty = true;

            if (data.oldTemplate.Node is { } node2 && AllNodes.TryGetValue(node2, out var cache2))
                cache2.Dirty = true;
        }
    }

    private new TemplateFileSystemDrawer Parent
        => (TemplateFileSystemDrawer)base.Parent;

    public override void Update()
    {
        if (ColorsDirty)
        {
            CollapsedFolderColor = ColorId.FolderCollapsed.Value().ToVector();
            ExpandedFolderColor = ColorId.FolderExpanded.Value().ToVector();
            LineColor = ColorId.FolderLine.Value().ToVector();
            Dirty &= ~IManagedCache.DirtyFlags.Colors;
            OnColorChanged();
        }
    }

    protected override TemplateData ConvertNode(in IFileSystemNode node)
        => new((IFileSystemData<Template>)node);

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        Parent.TemplateChanged.Unsubscribe(OnTemplateChanged);
        Parent.ProfileChanged.Unsubscribe(OnProfileChanged);
    }

    /// <summary>The bone editor's own profile does not count.</summary>
    public static bool IsUsed(ProfileManager profiles, Template template)
        => profiles.Profiles.Any(p => p.Templates.Contains(template));

    protected override (string All, string Yes, string No) QuickLabels
        => ("All", "Used", "Unused");

    protected override string NothingFound
        => "No templates here. Press All, clear the search, or press + below to make one.";

    protected override bool QuickMatch(TemplateData data)
        => IsUsed(Parent.ProfileManager, data.Node.Value);

    protected override float LeadWidth(float height)
        => 24f * ImGuiHelpers.GlobalScale;

    protected override void DrawLead(TemplateData data, Vector2 position, float height, bool selected)
        => DrawIcon(FontAwesomeIcon.Male, position + new Vector2(14f * ImGuiHelpers.GlobalScale, height * 0.5f),
            data.IsActive ? NeuroStyle.Selected : data.Profiles.Count > 0 ? NeuroStyle.Choice : SoftText with { W = 0.5f });

    protected override (string Name, Vector4 Color) Title(TemplateData data)
        => (NameOf(data.Node.Value), data.Profiles.Count > 0 ? BrightText : SoftText);

    protected override (string Text, Vector4 Color) Info(TemplateData data)
        => data.IsActive ? ("active", NeuroStyle.Selected)
            : data.Profiles.Count > 0 ? (data.Profiles.Count == 1 ? "1 profile" : $"{data.Profiles.Count} profiles", NeuroStyle.Choice)
            : (string.Empty, SoftText);

    private bool Incognito
        => Parent.Configuration.UISettings.IncognitoMode;

    private string NameOf(Template template)
        => Incognito ? template.Incognito : template.Name;

    protected override void DrawTooltip(TemplateData data)
    {
        Im.Text(NameOf(data.Node.Value));
        NeuroStyle.TipNote($"Edited bones: {data.Node.Value.Bones.Count}");
        if (data.Profiles.Count == 0)
            NeuroStyle.TipNote("Not used by any profile");
        else
            NeuroStyle.TipNote("Used by: " + string.Join(", ", data.Profiles.Take(4).Select(p => Incognito ? p.Incognito : p.Name))
                + (data.Profiles.Count > 4 ? $" and {data.Profiles.Count - 4} more" : string.Empty));
        if (data.IsActive)
            NeuroStyle.TipNote("At least one of those profiles is ON");
        Im.Separator();
        NeuroStyle.TipNote("Click to open, right-click for more, drag onto a folder to move it.");
    }

    public sealed class TemplateData(IFileSystemData<Template> node) : BaseFileSystemNodeCache<TemplateData>
    {
        public readonly IFileSystemData<Template> Node = node;
        public List<Profile> Profiles = [];

        /// <summary>Whether a profile that is on uses this template.</summary>
        public bool IsActive;

        public override void Update(FileSystemCache cache, IFileSystemNode node)
        {
            var drawer = (TemplateFileSystemDrawer)cache.Parent;
            Profiles = drawer.ProfileManager.Profiles.Where(p => p.Templates.Contains(Node.Value)).ToList();
            IsActive = Profiles.Any(p => p.Enabled && !p.DisabledTemplates.Contains(Node.Value.UniqueId));
        }
    }
}
