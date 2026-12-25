using NeuroBoneEditor.Configuration.Data;

namespace NeuroBoneEditor.UI.Windows;

/// <summary>The update history of the Neuro Bone Editor. The older history of Customize+ itself is in its own repository.</summary>
public class NeuroChangeLog
{
    public const int LastChangelogVersion = 0;

    /// <summary>The number that was saved for "seen everything" while every small version still had its own entry.</summary>
    private const int OldLastVersion = 43;

    /// <summary>How many of the entries below that number stood for.</summary>
    private const int SeenWithOld = 3;

    /// <summary>
    /// How many entries there were at the last BIG version, itself included. Only for that one the window opens by itself, once.
    /// </summary>
    private const int LastBigVersion = 4;

    // Oldest first, new ones at the end. A small version only gets an entry for a new function, and that one stays until the next big version.
    // Then its lines go into the entry of the big version, so only big version numbers are left.
    private static readonly Action<Changelog>[] Versions = { Add0_1_0_0, Add0_2_0_0, Add0_3_0_0, Add0_3_1_2, Add0_3_1_11 };

    private readonly PluginConfiguration _configuration;
    public readonly Changelog Changelog;

    public NeuroChangeLog(PluginConfiguration configuration)
    {
        _configuration = configuration;
        Changelog = new Changelog("Neuro Bone Editor update history", ConfigData, Save);
        foreach (var add in Versions)
            add(Changelog);
    }

    private (int, ChangeLogDisplayType) ConfigData()
    {
        var seen = _configuration.ChangelogSettings.LastSeenVersion;
        // A higher number is from before the list was tidied. Who had seen it all then only gets what came after.
        if (seen > Versions.Length)
            seen = seen == OldLastVersion ? SeenWithOld : 0;
        return (seen < LastBigVersion ? seen : Versions.Length, _configuration.ChangelogSettings.ChangeLogDisplayType);
    }

    private void Save(int version, ChangeLogDisplayType type)
    {
        _configuration.ChangelogSettings.LastSeenVersion = version;
        _configuration.ChangelogSettings.ChangeLogDisplayType = type;
        _configuration.Save();
    }

    // Behind every line: the version it came in.
    private static void Add0_1_0_0(Changelog log)
        => log.NextVersion("Version 0.1 - The start"u8)
            .RegisterEntry("Made from Customize+ 2.2.1.3 by Risa and contributors. It works on its own, without Customize+. (0.1.1.1)"u8)
            .RegisterHighlight("Edit bones in a 3D view of your character: click a dot, then move, turn or resize it. (0.1.1.1)"u8)
            .RegisterEntry("NeuroLink: one preset puts on your profile, Glamourer design, Penumbra collection, title and moodles together. (0.1.1.1)"u8)
            .RegisterHighlight("NeuroSculpt: shape your body, face, ears and tail with brushes. (0.1.1.4)"u8);

    private static void Add0_2_0_0(Changelog log)
        => log.NextVersion("Version 0.2 - Shape your body"u8)
            .RegisterEntry("NeuroSculpt: shape your hair too. (0.2.0.0)"u8)
            .RegisterEntry("Your sculpted shape can be seen by others over Lightless and PlayerSync. (0.2.0.3) The settings show the steps for Lightless. (0.2.1.2)"u8)
            .RegisterEntry("Fitting clothes and stitching mods moved to its own plugin, Neuro Stitch. (0.2.1.1)"u8)
            .RegisterEntry("Import a pose file into a template, and choose which parts to take. (0.2.1.1)"u8)
            .RegisterHighlight("NeuroSculpt: Whole part moves, turns or resizes one ear, a horn or the tail. (0.2.1.5)"u8)
            .RegisterEntry("NeuroSculpt: new brushes Pinch, Flatten and Protect, and hold Before to see your body without the sculpt. (0.2.1.8)"u8)
            .RegisterEntry("NeuroSculpt: new brushes Puff and Crease. (0.2.1.9)"u8);

    private static void Add0_3_0_0(Changelog log)
        => log.NextVersion("Version 0.3 - See your whole look"u8)
            .RegisterHighlight("Your own body in 3D on every page, with the pages in a menu on the left. (0.3.0.0)"u8)
            .RegisterEntry("NeuroLink: see the whole look before you put it on: body, clothes, hair, title and moodles. (0.3.0.0)"u8)
            .RegisterEntry("NeuroTemplates: a ruler next to your body, and the circle and square of the Vitruvian Man to compare sizes. (0.3.0.0)"u8)
            .RegisterEntry("Customize+: keep your templates and profiles the same in both plugins. It makes a backup first. (0.3.0.0)"u8)
            .RegisterEntry("The ruler can also count in feet and inches. (0.3.0.6)"u8)
            .RegisterEntry("NeuroLink: camera presets of Cammy. (0.3.0.8)"u8)
            .RegisterEntry("Whipped since the start: 47 neuros, 847 min in total (about 14 hours)."u8);

    private static void Add0_3_1_11(Changelog log)
        => log.NextVersion("Version 0.3.1 - NeuroLink: pick an idle"u8)
            .RegisterHighlight("NeuroLink: pick which idle you stand in when you put on a preset. (0.3.1.11)"u8)
            .RegisterEntry("NeuroLink: click a design to open it in Glamourer. (0.3.1.11)"u8)
            .RegisterEntry("Settings, Preview: show your presets with or without their clothes. (0.3.1.11)"u8);

    private static void Add0_3_1_2(Changelog log)
        => log.NextVersion("Version 0.3.1 - Please test: feet on the ground"u8)
            .RegisterHighlight("Feet always on the ground (Settings, Your feet): measures your shoes and sets your height by itself. Needs Simple Heels. (0.3.1.1)"u8)
            .RegisterEntry("It is off until you turn it on. Your saved heights in Simple Heels are not changed."u8)
            .RegisterEntry("Please try heels, flats, bare feet, dancing and sitting, and ask a synced friend if your feet touch the ground for them too."u8)
            .RegisterEntry("A shoe floats or sinks? Tell me which one, and the number below the switch."u8);
}
