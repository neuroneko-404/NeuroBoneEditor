using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace NeuroBoneEditor.Core.Services;

/// <summary>Copying from Customize+: this file looks which profiles are on there.</summary>
public static partial class CustomizePlusImport
{
    /// <summary>
    /// The profiles that are on in Customize+ itself. While both plugins are on, those count on top of the ones here.
    /// </summary>
    /// <returns>How many, and the characters to name to turn them off: Customize+ turns off every profile of a character at once.</returns>
    public static (int On, List<string> Characters) ProfilesOn(string ownDirectory)
    {
        var (on, characters) = (0, new List<string>());
        if (SourceOf(ownDirectory) is not { } source || !Directory.Exists(Path.Combine(source, "profiles")))
            return (0, characters);

        var defaults = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var settings = source + ".json";
            if (File.Exists(settings))
            {
                var data = Read(settings);
                // Switched off in its own settings: then it changes nobody.
                if (data.Value<bool?>("PluginEnabled") == false)
                    return (0, characters);

                foreach (var key in new[] { "DefaultProfile", "DefaultLocalPlayerProfile" })
                    if (data[key]?.ToString() is { Length: > 0 } id)
                        defaults.Add(id);
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
            // Then only the profiles themselves are looked at.
        }

        foreach (var file in Directory.EnumerateFiles(Path.Combine(source, "profiles"), "*.json", SearchOption.TopDirectoryOnly))
            try
            {
                var profile = Read(file);
                if (profile.Value<bool?>("Enabled") != true)
                    continue;

                var people = profile["Characters"] as JArray ?? [];
                if (people.Count == 0 && !defaults.Contains(profile["UniqueId"]?.ToString() ?? string.Empty))
                    continue;

                ++on;
                var names = people.OfType<JObject>().Where(c => c["Type"]?.ToString() == "Player").Select(c => c["PlayerName"]?.ToString())
                    .Where(n => !string.IsNullOrWhiteSpace(n) && !n.Contains(',')).ToList();
                if (names.Count > 0 && !names.Any(n => characters.Contains(n!)))
                    characters.Add(names[0]!);
            }
            catch (Exception ex) when (ex is IOException or JsonException)
            {
                // Customize+ can not read it either.
            }

        return (on, characters);
    }
}
