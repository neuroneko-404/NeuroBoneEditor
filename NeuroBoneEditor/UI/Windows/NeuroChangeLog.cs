using NeuroBoneEditor.Configuration.Data;

namespace NeuroBoneEditor.UI.Windows;

/// <summary>The update history of the Neuro Bone Editor. The older history of Customize+ itself is in its own repository.</summary>
public class NeuroChangeLog
{
    public const int LastChangelogVersion = 0;

    /// <summary>
    /// How many versions there were at the last BIG one, itself included. Only for that one the window opens by itself, once.
    /// Small versions leave this as it is: they are in the list, but nothing pops up for them.
    /// </summary>
    private const int LastBigVersion = 43;

    // Oldest first. Put new versions at the end.
    private static readonly Action<Changelog>[] Versions =
    {
        Add0_1_1_1,
        Add0_1_1_2,
        Add0_1_1_3,
        Add0_1_1_4,
        Add0_1_1_5,
        Add0_1_1_6,
        Add0_1_1_7,
        Add0_1_1_8,
        Add0_1_1_9,
        Add0_1_2_0,
        Add0_1_2_1,
        Add0_1_2_2,
        Add0_1_2_3,
        Add0_1_2_4,
        Add0_1_2_5,
        Add0_1_2_6,
        Add0_1_2_7,
        Add0_1_2_8,
        Add0_1_2_9,
        Add0_1_3_0,
        Add0_2_0_0,
        Add0_2_0_1,
        Add0_2_0_2,
        Add0_2_0_3,
        Add0_2_0_4,
        Add0_2_0_5,
        Add0_2_0_6,
        Add0_2_0_7,
        Add0_2_0_8,
        Add0_2_0_9,
        Add0_2_1_0,
        Add0_2_1_1,
        Add0_2_1_2,
        Add0_2_1_3,
        Add0_2_1_4,
        Add0_2_1_5,
        Add0_2_1_6,
        Add0_2_1_7, Add0_2_1_8, Add0_2_1_9, Add0_2_1_10, Add0_2_1_11, Add0_3_0_0
    };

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
        // A higher number than there are versions was saved while this still was the Customize+ history. Start over then.
        var seen = _configuration.ChangelogSettings.LastSeenVersion;
        if (seen > Versions.Length)
            seen = 0;
        return (seen < LastBigVersion ? seen : Versions.Length, _configuration.ChangelogSettings.ChangeLogDisplayType);
    }

    private void Save(int version, ChangeLogDisplayType type)
    {
        _configuration.ChangelogSettings.LastSeenVersion = version;
        _configuration.ChangelogSettings.ChangeLogDisplayType = type;
        _configuration.Save();
    }

    private static void Add0_1_1_1(Changelog log)
        => log.NextVersion("Version 0.1.1.1 - Early build"u8)
            .RegisterImportant("This is an early build. Expect bugs and unfinished parts, and keep copies of templates you care about."u8)
            .RegisterEntry("Forked from Customize+ 2.2.1.3, made by Risa and contributors."u8)
            .RegisterHighlight("Neuro Bone Creator"u8)
            .RegisterEntry("3D view of your character that follows your bone edits live."u8, 1)
            .RegisterEntry("Click a bone dot to edit it, with a move, rotate and scale gizmo and a small values panel."u8, 1)
            .RegisterEntry("T-pose button, body part tabs, and options to show or hide gear and model parts."u8, 1)
            .RegisterEntry("Bone filter per group, including YAS and IVCS bones."u8, 1)
            .RegisterEntry("Copy and paste edits per body part."u8, 1)
            .RegisterEntry("The original bone list is still there as Classic Table."u8, 1)
            .RegisterHighlight("NeuroLink"u8)
            .RegisterEntry("Presets that apply a profile, Glamourer design, Penumbra collection, Honorific title, Moodles and Loci together."u8, 1)
            .RegisterEntry("Right-click a profile to add it to a preset."u8, 1)
            .RegisterHighlight("New look"u8)
            .RegisterEntry("Redesigned Profiles page that explains in words what is active and why."u8, 1)
            .RegisterEntry("Color-coded buttons: pink is selected, blue is a choice."u8, 1)
            .RegisterEntry("Cleaner Settings page, now the last tab."u8, 1)
            .RegisterEntry("Whipped: nobody kept the time back then."u8);

    private static void Add0_1_1_2(Changelog log)
        => log.NextVersion("Version 0.1.1.2 - Early build"u8)
            .RegisterEntry("Bone editing now always starts on the character you are playing."u8)
            .RegisterEntry("Turn this off under Change preview character, or in Settings, to keep the last character you picked."u8, 1)
            .RegisterEntry("Whipped: nobody kept the time back then."u8);

    private static void Add0_1_1_3(Changelog log)
        => log.NextVersion("Version 0.1.1.3 - Early build"u8)
            .RegisterImportant("Neuro Bone Editor is a standalone plugin. It does not need Customize+ and is not linked to it."u8)
            .RegisterEntry("It only copies your Customize+ profiles and templates into a folder called Customize+. Copied profiles start switched off."u8, 1)
            .RegisterEntry("Your originals stay as they are. Changes you make here do not show up in Customize+, or the other way around."u8, 1)
            .RegisterImportant("Copy per category is not the same as copying a whole template."u8)
            .RegisterEntry("Whole template: copies everything. Importing it makes a new template."u8, 1)
            .RegisterEntry("Per category, like Copy Face: copies only the bones you edited in that category."u8, 1)
            .RegisterEntry("Paste puts them into the template you are editing now. It replaces those bones and leaves all others alone."u8, 1)
            .RegisterEntry("Bones always go back to where they came from. Copied face bones stay face bones, whichever category you paste in."u8, 1)
            .RegisterEntry("The two kinds do not mix: use Paste for a category, and the import button for a whole template."u8, 1)
            .RegisterEntry("Pasted something wrong? One undo takes the whole paste back."u8, 1)
            .RegisterEntry("Whipped: nobody kept the time back then."u8);

    private static void Add0_1_1_4(Changelog log)
        => log.NextVersion("Version 0.1.1.4 - Experimental sculpting"u8)
            .RegisterImportant("BE EXTREMELY CAREFUL with the new Sculpt tab, and MAKE A BACKUP FIRST."u8)
            .RegisterEntry("It is experimental and has barely been tested in the game. It can look wrong, and it could crash your game."u8, 1)
            .RegisterEntry("Close the game, then copy your Penumbra mod folder and the XIVLauncher pluginConfigs folder to a safe place."u8, 1)
            .RegisterEntry("Something looks wrong? Press Take off in the Sculpt tab, or turn this plugin off."u8, 1)
            .RegisterHighlight("New: Sculpt tab"u8)
            .RegisterEntry("Shape the skin of your body, face, ears and tail with brushes: Pull out, Push in, Grab, Smooth, Relax and Restore."u8, 1)
            .RegisterEntry("Sculpts have their own presets. They are separate from your bone templates and profiles."u8, 1)
            .RegisterEntry("Your mods are not edited. The plugin makes its own copies, and Penumbra loads those for as long as the sculpt is on."u8, 1)
            .RegisterEntry("Other characters that use the same Penumbra collection as you can get the sculpt too."u8, 1)
            .RegisterEntry("Whipped: nobody kept the time back then."u8);

    private static void Add0_1_1_5(Changelog log)
        => log.NextVersion("Version 0.1.1.5 - Pose Editor"u8)
            .RegisterImportant("The Pose Editor is new and has barely been tested in the game. Keep copies of templates you care about."u8)
            .RegisterHighlight("New: Pose Editor tab"u8)
            .RegisterEntry("Take the expression or pose your character has right now, also in group pose, or open a .pose file."u8, 1)
            .RegisterEntry("Positions and rotations come along too, not only sizes."u8, 1)
            .RegisterEntry("Edit it in a 3D view with a move, rotate and scale gizmo, mirroring, undo and redo."u8, 1)
            .RegisterEntry("Save it as a template to wear, or as a .pose file for other tools."u8, 1)
            .RegisterEntry("Expression templates are added on top of the game's own expressions. Body poses only look right while standing still."u8, 1)
            .RegisterEntry("For a pose made on another race or face, turn off \"Take positions of the face\"."u8, 1)
            .RegisterHighlight("NeuroLink: sculpts"u8)
            .RegisterEntry("Presets can now also put on a sculpt, or take it off. Sculpting is still experimental, so make a backup first."u8, 1)
            .RegisterEntry("Whipped: nobody kept the time back then."u8);

    private static void Add0_1_1_6(Changelog log)
        => log.NextVersion("Version 0.1.1.6 - More sculpting"u8)
            .RegisterImportant("Sculpting is still experimental and has barely been tested in the game. MAKE A BACKUP FIRST."u8)
            .RegisterHighlight("Sculpt: new tools"u8)
            .RegisterEntry("Move, Rotate and Scale: click a spot on the skin, then drag the gizmo in the corner."u8, 1)
            .RegisterEntry("Bridge: fills dips, so the skin goes straight across them."u8, 1)
            .RegisterEntry("Relax now evens out skin that your sculpt stretched, and leaves untouched skin alone."u8, 1)
            .RegisterHighlight("Sculpt: clothes and hats (optional)"u8)
            .RegisterEntry("Load any mod next to your body, with the options you chose in Penumbra, or show what you wear."u8, 1)
            .RegisterEntry("Move, turn or scale each piece, such as a hat. It is saved in your sculpt preset, and your mods are not edited."u8, 1)
            .RegisterEntry("Use Show on my character to see it in the game. You have to wear the item with its mod turned on."u8, 1)
            .RegisterEntry("Whipped: nobody kept the time back then."u8);

    private static void Add0_1_1_7(Changelog log)
        => log.NextVersion("Version 0.1.1.7 - Clothes that fit"u8)
            .RegisterImportant("Sculpting and fitting are experimental and have barely been tested in the game. MAKE A BACKUP FIRST."u8)
            .RegisterEntry("Save into the mod changes the mod itself. Only use it on mods you have a copy of."u8, 1)
            .RegisterHighlight("Sculpt: Fit to my body"u8)
            .RegisterEntry("One click makes clothes follow your own body, also if they were made for another body mod."u8, 1)
            .RegisterEntry("It hangs them on the bones of the body you wear, such as those of YAS and IVCS, so they move along with the skin."u8, 1)
            .RegisterEntry("Not every outfit fits well yet: some still clip or stretch in spots. Hats, hair and rings are not fitted."u8, 1)
            .RegisterEntry("Gap sets how far above your skin they lie, Snug how much loose clothes are pulled in."u8, 1)
            .RegisterHighlight("Sculpt: shape clothes with the brushes"u8)
            .RegisterEntry("Pick a piece and press Shape it. All brushes work on it, with undo and redo."u8, 1)
            .RegisterHighlight("Clothes have their own save files"u8)
            .RegisterEntry("Clothes are no longer part of a sculpt preset, and are put on and taken off by themselves. Pieces you moved before get their own file."u8, 1)
            .RegisterEntry("Save into the mod adds your version to the mod as a new option in Penumbra, under Neuro fit. The files of the mod stay as they are, and its list of options is backed up first."u8, 1)
            .RegisterHighlight("NeuroLink: fitted clothes"u8)
            .RegisterEntry("A preset can put on as many saved clothes as you want, next to a sculpt."u8, 1)
            .RegisterEntry("Whipped: 1 neuro, about 27 min. 11 min on clothes fitting, 2 min on sculpting and mods, 13 min on the rest. The counting only started halfway."u8);

    private static void Add0_1_1_8(Changelog log)
        => log.NextVersion("Version 0.1.1.8 - Fixes for clothes"u8)
            .RegisterImportant("Sculpting and fitting are still experimental. Keep a backup of your mods."u8)
            .RegisterHighlight("Fixed"u8)
            .RegisterEntry("Save into the mod looked broken: the button was hidden under More and stayed grey without Ctrl. It is now right below Fit to my body, and one click is enough."u8, 1)
            .RegisterEntry("Black marks on fitted clothes, mostly on thin fabric with a front and a back."u8, 1)
            .RegisterEntry("Stickers, buttons and jewelry no longer get warped by a fit. Stickers lie snug on the skin, so it does not poke through."u8, 1)
            .RegisterEntry("Small things on the skin no longer leave dents and pinches in the skin around them."u8, 1)
            .RegisterEntry("Did you fit clothes in 0.1.1.7? Press Fit to my body again, and then Save into the mod again if you used that."u8, 1)
            .RegisterEntry("Saving a new shape over an old one in a mod could keep showing the old shape."u8, 1)
            .RegisterEntry("Rename and Delete of saved clothes were hard to find. They are now at the top of every save. Delete asks once more instead of needing Ctrl, also for sculpts."u8, 1)
            .RegisterHighlight("New"u8)
            .RegisterEntry("Turn the fits you saved into a mod on and off, or delete them from it, without leaving the Sculpt tab."u8, 1)
            .RegisterEntry("Click a title on the left in Sculpt or the Pose Editor to fold that part away, also every clothes save. It stays that way after a restart."u8, 1)
            .RegisterHighlight("Known problems"u8)
            .RegisterEntry("RUEXB+ users are shit out of luck this patch: tops do not fit well on it yet."u8, 1)
            .RegisterEntry("Some garters and tops still clip or stretch in spots. Hats, hair and rings are not fitted."u8, 1)
            .RegisterEntry("Whipped: 1 neuro, about 17 min. 6 min on sculpting and mods, 4 min on clothes fitting, 1 min on NeuroLink, 6 min on the rest."u8);

    private static void Add0_1_1_9(Changelog log)
        => log.NextVersion("Version 0.1.1.9 - One click fitting"u8)
            .RegisterImportant("Sculpting and fitting are still experimental. Keep a backup of your mods."u8)
            .RegisterHighlight("New"u8)
            .RegisterEntry("Load a mod and it is fitted to your body right away. Fit all + save in mod then puts it in the mod as an option, in one click."u8, 1)
            .RegisterEntry("Tights, garters, chains and piercings in the slot of a ring, earring or other jewelry are fitted too. Real rings, hats and hair stay as they are."u8, 1)
            .RegisterEntry("Hide parts by clicking: click anything on the clothes in the view to hide it. The Parts list brings it back."u8, 1)
            .RegisterEntry("The view follows more options of a mod, such as the ones that only hide a part."u8, 1)
            .RegisterEntry("The Sculpt tab is a lot simpler. Turn on Advanced at the top for every tool and setting."u8, 1)
            .RegisterHighlight("Better"u8)
            .RegisterEntry("Pants go over tights and tights over underwear, with far less poking through."u8, 1)
            .RegisterEntry("Fitted clothes keep the distance to the skin that their maker gave them."u8, 1)
            .RegisterHighlight("Fixed"u8)
            .RegisterEntry("Showing things on your character and taking them off again stayed grey in many cases. Both work for loaded clothes now."u8, 1)
            .RegisterHighlight("Known problems"u8)
            .RegisterEntry("Skin can still poke through the underwear of tights in a jewelry slot, mostly on bodies with a lot of detail there."u8, 1)
            .RegisterEntry("Some tops do not fit well on RUEXB+ yet, and some garters can still stretch."u8, 1)
            .RegisterEntry("Did you save a fit into a mod before? Fit and save it again to get the better one."u8, 1)
            .RegisterEntry("Whipped: 3 neuros, about 55 min. 25 min on clothes fitting, 12 min on sculpting and mods, 18 min on the rest."u8);

    private static void Add0_1_2_0(Changelog log)
        => log.NextVersion("Version 0.1.2.0 - NeuroFit"u8)
            .RegisterImportant("Sculpting and fitting are still experimental. Keep a backup of your mods."u8)
            .RegisterHighlight("NeuroFit"u8)
            .RegisterEntry("A new tab with all clothes you refitted: open, rename, copy or delete them. Open takes you to them in the Sculpt tab."u8, 1)
            .RegisterEntry("Click one piece and press Refit this to fit only that piece."u8, 1)
            .RegisterEntry("Mod options are at the top of the view now. Pick another size and it is fitted right away. You can also open the mod in Penumbra from there."u8, 1)
            .RegisterEntry("Show / hide, at the top right of the view: take off clothes, horns or ears to see better. What you point at lights up pink."u8, 1)
            .RegisterEntry("Make toggles for this mod: tick a part, such as a bow or the shoes, give it a name, and it gets its own Hide toggle in Penumbra. Toggles work while your fit is on."u8, 1)
            .RegisterEntry("A percentage shows how sure the plugin is that each piece fits well. Point at a piece to see why."u8, 1)
            .RegisterEntry("The bottom right of the view tells what was edited and which NeuroLink presets use it."u8, 1)
            .RegisterHighlight("Better fits"u8)
            .RegisterEntry("Clothes stay as close to their original look as possible. The Original look slider sets how much."u8, 1)
            .RegisterEntry("Rings are fitted too, and stay round."u8, 1)
            .RegisterHighlight("NeuroLink"u8)
            .RegisterEntry("Your Dynamic Bridge presets are copied into NeuroLink as its own separate copy. Dynamic Bridge itself is not changed. Turn it off if you use the copies, or both will dress you."u8, 1)
            .RegisterEntry("Choose a preset for each character that is put on when you log in."u8, 1)
            .RegisterEntry("A preset can put on more than one Glamourer design, in the order you choose."u8, 1)
            .RegisterHighlight("Sculpt and Templates"u8)
            .RegisterEntry("The brush shows what it moves most and least with colors."u8, 1)
            .RegisterEntry("Shoes show their own foot in the view, such as a bent one for high heels."u8, 1)
            .RegisterEntry("Odd patches from see-through body hair no longer show in the view."u8, 1)
            .RegisterEntry("The pink highlight of a bone goes away while you change its values, and comes back when you stop."u8, 1)
            .RegisterEntry("Explanations in Sculpt and NeuroLink are written in simpler words."u8, 1)
            .RegisterHighlight("Known problems"u8)
            .RegisterEntry("Skin can still poke through some tops, legs and shoes. Raise Gap under Fit settings (turn on Advanced) and fit again."u8, 1)
            .RegisterEntry("Hats, earrings and hair are not fitted."u8, 1)
            .RegisterEntry("Did you save a fit into a mod before? Fit and save it again to get the better one."u8, 1)
            .RegisterEntry("Whipped: 3 neuros, about 46 min. 21 min on clothes fitting, 11 min on sculpting and mods, 4 min on NeuroLink, 10 min on the rest."u8);

    private static void Add0_1_2_1(Changelog log)
        => log.NextVersion("Version 0.1.2.1 - See how good a fit is"u8)
            .RegisterHighlight("Sculpt"u8)
            .RegisterEntry("Hold the mouse still on clothes in the 3D view to see how sure the plugin is that they fit, and how close they still are to the original mod."u8, 1)
            .RegisterEntry("The same is shown when you point at a fitted piece in the lists."u8, 1)
            .RegisterEntry("Whipped: 1 neuro, about 1 min. 1 min on sculpting and mods."u8);

    private static void Add0_1_2_2(Changelog log)
        => log.NextVersion("Version 0.1.2.2 - Better refits and a calmer look"u8)
            .RegisterImportant("Clothes stretch more when your body differs a lot from the one the mod was made for. Patterns and details can look wider then. Pick the size closest to your body under Mod options."u8)
            .RegisterHighlight("Better refits"u8)
            .RegisterEntry("After a refit, the plugin checks for skin that pokes through. If it finds too much, it tries again and keeps the best one. Difficult clothes can take a few seconds longer."u8, 1)
            .RegisterEntry("Nails and rings on gloves stay on the fingers."u8, 1)
            .RegisterEntry("The view shows the hands that gloves bring along, as in the game."u8, 1)
            .RegisterEntry("Point at a fitted piece to see how much it is stretched. It tells you when that is a lot."u8, 1)
            .RegisterHighlight("One look for all lists"u8)
            .RegisterEntry("Templates, Profiles, NeuroLink and NeuroFit have the same kind of list now, and NeuroLink has real folders."u8, 1)
            .RegisterEntry("Fewer colors: pink is selected or on, blue is in use or something to pick."u8, 1)
            .RegisterEntry("Simpler explanations in the Pose Editor and the bone editor."u8, 1)
            .RegisterHighlight("Fixed"u8)
            .RegisterEntry("Hide toggles could end up on another part, or disappear when you saved a second fit of the same mod. Made toggles before? Press Save toggles in mod once for each of those mods."u8, 1)
            .RegisterEntry("Two fits with the same name could overwrite each other in the mod."u8, 1)
            .RegisterHighlight("Known problems"u8)
            .RegisterEntry("Skin can still poke through some clothes. Raise Gap under Fit settings (turn on Advanced) and fit again."u8, 1)
            .RegisterEntry("Whipped: 3 neuros, about 19 min. 8 min on clothes fitting, 5 min on sculpting and mods, 2 min on poses, 2 min on NeuroLink, 2 min on the rest."u8);

    private static void Add0_1_2_3(Changelog log)
        => log.NextVersion("Version 0.1.2.3 - Eyes and better fits"u8)
            .RegisterImportant("Open the plugin with /neuro now. /nbe is gone."u8)
            .RegisterEntry("The 3D view shows the iris and pupil, with the iris dot right on it."u8)
            .RegisterEntry("Face dots sit in better places, the same left and right."u8)
            .RegisterEntry("Less skin pokes through fitted clothes."u8)
            .RegisterEntry("Ears and horns are at the top of Show / hide in the Sculpt tab."u8)
            .RegisterEntry("Whipped: 2 neuros, about 25 min. 14 min on clothes fitting, 8 min on eyes, lashes and the 3D look, 1 min on sculpting and mods, 1 min on NeuroLink, 1 min on the rest."u8);

    private static void Add0_1_2_4(Changelog log)
        => log.NextVersion("Version 0.1.2.4 - Real lashes and hair, calmer fits"u8)
            .RegisterEntry("Lashes, brows, hair and fur look like in your mods now, not like solid blocks. In the Templates and Pose views."u8)
            .RegisterEntry("Fitted clothes keep their folds better. On 87 mods it had never seen, 12 stretch less and none stretch more."u8)
            .RegisterEntry("Whipped: 1 neuro, about 15 min. 10 min on clothes fitting, 2 min on eyes, lashes and the 3D look, 3 min on the rest."u8);

    private static void Add0_1_2_5(Changelog log)
        => log.NextVersion("Version 0.1.2.5 - Smooth skin in the 3D views"u8)
            .RegisterEntry("Skin, hair and clothes look smooth in the Templates and Pose views, not like flat little triangles."u8)
            .RegisterEntry("The Sculpt tab shows real lashes, brows and eyes too."u8)
            .RegisterEntry("The fitting was tested on 77 more mods and stays as it is. Stronger settings were slower or opened up gaps."u8)
            .RegisterEntry("Whipped: 6 neuros, about 15 min. 12 min on clothes fitting, 1 min on eyes, lashes and the 3D look, 1 min on the rest. Over 4,200 fits simulated so far."u8);

    private static void Add0_1_2_6(Changelog log)
        => log.NextVersion("Version 0.1.2.6 - Clothes closer to the original"u8)
            .RegisterImportant("Clothes you fitted before keep their old fit. Press Refit this to use the better one."u8)
            .RegisterImportant("Always pick the size closest to your body under Mod options before you fit. It is not magic: big differences stretch the clothes."u8)
            .RegisterEntry("Boots and ankle straps no longer swell up when fitted."u8)
            .RegisterEntry("Buttons, belts and clothes over tights stay on top of each other better."u8)
            .RegisterEntry("Show / hide is now in Templates and the Pose Editor too, with your clothes in it."u8)
            .RegisterEntry("New slider in the 3D views: from smooth to fewer and larger triangles. Only the view changes."u8)
            .RegisterEntry("Tails and ears show real fur in the Sculpt tab."u8)
            .RegisterEntry("The dots follow by themselves when you get another body or sculpt."u8)
            .RegisterEntry("Tested with one click on 633 clothing mods: 95% show almost no extra skin. RUEXB+ is the hardest, so start from Rue L or URS there if the mod has it."u8)
            .RegisterEntry("Whipped: 5 neuros, about 75 min. 43 min on clothes fitting, 7 min on sculpting and mods, 4 min on eyes, lashes and the 3D look, 1 min on poses, 21 min on the rest."u8);

    private static void Add0_1_2_7(Changelog log)
        => log.NextVersion("Version 0.1.2.7 - Finds your size, tighter tights"u8)
            .RegisterImportant("Clothes you fitted before keep their old fit. Press Refit this to use the better one."u8)
            .RegisterHighlight("The closest size is picked for you when you load a mod for the first time. Find my size under Mod options does it again."u8)
            .RegisterEntry("Tights, stirrups and thigh highs sit much tighter, about as close as their maker had them."u8)
            .RegisterEntry("Clothes no longer wrap around underwear that is part of the body, such as the Lingerie chests of Eve+."u8)
            .RegisterEntry("Some mods got lumpy cups because their skin was not recognized. Fixed."u8)
            .RegisterEntry("The FAQ on GitHub lists which sizes suit which body best."u8)
            .RegisterEntry("Whipped: 2 neuros, about 49 min. 22 min on clothes fitting, 2 min on sculpting and mods, 25 min on the rest."u8);

    private static void Add0_1_2_8(Changelog log)
        => log.NextVersion("Version 0.1.2.8 - NeuroFit gets its own tab"u8)
            .RegisterHighlight("NeuroFit is its own tab now, with its own 3D view. Sculpt is only for your body."u8)
            .RegisterEntry("See every mod that has a refit saved in it, and delete a refit from its mod there."u8)
            .RegisterEntry("Lists scroll, search and fold by mod, so hundreds of mods stay tidy."u8)
            .RegisterEntry("Size on the left: pick the mod's size, it is set in Penumbra too. Says so when a mod has only 1 size."u8)
            .RegisterEntry("Parts of the mod, top right of the view: show or hide parts, only in the view."u8)
            .RegisterEntry("Hints no longer get cut off at the edge."u8)
            .RegisterEntry("Whipped: 1 neuro, about 9 min. 6 min on sculpting and mods, 3 min on the rest."u8);

    private static void Add0_1_2_9(Changelog log)
        => log.NextVersion("Version 0.1.2.9 - Fit clothes to any body and size"u8)
            .RegisterHighlight("NeuroFit: under Fit to, pick another body you have, such as Bibo+, Rue+, Eve+ or LavaBod+, and its size."u8)
            .RegisterEntry("Make many sizes at once: tick sizes such as Small, Medium and Large, and get a refit for each with one click."u8)
            .RegisterEntry("Each size is saved into the mod as its own option, so people pick their size in Penumbra."u8)
            .RegisterEntry("Your fit for your own body is kept as its own save."u8)
            .RegisterEntry("Clothes panel in 3 steps: body, size, fit."u8)
            .RegisterEntry("Templates and Pose Editor: one tidy row above the view, with the look slider."u8)
            .RegisterEntry("[NeuroFit] 1 neuro whipped 5 min (213 total)"u8)
            .RegisterEntry("[Sculpt] 1 neuro whipped 3 min (23 total)"u8)
            .RegisterEntry("[Other] 1 neuro whipped 4 min (103 total)"u8);

    private static void Add0_1_3_0(Changelog log)
        => log.NextVersion("Version 0.1.3.0 - No skin through clothes that jiggle"u8)
            .RegisterImportant("Clothes you fitted before keep their old fit. Press Fit all + save in mod again to get this one."u8)
            .RegisterHighlight("Fabric over skin that moves by itself, such as jiggle and the crotch of body mods, keeps a little room, so skin no longer pokes through when you move or pose."u8)
            .RegisterEntry("Everywhere else clothes stay as tight as before."u8)
            .RegisterEntry("[NeuroFit] 1 neuro whipped 2 min (215 total)"u8)
            .RegisterEntry("[Sculpt] 1 neuro whipped 1 min (23 total)"u8)
            .RegisterEntry("[Other] 1 neuro whipped 3 min (106 total)"u8);

    private static void Add0_2_0_0(Changelog log)
        => log.NextVersion("Version 0.2.0.0 - NeuroStitch: make one mod out of many"u8)
            .RegisterHighlight("New tab, NeuroStitch: take pieces from different mods, such as a top, a hat, ears or a tail, and stitch them into one new mod. Your own mods stay as they are."u8)
            .RegisterEntry("How: open your mods in NeuroStitch, tick the pieces you want, give it a name and stitch. The new mod is turned on in Penumbra for you."u8)
            .RegisterEntry("Ears of one mod with the tail of another: leave 1 tail and 1 pair of ears ticked. The game can not show more, and red text tells you when there are too many."u8)
            .RegisterEntry("Sew onto: makes a piece part of another one, such as a hat on a top or a clip in your hair. Lands on: picks the game item it replaces, also glasses."u8)
            .RegisterEntry("New: more still poses in the 3D views, and hair can be shaped in NeuroSculpt with the Hair tick."u8)
            .RegisterEntry("Moved: tabs have new names, such as NeuroBones for Templates, and Settings is the cogwheel at the top right."u8)
            .RegisterEntry("Fixed: fitting the same clothes again no longer makes them wrinkly, and skin inside clothes meets your hands and feet without seams."u8)
            .RegisterEntry("Fixed: hats, hair and earrings now follow your head when you sculpt it."u8)
            .RegisterEntry("Fixed: the 3D view shows the right mod textures and only the parts you really wear."u8)
            .RegisterEntry("Fixed: What I wear always shows your clothes of now, and parts and sizes match Penumbra."u8)
            .RegisterEntry("[Sculpt] 3 neuros whipped 50 min (74 total)"u8)
            .RegisterEntry("[NeuroFit] 3 neuros whipped 29 min (244 total)"u8)
            .RegisterEntry("[Eyes and 3D look] 2 neuros whipped 4 min (18 total)"u8)
            .RegisterEntry("[Templates] 2 neuros whipped 2 min (3 total)"u8)
            .RegisterEntry("[Pose Editor] 1 neuro whipped 1 min (5 total)"u8)
            .RegisterEntry("[NeuroLink] 1 neuro whipped 1 min (8 total)"u8)
            .RegisterEntry("[Other] 3 neuros whipped 47 min (153 total)"u8);

    private static void Add0_2_0_1(Changelog log)
        => log.NextVersion("Version 0.2.0.1 - Bug fixes"u8)
            .RegisterHighlight("Fixed: after logging in or changing mods, the 3D views show your new body by themselves."u8)
            .RegisterEntry("Fixed: a sculpt is now also put on when your character takes a moment to load after logging in."u8)
            .RegisterEntry("New: Me in game, in place of What I wear. It shows your body and clothes the way they are in the game right now."u8)
            .RegisterEntry("Fixed: hair in NeuroStitch shows real strands instead of solid blocks."u8)
            .RegisterEntry("Fixed: a deleted profile that was set for every character no longer stays on."u8)
            .RegisterEntry("Fixed: making many sizes at once no longer gets stuck when a body can not be loaded."u8)
            .RegisterEntry("Fixed: damaged settings files are kept, and NeuroLink tells you when your presets can not be read."u8)
            .RegisterEntry("Fixed: many small things, such as buttons that did nothing and unclear texts."u8)
            .RegisterEntry("[NeuroFit] 1 neuro whipped 5 min (249 total)"u8)
            .RegisterEntry("[Sculpt] 1 neuro whipped 3 min (78 total)"u8)
            .RegisterEntry("[Templates] 1 neuro whipped 1 min (4 total)"u8)
            .RegisterEntry("[Eyes and 3D look] 1 neuro whipped 1 min (18 total)"u8)
            .RegisterEntry("[Other] 1 neuro whipped 6 min (160 total)"u8);

    private static void Add0_2_0_2(Changelog log)
        => log.NextVersion("Version 0.2.0.2 - NeuroStitch fixes"u8)
            .RegisterHighlight("Fixed: NeuroStitch no longer stops with an error on some mods, such as parts of Eve+."u8)
            .RegisterEntry("Fixed: mods that borrow textures of the game keep them in a stitched mod, and are no longer called not complete."u8)
            .RegisterEntry("[Sculpt] 1 neuro whipped 5 min (83 total)"u8)
            .RegisterEntry("[NeuroFit] 1 neuro whipped 1 min (250 total)"u8)
            .RegisterEntry("[Eyes and 3D look] 1 neuro whipped 1 min (19 total)"u8)
            .RegisterEntry("[Other] 1 neuro whipped 11 min (171 total)"u8);

    private static void Add0_2_0_3(Changelog log)
        => log.NextVersion("Version 0.2.0.3 - Your body stays your body"u8)
            .RegisterHighlight("NeuroFit: fitted tops and bottoms now wear the real skin of your own body. No shifted shape, bent textures or tiny holes."u8)
            .RegisterHighlight("NeuroFit: clothes move along with the body, whatever jiggle physics you use."u8)
            .RegisterEntry("NeuroFit: gloves fit the hands they come with, and no more skin speckles on the wrist."u8)
            .RegisterEntry("Refit your clothes once (Fit all + save in mod) to get these fixes."u8)
            .RegisterEntry("NeuroSculpt: brushes lag a lot less."u8)
            .RegisterEntry("NeuroSculpt: Grab got a round reach you can resize by scrolling, and a warning when a spot is at its limit."u8)
            .RegisterEntry("NeuroSculpt: a Save button, and a sculpt really goes away when you take it off."u8)
            .RegisterEntry("NeuroSculpt: sculpts are now made to show for others over Lightless and PlayerSync. New, so tell me if it does not."u8)
            .RegisterEntry("Very big bodies like RUEXB+ can still show nipples through tops. The fitter tells you."u8)
            .RegisterEntry("[NeuroFit] 1 neuro whipped 30 min (280 total)"u8)
            .RegisterEntry("[Sculpt] 1 neuro whipped 6 min (88 total)"u8)
            .RegisterEntry("[Other] 1 neuro whipped 30 min (201 total)"u8);

    private static void Add0_2_0_4(Changelog log)
        => log.NextVersion("Version 0.2.0.4 - Smooth sculpting"u8)
            .RegisterHighlight("NeuroSculpt: the big fps drop is gone. With clothes open in NeuroFit, the game could drop to a third of its fps."u8)
            .RegisterHighlight("NeuroSculpt: sculpting only changes the 3D view. Press Show on me or Update to see it in the game, and the tab tells you so."u8)
            .RegisterHighlight("All 3D views are drawn in the background now, so the game barely waits for them and they turn smoothly."u8)
            .RegisterHighlight("Closing the window clears the 3D views from memory. Only your saves stay, and undo starts fresh."u8)
            .RegisterEntry("NeuroSculpt: painting, saving and opening a sculpt no longer make the game wait."u8)
            .RegisterEntry("NeuroFit: smoother brushes, saving and fitting, also when your clothes follow a sculpt."u8)
            .RegisterEntry("The Studio, black and white looks are gone. There is one 3D view now."u8)
            .RegisterHighlight("Editing is smoothest in a quiet place in the game. The 3D views tell you when your fps is low."u8)
            .RegisterEntry("The option Update while I sculpt is gone, as the game only changes when you ask."u8)
            .RegisterEntry("[NeuroFit] 1 neuro whipped 6 min (286 total)"u8)
            .RegisterEntry("[Sculpt] 1 neuro whipped 5 min (93 total)"u8)
            .RegisterEntry("[Other] 1 neuro whipped 4 min (206 total)"u8);

    private static void Add0_2_0_5(Changelog log)
        => log.NextVersion("Version 0.2.0.5 - Tidy up your NeuroLink"u8)
            .RegisterHighlight("NeuroLink: sort your list. Drag presets and folders where you want them, or right-click to rename, move or delete them."u8)
            .RegisterEntry("NeuroLink: Move and Delete buttons below the list. Deleting a folder keeps a backup of your list."u8)
            .RegisterEntry("Fixed: a NeuroLink preset with sculpt or fitted clothes on (none) now takes off what you wore before."u8)
            .RegisterEntry("Fixed: Penumbra no longer lists NeuroBoneEditor as a broken mod."u8)
            .RegisterEntry("Moved: the Settings cogwheel is now at the right end of the row of tabs."u8)
            .RegisterEntry("[Sculpt] 1 neuro whipped 9 min (102 total)"u8)
            .RegisterEntry("[Pose Editor] 1 neuro whipped 4 min (9 total)"u8)
            .RegisterEntry("[NeuroFit] 1 neuro whipped 3 min (289 total)"u8)
            .RegisterEntry("[Templates] 1 neuro whipped 3 min (7 total)"u8)
            .RegisterEntry("[NeuroLink] 1 neuro whipped 2 min (11 total)"u8)
            .RegisterEntry("[Other] 1 neuro whipped 18 min (224 total)"u8);

    private static void Add0_2_0_6(Changelog log)
        => log.NextVersion("Version 0.2.0.6 - Bug fixes"u8)
            .RegisterEntry("Fixed: locking a template while you edit its bones no longer traps you in the editor."u8)
            .RegisterEntry("Fixed: Back to saved also works for a bone you dragged back to zero."u8)
            .RegisterEntry("Fixed: a template you remove from a profile and add again is switched on again."u8)
            .RegisterEntry("Fixed: copying a whole profile keeps the sizes you set apart for child bones."u8)
            .RegisterEntry("Fixed: a broken pose file now gives a clear message, and Undo in the Pose Editor no longer has empty steps."u8)
            .RegisterEntry("[Sculpt] 1 neuro whipped 2 min (104 total)"u8)
            .RegisterEntry("[NeuroLink] 1 neuro whipped 1 min (12 total)"u8)
            .RegisterEntry("[Templates] 1 neuro whipped 1 min (8 total)"u8)
            .RegisterEntry("[Pose Editor] 1 neuro whipped 1 min (10 total)"u8)
            .RegisterEntry("[NeuroFit] 1 neuro whipped 1 min (290 total)"u8)
            .RegisterEntry("[Other] 1 neuro whipped 4 min (228 total)"u8);

    private static void Add0_2_0_7(Changelog log)
        => log.NextVersion("Version 0.2.0.7 - Same names everywhere"u8)
            .RegisterEntry("Renamed: the NeuroBones tab is now called NeuroTemplates."u8)
            .RegisterEntry("NeuroLink: the rows of a preset now have the same names as the tabs: NeuroProfiles, NeuroSculpt and NeuroFit."u8)
            .RegisterEntry("Only names changed. Your presets, profiles and templates stay as they are."u8)
            .RegisterEntry("[NeuroLink] 1 neuro whipped 1 min (13 total)"u8)
            .RegisterEntry("[Templates] 1 neuro whipped 1 min (8 total)"u8)
            .RegisterEntry("[Other] 1 neuro whipped 2 min (230 total)"u8);

    private static void Add0_2_0_8(Changelog log)
        => log.NextVersion("Version 0.2.0.8 - More fits in one mod"u8)
            .RegisterEntry("New: Save as a new fit. One mod can now have as many Neuro fits as you like, next to each other."u8)
            .RegisterEntry("New: rename fits and toggles. Click the name under Saved in the mod and type. It changes in Penumbra too."u8)
            .RegisterEntry("New: delete any fit or toggle you no longer want. The rest of the outfit stays."u8)
            .RegisterEntry("New: toggles for hair, tails and ears. Toggles for glasses are fixed."u8)
            .RegisterEntry("Toggles now also work with Neuro fit on Off, for mods with one size. Press Save toggles in mod once for mods you did before."u8)
            .RegisterEntry("Hid parts by clicking? Save toggles in mod now makes toggles for those parts by itself."u8)
            .RegisterEntry("Fixed: Save toggles in mod did nothing, without telling why, when there was nothing to tick."u8)
            .RegisterEntry("[NeuroFit] 1 neuro whipped 3 min (293 total)"u8)
            .RegisterEntry("[Sculpt] 1 neuro whipped 1 min (105 total)"u8)
            .RegisterEntry("[Other] 1 neuro whipped 4 min (234 total)"u8);

    private static void Add0_2_0_9(Changelog log)
        => log.NextVersion("Version 0.2.0.9 - Toggles that work by themselves"u8)
            .RegisterEntry("Toggles now work by themselves: with every size, with or without a Neuro fit, and without this plugin."u8)
            .RegisterEntry("Making a toggle no longer adds a Neuro fit to the mod."u8)
            .RegisterEntry("Deleting the last fit keeps your toggles."u8)
            .RegisterEntry("Made toggles before? Press Save toggles in mod once for that mod."u8)
            .RegisterEntry("The original files of the mod stay. Deleting the toggles puts the mod back as it was."u8)
            .RegisterEntry("[NeuroFit] 1 neuro whipped 2 min (295 total)"u8)
            .RegisterEntry("[Sculpt] 1 neuro whipped 1 min (106 total)"u8)
            .RegisterEntry("[Other] 1 neuro whipped 4 min (238 total)"u8);

    private static void Add0_2_1_0(Changelog log)
        => log.NextVersion("Version 0.2.1.0 - A tidier NeuroFit"u8)
            .RegisterEntry("Removed: the Your refits list in NeuroFit. Save your fits in the mod, that is where they live now."u8)
            .RegisterEntry("Removed: the NeuroFit row in NeuroLink. Fits and toggles are options of the mod in Penumbra."u8)
            .RegisterEntry("Old saved refits are not deleted: they are moved to the folder clothes_old of the plugin."u8)
            .RegisterEntry("New: pick a refit under Saved in your mods and press Open this mod."u8)
            .RegisterEntry("Opening a mod again now remembers the toggles you made in it."u8)
            .RegisterEntry("Done, put away asks first when something is not saved in the mod yet."u8)
            .RegisterEntry("[NeuroFit] 1 neuro whipped 2 min (297 total)"u8)
            .RegisterEntry("[Sculpt] 1 neuro whipped 1 min (107 total)"u8)
            .RegisterEntry("[Other] 1 neuro whipped 1 min (239 total)"u8);

    private static void Add0_2_1_1(Changelog log)
        => log.NextVersion("Version 0.2.1.1 - Clothes move out"u8)
            .RegisterEntry("Moved: NeuroFit and NeuroStitch left this plugin. Editing clothes and stitching mods is now its own plugin, Neuro Stitch."u8)
            .RegisterEntry("Everything you saved in your mods stays. Clothes that were still open here open in Neuro Stitch by themselves."u8)
            .RegisterEntry("Removed: fitting clothes to your body, and Find my size."u8)
            .RegisterEntry("Removed: the NeuroPose tab. Templates and pose files you saved with it keep working."u8)
            .RegisterEntry("New: importing a pose file in NeuroTemplates takes the whole pose, not only the sizes. You choose which parts."u8)
            .RegisterEntry("Fixed: Simple Heels said it does not work because of the root bone. Templates only move the root bone if you turn on Root editing in the settings."u8)
            .RegisterEntry("New: NeuroSculpt shows your template on the body, and you can pick which one to sculpt on."u8)
            .RegisterEntry("Fixed: NeuroSculpt could give tiny spikes in the game where two spots of a model almost touch."u8)
            .RegisterEntry("[NeuroFit] 1 neuro whipped 1 min (298 total)"u8)
            .RegisterEntry("[Other] 1 neuro whipped 1 min (240 total)"u8);

    private static void Add0_2_1_2(Changelog log)
        => log.NextVersion("Version 0.2.1.2 - Body shapes in Lightless"u8)
            .RegisterEntry("New, a test: body and face shapes over Lightless. Lightless ignored this plugin, because it looks for the name CustomizePlus."u8)
            .RegisterEntry("Open the settings, Integrations, Body shapes in Lightless. It shows the steps you need to do once. Both people need it."u8)
            .RegisterEntry("PlayerSync does not need this."u8);

    private static void Add0_2_1_3(Changelog log)
        => log.NextVersion("Version 0.2.1.3 - Clear steps for Lightless"u8)
            .RegisterEntry("New: a popup shows how to turn on body shapes in Lightless. It opens once every start of the game, until it is done or you press Do not ask again."u8)
            .RegisterEntry("Fixed: the steps did not say that you first need to tick Enable Developer Mode in the Dalamud settings."u8);

    private static void Add0_2_1_4(Changelog log)
        => log.NextVersion("Version 0.2.1.4 - Small fixes"u8)
            .RegisterEntry("Fixed: in NeuroSculpt, dragging next to the arrows in the corner did nothing. Now it turns the view."u8)
            .RegisterEntry("Fixed: Neuro Sync Helper gave warnings in Dalamud. Its buttons now open this plugin."u8)
            .RegisterEntry("New versions of Neuro Sync Helper now come along with this plugin."u8)
            .RegisterEntry("The Lightless steps now say what has to stay on."u8);

    private static void Add0_2_1_5(Changelog log)
        => log.NextVersion("Version 0.2.1.5 - Move one ear"u8)
            .RegisterHighlight("New in NeuroSculpt: Whole part. Click one ear, a horn or the tail, and move, rotate or scale only that one."u8)
            .RegisterEntry("Ctrl+click adds more to what you picked, such as both ears, or takes it out again."u8)
            .RegisterEntry("Fixed: on some tails, the core of the tail counted as an ear."u8)
            .RegisterEntry("The window can now get as big as your game."u8);

    private static void Add0_2_1_6(Changelog log)
        => log.NextVersion("Version 0.2.1.6 - Better small tails"u8)
            .RegisterEntry("Fixed: a tail made smaller or bigger in NeuroSculpt moved lumpy. It now follows the right bones for its size."u8)
            .RegisterEntry("A whole tail now turns and scales from where it is attached, so it stays on your body."u8);

    private static void Add0_2_1_7(Changelog log)
        => log.NextVersion("Version 0.2.1.7 - Ears and tail apart"u8)
            .RegisterHighlight("NeuroSculpt: new buttons in Whole part, for a tail mod with ears in it: Left ear, Right ear, Both ears and Whole tail."u8)
            .RegisterEntry("They pick everything that belongs to it, with the fur, bows and piercings."u8)
            .RegisterEntry("Scale: drag the big square in the middle to scale all sides at once."u8);

    private static void Add0_3_0_0(Changelog log)
        => log.NextVersion("Version 0.3.0.0 - See your whole look"u8)
            .RegisterHighlight("Menu: the pages are in a menu on the left, and you can make it small for more room. Your own body with its shape is shown on every page."u8)
            .RegisterEntry("Templates: before you edit, you see your body in the pose of the Vitruvian Man, with the circle and square to compare sizes with."u8)
            .RegisterEntry("Templates: a ruler in centimeters next to your body. It counts the height of your character too."u8)
            .RegisterEntry("Templates: every dot sits on what it moves, the 3D view gets almost the whole window, and Undo and Redo are first on the left."u8)
            .RegisterEntry("Templates: the dot on your character shows for 2 seconds when you change a value, and goes away while you drag."u8)
            .RegisterHighlight("NeuroSculpt: new brushes Puff, Crease, Pinch, Flatten and Protect. Shift smooths, Ctrl does the opposite, Ctrl+scroll changes the size."u8)
            .RegisterEntry("NeuroSculpt: pick one ear, a horn or the tail with Whole part, and move, turn or resize only that."u8)
            .RegisterEntry("NeuroSculpt: hold Before to see your body without the sculpt."u8)
            .RegisterHighlight("NeuroLink: see the whole look before you put it on: body, clothes, hair, title and moodles, with the mods of its own collection."u8)
            .RegisterEntry("NeuroLink: with more than one outfit in a look, every click shows another one. Apply puts on the one you see."u8)
            .RegisterEntry("NeuroProfiles: templates and who wears them side by side, with your body and the ruler next to them."u8)
            .RegisterHighlight("Customize+: templates and profiles can stay the same in both plugins. It asks which ones to keep and makes a backup first."u8)
            .RegisterEntry("Lightless: now also works with the normal Customize+ turned on."u8)
            .RegisterEntry("Fixed: Lightless got no body shapes any more after Customize+ was turned off."u8)
            .RegisterEntry("Fixed: the 3D view is steadier, sculpted tails move the right way, and text on buttons is never cut off."u8)
            .RegisterEntry("The license is AGPL-3.0."u8)
            .RegisterEntry("[Sculpt] 2 neuros whipped 124 min (199 total)"u8)
            .RegisterEntry("[Templates] 2 neuros whipped 33 min (36 total)"u8)
            .RegisterEntry("[NeuroLink] 1 neuro whipped 20 min (29 total)"u8)
            .RegisterEntry("[Eyes and 3D look] 1 neuro whipped 12 min (30 total)"u8)
            .RegisterEntry("[Pose Editor] 1 neuro whipped 10 min (15 total)"u8);

    private static void Add0_2_1_11(Changelog log)
        => log.NextVersion("Version 0.2.1.11 - License"u8)
            .RegisterEntry("The license is now AGPL-3.0. Nothing else changed."u8);

    private static void Add0_2_1_10(Changelog log)
        => log.NextVersion("Version 0.2.1.10 - Small fixes"u8)
            .RegisterEntry("NeuroSculpt: a brush size changed with the mouse wheel is remembered, and the help below the 3D view always fits."u8)
            .RegisterEntry("NeuroSculpt: Center also brings the view back after a drawing error."u8)
            .RegisterEntry("NeuroLink: the box for a new folder starts empty."u8);

    private static void Add0_2_1_9(Changelog log)
        => log.NextVersion("Version 0.2.1.9 - Puff and Crease"u8)
            .RegisterHighlight("NeuroSculpt: new brushes Puff (rounder and fuller) and Crease (a sharp, deep line). Hold Ctrl for the opposite."u8)
            .RegisterEntry("Undo and Redo are first on the left, in NeuroTemplates and NeuroSculpt."u8);

    private static void Add0_2_1_8(Changelog log)
        => log.NextVersion("Version 0.2.1.8 - Tidier screens"u8)
            .RegisterHighlight("Bone editing: the 3D view now gets almost the whole window."u8)
            .RegisterEntry("The dots of the bones sit on what they move."u8)
            .RegisterEntry("NeuroSculpt: new brushes Pinch, Flatten and Protect. Shift smooths, Ctrl does the opposite."u8)
            .RegisterEntry("Templates show what they change and which profiles use them."u8)
            .RegisterEntry("Profiles, NeuroLink and the settings are clearer."u8)
            .RegisterEntry("This list only opens by itself for big updates."u8);
}
