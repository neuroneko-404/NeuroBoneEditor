using NeuroBoneEditor.Profiles;
using NeuroBoneEditor.Profiles.Data;

namespace NeuroBoneEditor.UI.Windows.MainWindow.Tabs.Profiles.Controls;

/// <summary>Right-click menu of a profile: puts the profile in a NeuroLink preset.</summary>
public sealed class AddToNeuroPresetMenu(NeuroPresetStore store, ProfileManager profiles) : BaseButton<IFileSystemData>
{
    /// <inheritdoc/>
    public override ReadOnlySpan<byte> Label(in IFileSystemData _)
        => "Add to NeuroLink preset"u8;

    /// <inheritdoc/>
    public override bool DrawMenuItem(in IFileSystemData data)
    {
        var profile = (Profile)data.Value;
        using var menu = Im.Menu.Begin(Label(data), !profile.IsTemporary);
        if (!menu)
            return false;

        if (Im.Menu.Item("New preset with this profile"u8))
        {
            store.Add(new NeuroPreset { Name = profile.Name, ProfileId = profile.UniqueId });
            return true;
        }

        if (store.Presets.Count > 0)
            Im.Separator();

        for (var i = 0; i < store.Presets.Count; i++)
        {
            var preset = store.Presets[i];

            // The copied ones can be over a hundred, far too many for a menu.
            if (preset.Group.Length > 0)
                continue;

            var linked = preset.ProfileId == profile.UniqueId;

            // A preset holds one profile, so say so if another one would be swapped out.
            var old = linked ? null : profiles.Profiles.FirstOrDefault(p => p.UniqueId == preset.ProfileId);
            var text = old == null ? preset.Name : $"{preset.Name} (replaces {old.Name})";
            if (!Im.Menu.Item($"{text}###neuroPreset{i}", linked))
                continue;

            store.SetProfile(preset, profile);
            return true;
        }

        return false;
    }
}
