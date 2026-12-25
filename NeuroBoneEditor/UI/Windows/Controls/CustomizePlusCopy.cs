using NeuroBoneEditor.Core.Services;
using Dalamud.Interface;
using Dalamud.Interface.Utility;

namespace NeuroBoneEditor.UI.Windows.Controls;

/// <summary>Asks for fresh copies of what is saved in Customize+. They are made at the next start of the plugin.</summary>
public static class CustomizePlusCopy
{
    private static CustomizePlusImport.Again? _asked;
    private static bool? _exists;
    private static string? _problem;

    /// <summary>The settings to copy from Customize+ again.</summary>
    public static void Draw(string directory)
    {
        _exists ??= CustomizePlusImport.Exists(directory);
        _asked ??= CustomizePlusImport.Asked(directory);
        if (_exists == false)
        {
            NeuroStyle.TipNote("No Customize+ templates or profiles were found on this computer.");
            return;
        }

        var size = new Vector2(280f * ImGuiHelpers.GlobalScale, 0);
        if (_asked is not CustomizePlusImport.Again.No)
        {
            Im.Text(_asked is CustomizePlusImport.Again.Everything ? "Everything gets copied at the next start."u8 : "New and newer ones get copied at the next start."u8);
            NeuroStyle.TipNote("Turn Neuro Bone Editor off and on in the plugin list, or restart the game.");
            if (NeuroStyle.Button("Do not copy", "nocopy", NeuroStyle.Choice, size))
                Ask(directory, CustomizePlusImport.Again.No);
        }
        else
        {
            NeuroStyle.TipNote("Templates and profiles are copied from Customize+ only once. Use this if you changed them there later.\nA backup of what you have here is made first.");
            if (NeuroStyle.Button("Copy new and newer ones", "copynewer", NeuroStyle.Action, size))
                Ask(directory, CustomizePlusImport.Again.Newer);
            NeuroStyle.TipNote("What you changed or deleted here later stays that way.");
            if (NeuroStyle.Button("Copy everything again", "copyall", NeuroStyle.Choice, size))
                Ask(directory, CustomizePlusImport.Again.Everything);
            NeuroStyle.TipNote("All copies become the same as in Customize+. Your changes to those copies are lost. What you made here yourself stays.");
        }

        NeuroStyle.TipNote(CustomizePlusSame.IsOn(directory)
            ? "\"Keep the same as Customize+\" is on, so changes already come along at every start."
            : "Always want both the same? Turn on \"Keep the same as Customize+\" in the settings, under Other plugins.");

        if (_problem is { } problem)
            NeuroStyle.Problem(problem);
    }

    /// <summary>Remembers what to copy at the next start. It can not be done now, as the templates are in use.</summary>
    private static void Ask(string directory, CustomizePlusImport.Again again)
    {
        try
        {
            CustomizePlusImport.Ask(directory, again);
            (_asked, _problem) = (again, null);
        }
        catch (Exception ex)
        {
            NeuroBoneEditor.Logger.Error($"Could not save the wish to copy from Customize+ again: {ex}");
            _problem = "This could not be saved. Try again.";
        }
    }
}

/// <summary>The same as a button below a list.</summary>
public sealed class CopyFromCustomizePlusButton(FilenameService files) : BaseIconButton<AwesomeIcon>
{
    public override AwesomeIcon Icon
        => FontAwesomeIcon.Sync;

    /// <summary>Not needed while both are kept the same: then everything comes along at every start.</summary>
    public override bool IsVisible
        => !CustomizePlusSame.IsOn(files.ConfigurationDirectory);

    public override bool HasTooltip
        => true;

    public override void DrawTooltip()
        => Im.Text("Copy your templates and profiles from Customize+ again."u8);

    public override void OnClick()
        => Im.Popup.Open("##CopyFromCustomizePlus"u8);

    protected override void PostDraw()
    {
        using var menu = Im.Popup.Begin("##CopyFromCustomizePlus"u8);
        if (menu)
            CustomizePlusCopy.Draw(files.ConfigurationDirectory);
    }
}
