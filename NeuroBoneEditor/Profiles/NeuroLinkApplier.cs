using NeuroBoneEditor.Features.Sculpt;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using Penumbra.GameData.Actors;

namespace NeuroBoneEditor.Profiles;

/// <summary>Puts NeuroLink presets on, for the NeuroLink tab and at login.</summary>
public sealed class NeuroLinkApplier(
    ProfileManager _profileManager,
    NeuroPresetStore _store,
    NeuroLinkPlugins _plugins,
    SculptPresetStore _sculpts,
    ClothesStore _clothes,
    SculptLive _sculptLive,
    ActorManager _actors,
    IObjectTable _objectTable,
    IDalamudPluginInterface _pi,
    Logger _logger)
{
    /// <summary>How the last preset went.</summary>
    public string Status { get; private set; } = string.Empty;

    public NeuroPreset? LastApplied { get; private set; }

    /// <summary>When a preset was put on last, as <see cref="Environment.TickCount64"/>.</summary>
    public long AppliedAt { get; private set; }

    /// <summary>Whether the plugins that a preset needs answer already.</summary>
    public bool IsReady(NeuroPreset preset)
    {
        try
        {
            if (preset.CollectionId != Guid.Empty || preset.WantedCollection.Length > 0)
                new global::Penumbra.Api.IpcSubscribers.GetCollections(_pi).Invoke();
            if (preset.DesignIds.Count > 0)
                new global::Glamourer.Api.IpcSubscribers.GetDesignList(_pi).Invoke();
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>Looks up collections and titles that are only known by name.</summary>
    public void FindWanted(IReadOnlyList<NeuroPreset> presets)
    {
        var changed = false;
        if (presets.Any(p => p.WantedCollection.Length > 0))
        {
            try
            {
                var collections = new global::Penumbra.Api.IpcSubscribers.GetCollections(_pi).Invoke();
                foreach (var preset in presets.Where(p => p.WantedCollection.Length > 0))
                {
                    var id = collections.Where(c => c.Value == preset.WantedCollection).Select(c => c.Key).FirstOrDefault();
                    if (id == Guid.Empty)
                        continue;

                    (preset.CollectionId, preset.WantedCollection, changed) = (id, string.Empty, true);
                }
            }
            catch (Exception ex)
            {
                _logger.Debug($"NeuroLink could not look up collections: {ex.Message}");
            }
        }

        if (presets.Any(p => p.WantedTitle.Length > 0))
        {
            var titles = _plugins.AllTitles();
            foreach (var preset in presets.Where(p => p.WantedTitle.Length > 0))
            {
                if (titles.TryGetValue(preset.WantedTitle, out var data))
                    (preset.TitleData, preset.WantedTitle, changed) = (data, string.Empty, true);
            }
        }

        if (changed)
            _store.Save();
    }

    /// <summary>Puts everything that is linked in a preset on the character of the player.</summary>
    public void Apply(NeuroPreset preset)
    {
        var player = _objectTable.LocalPlayer;
        if (player == null)
        {
            Status = "Your character is not loaded yet.";
            return;
        }

        AppliedAt = Environment.TickCount64;
        _plugins.Refresh(player);
        FindWanted([preset]);
        var index = (int)player.ObjectIndex;
        var results = new List<string>();
        var redraw = false;
        if (preset.WantedCollection.Length > 0)
            results.Add($"Penumbra: could not find the collection \"{preset.WantedCollection}\"");
        if (preset.WantedTitle.Length > 0)
            results.Add($"Honorific: could not find the title \"{preset.WantedTitle}\"");

        if (preset.CollectionId != Guid.Empty)
        {
            try
            {
                var (code, _) = new global::Penumbra.Api.IpcSubscribers.SetCollectionForObject(_pi).Invoke(index, preset.CollectionId);
                results.Add($"Penumbra: {code}");
                redraw = code == global::Penumbra.Api.Enums.PenumbraApiEc.Success;
            }
            catch (Exception ex)
            {
                results.Add("Penumbra: failed");
                _logger.Error($"NeuroLink Penumbra step failed: {ex}");
            }
        }

        // In order, so a later design covers what an earlier one changed. One that fails does not stop the others.
        for (var i = 0; i < preset.DesignIds.Count; i++)
        {
            var label = preset.DesignIds.Count == 1 ? "Glamourer" : $"Glamourer design {i + 1}";
            try
            {
                var code = new global::Glamourer.Api.IpcSubscribers.ApplyDesign(_pi).Invoke(preset.DesignIds[i], index);
                results.Add($"{label}: {code}");
            }
            catch (Exception ex)
            {
                results.Add($"{label}: failed");
                _logger.Error($"NeuroLink Glamourer step failed: {ex}");
            }
        }

        if (preset.ProfileId != Guid.Empty)
        {
            try
            {
                // Look the profiles up, as a preset can still point to one that was deleted.
                var profile = _profileManager.Profiles.FirstOrDefault(p => p.UniqueId == preset.ProfileId);
                if (profile == null)
                {
                    results.Add("NeuroProfiles: this profile no longer exists");
                }
                else
                {
                    var linked = _store.Presets.Select(p => p.ProfileId).ToHashSet();
                    foreach (var other in _profileManager.Profiles.Where(p => p != profile && linked.Contains(p.UniqueId)).ToList())
                        _profileManager.SetEnabled(other, false);

                    _profileManager.SetEnabled(profile, true);

                    // A profile only shows on the characters in its own list.
                    var added = profile != _profileManager.DefaultProfile && profile != _profileManager.DefaultLocalPlayerProfile
                        && _profileManager.AddCharacter(profile, _actors.GetCurrentPlayer());
                    results.Add(added ? "NeuroProfiles: profile enabled, and this character added to it" : "NeuroProfiles: profile enabled");
                }
            }
            catch (Exception ex)
            {
                results.Add("NeuroProfiles: failed");
                _logger.Error($"NeuroLink body shape step failed: {ex}");
            }
        }

        // Mods of another collection only show once the character is drawn again.
        if (redraw)
        {
            try
            {
                new global::Penumbra.Api.IpcSubscribers.RedrawObject(_pi).Invoke(index);
            }
            catch (Exception ex)
            {
                _logger.Error($"NeuroLink could not redraw the character: {ex}");
            }
        }

        if (preset.SculptId == Guid.Empty)
        {
            // None means none: the sculpt of the look before this one does not belong to it.
            if (_sculpts.Settings.Shown != Guid.Empty)
            {
                _sculptLive.HideSculpt();
                results.Add("NeuroSculpt: taken off");
            }
        }
        else
        {
            // After the collection and the outfit, as the sculpt is made for the models those bring.
            if (preset.SculptId == NeuroPreset.NoSculpt)
            {
                _sculptLive.HideSculpt();
                results.Add("NeuroSculpt: taken off");
            }
            else if (!_sculpts.Settings.WarningAccepted)
            {
                results.Add("NeuroSculpt: skipped, read the warning in the NeuroSculpt tab first");
            }
            else if (_sculpts.Find(preset.SculptId) is { } sculpt)
            {
                _sculptLive.Show(sculpt);
                results.Add("NeuroSculpt: put on");
            }
            else
            {
                results.Add("NeuroSculpt: this sculpt no longer exists");
            }
        }

        if (preset.ClothesIds.Count == 0)
        {
            if (_sculpts.Settings.ShownClothes.Count > 0)
            {
                _sculptLive.ShowClothes([]);
                results.Add("NeuroFit: taken off");
            }
        }
        else
        {
            var found = preset.ClothesIds.Where(id => _clothes.Find(id) != null).ToList();
            if (preset.ClothesIds.Contains(NeuroPreset.NoSculpt))
            {
                _sculptLive.ShowClothes([]);
                results.Add("NeuroFit: taken off");
            }
            else if (!_sculpts.Settings.WarningAccepted)
            {
                results.Add("NeuroFit: skipped, read the warning in the NeuroFit tab first");
            }
            else
            {
                _sculptLive.ShowClothes(found);
                var lost = preset.ClothesIds.Count - found.Count;
                results.Add(lost == 0 ? $"NeuroFit: {found.Count} put on" : $"NeuroFit: {found.Count} put on, {lost} no longer exist");
            }
        }

        void Step(string plugin, bool linked, Func<string> run)
        {
            if (!linked)
                return;

            try
            {
                results.Add($"{plugin}: {run()}");
            }
            catch (Exception ex)
            {
                results.Add($"{plugin}: failed, is it loaded?");
                _logger.Error($"NeuroLink {plugin} step failed: {ex}");
            }
        }

        // Like the profiles: what the other presets put on is taken off first, so two looks do not pile up.
        Step("Honorific", !string.IsNullOrEmpty(preset.TitleData), () => _plugins.ApplyTitle(index, preset.TitleData));
        Step("Moodles", preset.MoodleId != Guid.Empty, () => _plugins.ApplyMoodle(player, preset.MoodleId,
            _store.Presets.Select(p => p.MoodleId).Where(id => id != Guid.Empty && id != NeuroPreset.NoMoodle && id != preset.MoodleId).Distinct()));
        Step("Loci", preset.LociId != Guid.Empty, () => _plugins.ApplyLoci(preset.LociId,
            _store.Presets.Select(p => p.LociId).Where(id => id != Guid.Empty && id != preset.LociId).Distinct()));

        if (results.Count > 0)
            LastApplied = preset;

        Status = results.Count == 0 ? "This preset has nothing linked yet." : $"Applied {preset.Name}: " + string.Join(", ", results);
    }
}
