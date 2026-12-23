using NeuroBoneEditor.GameData.Extensions;
using NeuroBoneEditor.Profiles.Data;
using NeuroBoneEditor.Profiles.Events;
using NeuroBoneEditor.UI.Windows.Controls;
using Dalamud.Interface.Utility;

namespace NeuroBoneEditor.UI.Windows.MainWindow.Tabs.Profiles;


public sealed class ProfileFileSystemCache : NeuroListCache<ProfileFileSystemCache.ProfileData>
{
    public ProfileFileSystemCache(ProfileFileSystemDrawer parent)
    : base(parent)
    {
        parent.ProfileChanged.Subscribe(OnProfileChanged, ProfileChanged.Priority.ProfileFileSystemSelector);

        parent.ClientState.Login += OnLogin;
        parent.ClientState.Logout += OnLogout;
    }

    private void OnColorChanged()
    {
        foreach (var node in AllNodes.Values)
            node.Dirty = true;
    }

    private void OnProfileChanged(in ProfileChanged.Arguments arguments)
    {
        switch (arguments.Type)
        {
            case ProfileChanged.Type.Created:
            case ProfileChanged.Type.Deleted:
            case ProfileChanged.Type.Renamed:
            case ProfileChanged.Type.Toggled:
            case ProfileChanged.Type.AddedCharacter:
            case ProfileChanged.Type.RemovedCharacter:
            case ProfileChanged.Type.ReloadedAll:
                VisibleDirty = true;
                break;
            case ProfileChanged.Type.ChangedDefaultLocalPlayerProfile:
                OnColorChanged();
                break;
        }

        if (arguments.Profile?.Node is { } node && AllNodes.TryGetValue(node, out var cache))
            cache.Dirty = true;
    }

    private void OnLogin()
    {
        VisibleDirty = true;
        OnColorChanged();
    }

    private void OnLogout(int type, int code)
    {
        VisibleDirty = true;
        OnColorChanged();
    }

    private new ProfileFileSystemDrawer Parent
        => (ProfileFileSystemDrawer)base.Parent;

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

    protected override ProfileData ConvertNode(in IFileSystemNode node)
        => new((IFileSystemData<Profile>)node);

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        Parent.ProfileChanged.Unsubscribe(OnProfileChanged);
    }

    protected override (string All, string Yes, string No) QuickLabels
        => ("All", "On", "Off");

    protected override string NothingFound
        => "No profiles here. Press All, clear the search, or press + below to make one.";

    protected override bool QuickMatch(ProfileData data)
        => data.Node.Value.Enabled;

    protected override float LeadWidth(float height)
        => height * 1.45f + 4f * ImGuiHelpers.GlobalScale;

    /// <summary>The switch that turns the profile on and off.</summary>
    protected override void DrawLead(ProfileData data, Vector2 position, float height, bool selected)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var profile = data.Node.Value;
        var editing = Parent.TemplateEditorManager.IsEditorActive || Parent.TemplateEditorManager.IsEditorPaused;
        bool hovered;
        using (Im.Disabled(editing || profile.IsTemporary))
        {
            Im.Cursor.ScreenPosition = position;
            if (Im.InvisibleButton("switch"u8, new Vector2(LeadWidth(height), height)))
                Parent.ProfileManager.SetEnabled(profile, !profile.Enabled);
            hovered = Im.Item.Hovered();
            Im.Tooltip.OnHover(profile.IsTemporary ? "Another plugin made this profile, so it cannot be turned on or off here."
                : editing ? "Finish bone editing in the NeuroTemplates tab to turn profiles on or off."
                : profile.Enabled ? "ON. Click to turn this profile off." : "OFF. Click to turn this profile on.", HoveredFlags.AllowWhenDisabled);

            var size = new Vector2(height * 1.1f, height * 0.58f);
            var min = position + new Vector2(6f * scale, (height - size.Y) * 0.5f);
            var radius = size.Y * 0.5f;
            var track = profile.Enabled ? selected ? NeuroStyle.DarkText : NeuroStyle.Selected : new Vector4(0.36f, 0.34f, 0.43f, 1f);
            if (hovered)
                track = Vector4.Lerp(track, Vector4.One, 0.2f);

            var shape = Im.Window.DrawList.Shape;
            shape.RectangleFilled(min, min + size, Paint(track), radius);
            shape.CircleFilled(new Vector2(profile.Enabled ? min.X + size.X - radius : min.X + radius, min.Y + radius), radius - 2f * scale,
                Paint(profile.Enabled && selected ? NeuroStyle.Selected : Vector4.One));
        }
    }

    protected override (string Name, Vector4 Color) Title(ProfileData data)
        => (NameOf(data.Node.Value), data.Node.Value.Enabled ? BrightText : SoftText);

    protected override (string Text, Vector4 Color) Info(ProfileData data)
    {
        // Nearly every profile is for the user's own character, so only what is different gets a word, and the ones that are on.
        var profile = data.Node.Value;
        if (profile == Parent.ProfileManager.DefaultProfile)
            return ("everyone", SoftText);
        if (data.IsMine)
            return profile.Enabled ? ("yours", NeuroStyle.View) : (string.Empty, SoftText);
        return profile == Parent.ProfileManager.DefaultLocalPlayerProfile ? (string.Empty, SoftText)
            : (profile.Characters.Count == 0 ? "nobody" : "others", SoftText);
    }

    private bool Incognito
        => Parent.Configuration.UISettings.IncognitoMode;

    private string NameOf(Profile profile)
        => Incognito ? profile.Incognito : profile.Name;

    protected override void DrawTooltip(ProfileData data)
    {
        var profile = data.Node.Value;
        Im.Text(NameOf(profile));
        NeuroStyle.TipNote(profile.Enabled ? "This profile is ON" : "This profile is OFF");
        if (profile == Parent.ProfileManager.DefaultProfile)
            NeuroStyle.TipNote("Worn by: all players and retainers");
        else if (profile == Parent.ProfileManager.DefaultLocalPlayerProfile)
            NeuroStyle.TipNote("Worn by: every character you log in with");
        else if (profile.Characters.Count == 0)
            NeuroStyle.TipNote("Worn by: nobody yet");
        else if (Incognito)
            NeuroStyle.TipNote($"Worn by: {profile.Characters.Count} characters");
        else
            NeuroStyle.TipNote("Worn by: " + string.Join(", ", profile.Characters.Take(4).Select(x => x.ToNameWithoutOwnerName()))
                + (profile.Characters.Count > 4 ? $" and {profile.Characters.Count - 4} more" : string.Empty));
        NeuroStyle.TipNote($"Templates: {profile.Templates.Count}");
        Im.Separator();
        NeuroStyle.TipNote("Click to open, right-click for more, drag onto a folder to move it.");
    }

    public sealed class ProfileData(IFileSystemData<Profile> node) : BaseFileSystemNodeCache<ProfileData>
    {
        public readonly IFileSystemData<Profile> Node = node;

        /// <summary>Whether the character that is logged in is in this profile.</summary>
        public bool IsMine;

        public override void Update(FileSystemCache cache, IFileSystemNode node)
        {
            var drawer = (ProfileFileSystemDrawer)cache.Parent;
            IsMine = Node.Value == drawer.ProfileManager.DefaultLocalPlayerProfile || drawer.ColorsService.IsOnLocalCharacter(Node.Value);
        }
    }
}
