using NeuroBoneEditor.Configuration.Data;
using NeuroBoneEditor.Profiles;
using NeuroBoneEditor.UI.Windows.Controls;

namespace NeuroBoneEditor.UI.Windows.MainWindow.Tabs.Templates;

/// <summary>The search of the list of templates.</summary>
public sealed class TemplateFilter : TokenizedFilter<TemplateFilterTokenType, TemplateFileSystemCache.TemplateData, TemplateFilterToken>,
    IFileSystemFilter<TemplateFileSystemCache.TemplateData>, IQuickFilter, IUiService
{
    private readonly ProfileManager _profileManager;

    public TemplateFilter(PluginConfiguration configuration, ProfileManager profileManager)
    {
        _profileManager = profileManager;
        //todo
        /*if (config.RememberDesignFilter)
            Set(config.Filters.DesignFilter);
        FilterChanged += () => config.Filters.DesignFilter = Text;*/
    }

    public int Quick { get; private set; }

    public void SetQuick(int value)
    {
        if (Quick == value)
            return;

        Quick = value;
        InvokeEvent();
    }

    bool IFilter.IsEmpty
        => Quick == 0 && State == FilterState.NoFilters;

    public override bool WouldBeVisible(in TemplateFileSystemCache.TemplateData cacheItem, int globalIndex)
        => (Quick == 0 || TemplateFileSystemCache.IsUsed(_profileManager, cacheItem.Node.Value) == (Quick == 1)) && base.WouldBeVisible(cacheItem, globalIndex);

    /// <summary>With the same round corners as the search box of NeuroLink.</summary>
    public override bool DrawFilter(ReadOnlySpan<byte> label, Vector2 availableRegion)
    {
        using var style = ImStyleSingle.FrameRounding.Push(6f * Im.Style.GlobalScale);
        Im.Item.SetNextWidth(availableRegion.X);
        var text = Text;
        var changed = Im.Input.Text("##Filter"u8, ref text, label) && Set(text);
        DrawTooltip();
        return OnMiddleClick() | changed;
    }

    protected override void DrawTooltip()
    {
        if (!Im.Item.Hovered())
            return;

        using var tt = Im.Tooltip.Begin();
        var highlightColor = ColorId.EnabledProfile.Value().ToVector();
        Im.Text("Filter templates for those where their full paths or names contain the given strings, split by spaces."u8);
        ImEx.TextMultiColored("Enter "u8).Then("n:[string]"u8, highlightColor).Then(" to filter only for templates names, ignoring the paths."u8)
            .End();
        ImEx.TextMultiColored("Enter "u8).Then("f:[string]"u8, highlightColor).Then(
                " to filter for templates containing the text in name or path."u8)
            .End();
        Im.Line.New();
        ImEx.TextMultiColored("Use "u8).Then("None"u8, highlightColor).Then(" as a placeholder value that only matches empty lists or names."u8)
            .End();
        Im.Text("Regularly, a template has to match all supplied criteria separately."u8);
        ImEx.TextMultiColored("Put a "u8).Then("'-'"u8, highlightColor)
            .Then(" in front of a search token to search only for template not matching the criterion."u8).End();
        ImEx.TextMultiColored("Put a "u8).Then("'?'"u8, highlightColor)
            .Then(" in front of a search token to search for template matching at least one of the '?'-criteria."u8).End();
        ImEx.TextMultiColored("Wrap spaces in "u8).Then("\"[string with space]\""u8, highlightColor)
            .Then(" to match this exact combination of words."u8).End();
    }

    protected override bool Matches(in TemplateFilterToken token, in TemplateFileSystemCache.TemplateData cacheItem)
        => token.Type switch
        {
            TemplateFilterTokenType.Default => cacheItem.Node.FullPath.Contains(token.Needle, StringComparison.OrdinalIgnoreCase)
             || cacheItem.Node.Value.Name.Contains(token.Needle, StringComparison.OrdinalIgnoreCase),
            TemplateFilterTokenType.Name => cacheItem.Node.Value.Name.Contains(token.Needle, StringComparison.OrdinalIgnoreCase),
            TemplateFilterTokenType.FullContext => CheckFullContext(token.Needle, cacheItem),
            _ => true,
        };

    protected override bool MatchesNone(TemplateFilterTokenType type, bool negated, in TemplateFileSystemCache.TemplateData cacheItem)
        => true;

    private static bool CheckFullContext(string needle, in TemplateFileSystemCache.TemplateData cacheItem)
    {
        if (needle.Length is 0)
            return true;

        if (cacheItem.Node.FullPath.Contains(needle, StringComparison.OrdinalIgnoreCase))
            return true;

        var template = cacheItem.Node.Value;
        if (template.Name.Contains(needle, StringComparison.OrdinalIgnoreCase))
            return true;

        if (template.UniqueId.ToString().Contains(needle, StringComparison.OrdinalIgnoreCase))
            return true;

        return false;
    }

    public bool WouldBeVisible(in FileSystemFolderCache folder)
    {
        // With a quick filter, a folder only shows if something in it does.
        if (Quick != 0)
            return false;

        switch (State)
        {
            case FilterState.NoFilters: return true;
            case FilterState.NoMatches: return false;
        }

        foreach (var token in Forced)
        {
            if (token.Type switch
            {
                TemplateFilterTokenType.Name => !folder.Name.Contains(token.Needle, StringComparison.OrdinalIgnoreCase),
                TemplateFilterTokenType.Default => !folder.FullPath.Contains(token.Needle, StringComparison.OrdinalIgnoreCase),
                TemplateFilterTokenType.FullContext => !folder.FullPath.Contains(token.Needle, StringComparison.OrdinalIgnoreCase),
                _ => true,
            })
                return false;
        }

        foreach (var token in Negated)
        {
            if (token.Type switch
            {
                TemplateFilterTokenType.Name => folder.Name.Contains(token.Needle, StringComparison.OrdinalIgnoreCase),
                TemplateFilterTokenType.Default => folder.FullPath.Contains(token.Needle, StringComparison.OrdinalIgnoreCase),
                TemplateFilterTokenType.FullContext => folder.FullPath.Contains(token.Needle, StringComparison.OrdinalIgnoreCase),
                _ => false,
            })
                return false;
        }

        foreach (var token in General)
        {
            if (token.Type switch
            {
                TemplateFilterTokenType.Name => folder.Name.Contains(token.Needle, StringComparison.OrdinalIgnoreCase),
                TemplateFilterTokenType.Default => folder.FullPath.Contains(token.Needle, StringComparison.OrdinalIgnoreCase),
                TemplateFilterTokenType.FullContext => !folder.FullPath.Contains(token.Needle, StringComparison.OrdinalIgnoreCase),
                _ => false,
            })
                return true;
        }

        return General.Count is 0;
    }
}