using NeuroBoneEditor.Core.Services;
using Dalamud.Interface;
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

    public override void Draw()
    {
        if (_helper.State != SyncHelperService.HelperState.On)
        {
            Im.TextWrapped("You use Lightless. Your friends can not see your body and face shape yet, and you can not see theirs."u8);
            Im.Line.New();
        }

        DrawSteps();
        Im.Line.New();
        if (_helper.State == SyncHelperService.HelperState.On)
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
                Im.TextWrapped("Customize+ is on. Turn Customize+ off in the plugin list: Neuro Bone Editor replaces it."u8);
                return;
        }

        if (!_helper.LightlessOn)
        {
            Im.TextWrapped("Only needed with Lightless, and Lightless is not on."u8);
            return;
        }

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
        Im.TextWrapped("- Keep Customize+ off. Neuro Bone Editor replaces it."u8);
        Im.TextWrapped("- You only do this once. Updates of Neuro Bone Editor do not change it."u8);
    }
}
