using NeuroBoneEditor.Core.Services;
using Dalamud.Interface.Utility;

namespace NeuroBoneEditor.UI.Windows.Controls;

/// <summary>The switch that keeps templates and profiles the same as in Customize+. The work is done at the next start of the plugin.</summary>
public static class CustomizePlusSame
{
    private static CustomizePlusImport.SyncState? _state;
    private static List<CustomizePlusImport.Difference>? _asking;
    private static bool? _exists;
    private static string? _problem;

    /// <summary>Read once. The files are only looked at when something is clicked.</summary>
    public static bool IsOn(string directory)
        => (_state ??= CustomizePlusImport.LoadSync(directory)).On;

    public static void Draw(string directory, Action<Action> below)
    {
        var on = IsOn(directory) || _asking != null;
        if (NeuroStyle.Switch("Keep the same as Customize+", "Changes to templates and profiles go both ways: from Customize+ to here, and from here to Customize+.", ref on))
            Try(() => Switch(directory, on));

        below(() => DrawBelow(directory));
    }

    /// <summary>Turns keeping both the same on or off. If things differ, it asks first which one to keep.</summary>
    private static void Switch(string directory, bool on)
    {
        _asking = null;
        if (!on)
        {
            _state = CustomizePlusImport.TurnSyncOff(directory);
            return;
        }

        _exists = CustomizePlusImport.Exists(directory);
        if (_exists == false)
            return;

        var found = CustomizePlusImport.ListDifferent(directory);
        if (found.Count > 0)
            _asking = found;
        else
            _state = CustomizePlusImport.TurnSyncOn(directory, CustomizePlusImport.Keep.Newest);
    }

    /// <summary>What there is to say below the switch: problems, the question, or when it was last done.</summary>
    private static void DrawBelow(string directory)
    {
        var state = _state!;
        if (_problem is { } problem)
            NeuroStyle.Problem(problem);
        if (_exists == false)
            NeuroStyle.TipNote("No Customize+ templates or profiles were found on this computer.");

        if (_asking is { } asking)
        {
            DrawQuestion(directory, asking);
            return;
        }

        if (state.On)
            NeuroStyle.TipNote("This happens every time Neuro Bone Editor starts. If one was changed in both, the newest one stays.\nNothing is ever deleted, and a backup is made every time something is replaced.");

        if (state.Undo)
        {
            Im.Text("The last time gets undone at the next start."u8);
            NeuroStyle.TipNote("Turn Neuro Bone Editor off and on in the plugin list, or restart the game. Turn Customize+ off first.");
            if (NeuroStyle.Button("Do not undo", "noundo", NeuroStyle.Choice, Size))
                Try(() => _state = CustomizePlusImport.AskUndo(directory, false));
            return;
        }

        if (state is { On: true, LastTime: { } time })
        {
            Im.TextWrapped($"Last time, {time:g}: {state.FromCustomizePlus} came from Customize+, {state.ToCustomizePlus} went to Customize+.");
            if (state.Waiting > 0)
                NeuroStyle.TipNote($"{state.Waiting} still have to go to Customize+. That only works while Customize+ is off when Neuro Bone Editor starts.");
        }
        else if (state.On)
        {
            Im.TextWrapped("Starts the next time: turn Neuro Bone Editor off and on in the plugin list, or restart the game."u8);
        }

        if (state.LastBackup == null)
            return;

        if (NeuroStyle.Button("Undo the last time", "undosame", NeuroStyle.Choice, Size))
            Try(() => _state = CustomizePlusImport.AskUndo(directory, true));
        NeuroStyle.TipNote("Puts back what was replaced the last time, and turns this off. If you changed those again since then, that version goes in the backup folder.");
    }

    /// <summary>Asks which to keep of the ones that are different in both plugins.</summary>
    private static void DrawQuestion(string directory, List<CustomizePlusImport.Difference> found)
    {
        var newerHere = found.Count(d => d.NewerHere);
        Im.TextWrapped(found.Count == 1 ? "1 template or profile is not the same in both. Which one do you want to keep?" : $"{found.Count} templates and profiles are not the same in both. Which ones do you want to keep?");
        NeuroStyle.TipNote($"Newer here: {newerHere}. Newer in Customize+, or just as old: {found.Count - newerHere}.\nThe others are replaced. A backup is made first, so you can undo it.");
        DrawList(found);
        Choose("Newest of each (best choice)", "Of every one, the version you changed last stays.", CustomizePlusImport.Keep.Newest, NeuroStyle.Action);
        Choose("The ones here", "Customize+ gets the versions of Neuro Bone Editor.", CustomizePlusImport.Keep.Mine, NeuroStyle.Choice);
        Choose("The ones in Customize+", "Neuro Bone Editor gets the versions of Customize+.", CustomizePlusImport.Keep.Theirs, NeuroStyle.Choice);
        if (NeuroStyle.Button("Cancel", "nosame", NeuroStyle.View, Size))
            _asking = null;
        return;

        void Choose(string label, string explanation, CustomizePlusImport.Keep keep, Vector4 color)
        {
            if (NeuroStyle.Button(label, $"same{keep}", color, Size))
                Try(() =>
                {
                    _state = CustomizePlusImport.TurnSyncOn(directory, keep);
                    _asking = null;
                });
            NeuroStyle.TipNote(explanation);
        }
    }

    /// <summary>Which ones are not the same, and which of the two was changed last.</summary>
    private static void DrawList(List<CustomizePlusImport.Difference> found)
    {
        var line = Im.Style.TextHeightWithSpacing;
        using var child = Im.Child.Begin("sameList"u8, new Vector2(0, MathF.Min(found.Count, 8) * line + 2 * line), true);
        if (!child)
            return;

        foreach (var one in found)
        {
            Im.Text($"{(one.IsProfile ? "Profile" : "Template")}: {one.Name}");
            Im.Tooltip.OnHover($"Changed here: {When(one.Here)}\nChanged in Customize+: {When(one.There)}");
            Im.Line.Same();
            Im.Text(one.NewerHere ? "newer here" : one.Here == one.There ? "just as old" : "newer in Customize+", one.NewerHere ? NeuroStyle.Selected : NeuroStyle.Choice);
        }

        static string When(DateTimeOffset time)
            => time.Year < 2000 ? "not known" : $"{time.LocalDateTime:g}";
    }

    private static Vector2 Size
        => new(280f * ImGuiHelpers.GlobalScale, 0);

    /// <summary>Does something with files, and shows it here when that goes wrong.</summary>
    private static void Try(Action action)
    {
        try
        {
            action();
            _problem = null;
        }
        catch (Exception ex)
        {
            NeuroBoneEditor.Logger.Error($"Could not save how to keep the same as Customize+: {ex}");
            _problem = "This could not be saved. Try again.";
        }
    }
}
