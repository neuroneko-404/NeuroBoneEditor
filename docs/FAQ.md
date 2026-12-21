# FAQ

### Where do I get help or report a bug?
Use the [issues page](https://github.com/neuroneko-404/NeuroBoneEditor/issues) of this project. Please say what you did, what happened, and which body mod you use if it is about the 3D view.

Please do **not** ask the Customize+ team for help. Neuro Bone Editor is a separate plugin and they did not make it.

### How do I open it?
Type `/neuro` in the game chat.

### Can I use my Customize+ profiles and templates?
Yes. The first time it starts, Neuro Bone Editor copies them into a folder called "Customize+", switched off. Your originals are not changed.

### How do I get the best fit?
Pick the size closest to your body under **2. Size of the clothes** (left, in NeuroFit) first, then fit. It is not magic: the bigger the difference, the more the clothes stretch.

Loading a mod only shows it as the maker made it: nothing is fitted until you press **Fit all + save in mod**. The plugin finds the closest size by itself. **Find my size** in that same step does it again; press **Wear this size** to wear it in the game too.

Two places, two jobs: **2. Size of the clothes** (left) picks the size, also in Penumbra. **Parts of the mod** (top right of the view) shows or hides parts, in the game too.

**Fit to another body:** under **1. Body to fit to**, pick **My body** or any body mod you have in Penumbra (Rue+, Bibo+, Eve+, LavaBod+ and more), then its size. The clothes are fitted to that body and size, and you can save them into the mod as their own option. No Blender and no devkit needed: the body mods hold the same shapes. Every body gets its own option in the mod, so your fit for your own body stays.

Sizes that were often closest in our tests:

| Your body | Look for |
|---|---|
| Rue+ | Rue SC, Rue M, Rue L |
| RUEXB+ | Rue L, LaRue Omoi, Rue Uranus (URS), Tre L |
| Eve+ | Rue L |
| Uranus RS+ | Rue L, Rue Uranus (URS), YAB L |
| LavaBod+ | LavaBod Teardrop, Rue Sayonara, Rue L |
| Neolithe+ | Rue S, Rue M, Neolithe M or L |
| Neolithe+ YAS | Rue S, Tre S, Neolithe M |
| Bibo+ | Neolithe M, Rue M, Rue L |

### How do I put pieces of different mods together?
Use the **NeuroStitch** tab:
1. Open your mods with **Load a mod** or **Me in game**.
2. Tick the pieces you want.
3. Give it a name and press **Stitch**. You get one new mod, and your own mods stay as they are.

Press **Change** at a piece for more: **Sew onto** makes it part of another piece, and **Lands on** picks the game item, tail or ears it replaces.

### Why don't I see my stitched tail or ears?
The mod has to be on in Penumbra, and your character needs the tail or ears it lands on, such as tail 1. The game can only show 1 tail and 1 pair of ears.

### Where are the backups?
Close the game and look in the XIVLauncher folder under `backups/NeuroBoneEditor`. On Windows that is `%appdata%\XIVLauncher\backups\NeuroBoneEditor`.

To restore one, take `NeuroBoneEditor.json` and the `NeuroBoneEditor` folder out of `pluginConfigs`, and put the ones from the backup there.

### For plugin developers
The IPC is documented in the code, in `NeuroBoneEditor/Api`.
