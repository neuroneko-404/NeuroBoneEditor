using NeuroBoneEditor.Core.Services;
using NeuroBoneEditor.UI.Windows.Controls;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Plugin;
using LunaWindow = Luna.Window;
using WindowSizeConstraints = Dalamud.Interface.Windowing.WindowSizeConstraints;

namespace NeuroBoneEditor.UI.Windows;

/// <summary>
/// The steps to turn on body shapes in Lightless. Opens by itself once every start of the game while Lightless is on and
/// this is not set up yet. The settings show the same steps.
/// </summary>
public sealed class SyncHelperWindow : LunaWindow, IDisposable
{
    private readonly SyncHelperService _helper;
    private readonly IDalamudPluginInterface _pluginInterface;
    private bool _pathCopied;
    private bool _linkCopied;

    public SyncHelperWindow(SyncHelperService helper, IDalamudPluginInterface pluginInterface)
        : base("Body shapes in Lightless###NeuroSyncHelper")
    {
        _helper = helper;
        _pluginInterface = pluginInterface;
        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(620, 460),
            MaximumSize = new Vector2(1200, 900),
        };
        _helper.SetupNeeded += OnSetupNeeded;
    }

    public void Dispose()
        => _helper.SetupNeeded -= OnSetupNeeded;

    private void OnSetupNeeded()
        => IsOpen = true;

    /// <summary>What to do so friends see your body in Lightless, or that it is done.</summary>
    public override void Draw()
    {
        if (!_helper.Done)
        {
            Im.TextWrapped("You use Lightless. Your friends can not see your body and face shape yet, and you can not see theirs."u8);
            Im.Line.New();
        }

        DrawSteps();
        Im.Line.New();
        if (_helper.Done)
        {
            if (Im.Button("Close"u8))
                IsOpen = false;
            return;
        }

        if (Im.Button("Later"u8))
            IsOpen = false;
        Im.Line.Same();
        if (Im.Button("Do not ask again"u8))
        {
            _helper.SetEnabled(false);
            IsOpen = false;
        }

        Im.TextWrapped("You find this again in the settings, under Other plugins."u8);
    }

    /// <summary>What is still to do, or that it is done.</summary>
    public void DrawSteps()
    {
        switch (_helper.State)
        {
            case SyncHelperService.HelperState.On:
                Im.TextWrapped("Done, it is on. You do not need to install or turn on anything else."u8);
                // Only needed once, so it is folded away.
                using (var more = Im.Tree.Node("What has to stay on"u8))
                {
                    if (more)
                    {
                        Im.TextWrapped("Disconnect and connect Lightless once. Your friend needs \"Done\" here too."u8);
                        DrawKeepOn();
                    }
                }

                return;
            case SyncHelperService.HelperState.Off:
                Im.TextWrapped("Almost done: Neuro Sync Helper is installed, but it is off."u8);
                if (Im.Button("Turn it on"u8))
                    _helper.SetEnabled(true);
                return;
            case SyncHelperService.HelperState.RealCustomizePlus:
                Im.TextWrapped("Customize+ is on too. That is fine, but choose this first:"u8);
                DrawUseCustomizePlus(NeuroStyle.Action);
                Im.TextWrapped("Or turn Customize+ off in the plugin list. Then you see the steps to do it without Customize+."u8);
                return;
            case SyncHelperService.HelperState.WithCustomizePlus:
                DrawWithCustomizePlus();
                return;
            case SyncHelperService.HelperState.CustomizePlusOff:
                Im.TextWrapped("Almost done: you chose to use Customize+ for this, but Customize+ is off."u8);
                if (NeuroStyle.Button("Turn Customize+ on", "customizepluson", NeuroStyle.Action, Wide))
                    _helper.TurnOnCustomizePlus();
                DrawWithoutCustomizePlus();
                return;
            case SyncHelperService.HelperState.CustomizePlusMissing:
                DrawInstallCustomizePlus();
                DrawWithoutCustomizePlus();
                return;
        }

        if (!_helper.LightlessOn)
        {
            Im.TextWrapped("Only needed with Lightless, and Lightless is not on."u8);
            return;
        }

        if (_helper.CustomizePlusThere)
        {
            Im.TextWrapped("Not on yet. You have Customize+, so this is the easy way:"u8);
        }
        else
        {
            Im.TextWrapped("Not on yet. The easy way is with Customize+. Press this, and you see how to get it:"u8);
        }

        DrawUseCustomizePlus(NeuroStyle.Action);
        using var other = Im.Tree.Node("Or without Customize+ (more steps)"u8);
        if (other)
            DrawHelperSteps();
    }

    // Customize+ is not in the list of Dalamud itself, so not everyone finds it there.
    private const string CustomizePlusLink = "https://raw.githubusercontent.com/Aether-Tools/DalamudPlugins/main/repo.json";

    /// <summary>The step to install Customize+, which Lightless looks for.</summary>
    private void DrawInstallCustomizePlus()
    {
        Im.TextWrapped("Almost done: Customize+ is not installed yet."u8);
        if (NeuroStyle.Button("Open the plugin list", "findcustomizeplus", NeuroStyle.Action, Wide))
            _pluginInterface.OpenPluginInstallerTo(PluginInstallerOpenKind.AllPlugins, "Customize+");
        NeuroStyle.TipNote("Install Customize+ there. This page sees it by itself and then says \"Done\".");

        using var missing = Im.Tree.Node("I do not see Customize+ in the list"u8);
        if (!missing)
            return;

        if (NeuroStyle.Button("1. Copy the link of Customize+", "copycustomizeplus", NeuroStyle.Clipboard, Wide))
        {
            Im.Clipboard.Set(CustomizePlusLink);
            _linkCopied = true;
        }

        if (_linkCopied)
        {
            Im.Line.Same();
            Im.Text("Copied."u8);
        }

        if (NeuroStyle.Button("2. Open the Dalamud settings", "repocustomizeplus", NeuroStyle.Choice, Wide))
            _pluginInterface.OpenDalamudSettingsTo(SettingsOpenKind.Experimental);
        Im.TextWrapped("3. Look for \"Custom Plugin Repositories\". Click the empty box there and press Ctrl+V."u8);
        Im.TextWrapped("4. Press the + next to it, then the save button at the bottom right."u8);
        Im.TextWrapped("5. Come back here and open the plugin list again."u8);
    }

    private static Vector2 Wide
        => new(300f * ImGuiHelpers.GlobalScale, 0);

    private void DrawUseCustomizePlus(Vector4 color)
    {
        if (NeuroStyle.Button("Use Customize+ for Lightless", "usecustomizeplus", color, Wide))
            _helper.UseCustomizePlus(true);
        NeuroStyle.TipNote("Lightless only works when Customize+ is on. So Customize+ just stays on, and Neuro Bone Editor makes the body shapes.");
    }

    private void DrawWithoutCustomizePlus()
    {
        if (NeuroStyle.Button("Do it without Customize+", "nocustomizeplus", NeuroStyle.Choice, Wide))
            _helper.UseCustomizePlus(false);
    }

    /// <summary>All is on. Warns when profiles are on in Customize+ too.</summary>
    private void DrawWithCustomizePlus()
    {
        Im.TextWrapped("Done, it is on. Customize+ stays on, and Neuro Bone Editor makes the body shapes."u8);
        if (_helper.ProfilesOnThere is var on and > 0)
        {
            NeuroStyle.Problem(on == 1
                ? "1 profile is on in Customize+ too. Body shapes can then count twice and look too big or too small."
                : $"{on} profiles are on in Customize+ too. Body shapes can then count twice and look too big or too small.");
            if (_helper.SomeStayedOn)
                Im.TextWrapped("This did not work for all of them. Open Customize+ and turn them off there, then press Look again."u8);
            if (NeuroStyle.Button("Turn them off in Customize+", "profilesoff", NeuroStyle.Action, Wide))
                _helper.TurnOffProfilesThere();
            NeuroStyle.TipNote("Nothing is deleted, and your profiles here stay on. It takes about 5 seconds.");
            if (NeuroStyle.Button("Look again", "lookagain", NeuroStyle.Choice, Wide))
                _helper.LookAtProfilesThere();
        }

        using var more = Im.Tree.Node("Good to know"u8);
        if (!more)
            return;

        Im.TextWrapped("- Disconnect and connect Lightless once."u8);
        Im.TextWrapped("- Leave Customize+ on, but do not turn on profiles there. Use the ones here."u8);
        Im.TextWrapped("- If you turn Neuro Bone Editor off, also turn Customize+ off and on once. Otherwise Lightless gets no body shapes."u8);
        DrawWithoutCustomizePlus();
    }

    /// <summary>The steps for the helper file, for those who do not want Customize+ on.</summary>
    private void DrawHelperSteps()
    {
        if (_helper.HelperFile is not { } file)
        {
            Im.TextWrapped("The helper file could not be made. Restart the game and look again."u8);
            return;
        }

        Im.TextWrapped("Not on yet. Do these steps once. You do not need to download or install anything."u8);
        if (Im.Button("1. Copy the path"u8))
        {
            Im.Clipboard.Set(file);
            _pathCopied = true;
        }

        if (_pathCopied)
        {
            Im.Line.Same();
            Im.Text("Copied."u8);
        }

        if (Im.Button("2. Open the Dalamud settings"u8))
            _pluginInterface.OpenDalamudSettingsTo(SettingsOpenKind.Experimental);
        Im.TextWrapped("3. There, tick \"Enable Developer Mode\". Without it you do not see the next box."u8);
        Im.TextWrapped("4. Right below that is \"Dev Plugin Locations\". Click the empty box there and press Ctrl+V."u8);
        Im.TextWrapped("    Not in the box under \"Custom Plugin Repositories\": that one is for website links."u8);
        Im.TextWrapped("5. Press the + next to it, then the save button at the bottom right."u8);
        Im.TextWrapped("6. Come back here and wait 10 seconds. It turns on by itself and says \"Done\"."u8);
        Im.Line.New();
        DrawKeepOn();
    }

    /// <summary>What has to stay as it is afterwards.</summary>
    private static void DrawKeepOn()
    {
        Im.TextWrapped("Good to know:"u8);
        Im.TextWrapped("- Leave \"Enable Developer Mode\" on. If you turn it off, this stops working the next time you start the game."u8);
        Im.TextWrapped("- Leave the path in \"Dev Plugin Locations\", and leave Neuro Sync Helper on in the plugin list."u8);
        Im.TextWrapped("- Keep Customize+ off, or press \"Use Customize+ for Lightless\" when you see it here."u8);
        Im.TextWrapped("- You only do this once. Updates of Neuro Bone Editor do not change it."u8);
    }
}
