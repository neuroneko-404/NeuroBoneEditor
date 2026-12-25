# How Neuro Bone Editor came to be

Notes for maintainers, written afterwards (25 December 2026) from the commits and the notes made while building. `MAINTAINING.md` says how things work now. This file says **why** they are that way, and what was tried and taken out again, so nobody has to find that out twice.

The short codes are commits: `git show 03db620` shows one.

## Where it started
A fork of Customize+. Bones, profiles, templates and the IPC (`Armatures`, `Profiles`, `Templates`, `Api`) still come from there and are changed as little as possible, so profiles can be copied both ways and sync plugins see the same data. Everything else is new.

## Timeline
| Version | What | Commit |
| --- | --- | --- |
| 0.1.1.1 | First early build | `9e7bf21` |
| 0.1.1.4 | Sculpt tab: change the shape of the body with brushes | `657a4e3` |
| 0.1.1.5 | Pose Editor, and sculpts in NeuroLink | `bf11cdd` |
| 0.1.1.7 to 0.1.3.0 | NeuroFit: clothes fitted to any body | `339f965` to `aa9980a` |
| 0.2.0.0 | NeuroStitch: pieces of several mods in one new mod | `04159dd` |
| 0.2.0.4 | 3D views, saving and opening moved to the background | `2f5bed3`, `335800f` |
| 0.2.1.1 | Clothes moved to their own plugin, Neuro Stitch. NeuroPose removed | `03db620` |
| 0.2.1.2 | Body shapes in Lightless, with Neuro Sync Helper | `57f217a` |
| 0.2.1.5 to 0.2.1.8 | Pick a whole ear or tail in NeuroSculpt, better small tails | `06e7e4a` to `86afc73` |
| 0.2.1.11 | License AGPL-3.0 (Luna is AGPL). The parts of Customize+ stay Apache-2.0 | `51aa2aa` |
| 0.3.0.0 | NeuroLink shows the whole look, ruler, Vitruvian Man, side menu | `19e02fa` |
| 0.3.0.8 | Camera presets of Cammy in NeuroLink | `0e5018a` |
| 0.3.1.1 to 0.3.1.8 | Feet always on the ground | `4fa40e4` to `803fb0b` |
| 0.3.1.9, 0.3.1.10 | The preview shows every race, the switches of Glamourer and the bones of mods | `4526685`, `2ab60a8` |
| after 0.3.1.11 | No freeze when the window is opened for the first time | `dc0a4c6` |

## Why it is built this way

**Sculpting never changes the game by itself.** The game only changes when the user asks for it, and the window has to say so clearly. Drawing, saving and opening work in the background on copies.

**Closing the window lets go of all 3D models** after ten seconds. They take a lot of memory. Undo is lost then, which was chosen on purpose.

**Live sculpt files are in the Penumbra folder** (`NeuroBoneEditor/sculpt_live`), because sync plugins only send files from there. The folder has a `meta.json` while a sculpt uses it, or Penumbra calls it a broken mod.

**`n_root` is left out for Simple Heels only** (`TidyRoot`). Simple Heels warns as soon as that bone is in a profile, even if only its size changed. Sync plugins still get it, as it holds the overall size.

**Neuro Sync Helper** (`NeuroSyncHelper/`) is an empty plugin with the internal name CustomizePlus. Lightless looks for that name and ignores bones from anything else. It is not in `repo.json`, because Dalamud blocks old versions under that name. If Lightless ever knows Neuro Bone Editor, the helper, its popup and its setting can go.

**Cammy has no calls for other plugins.** `NeuroLinkCamera.cs` reads the names from its settings file and picks one with `/cammy preset`.

**Feet always on the ground** (`GroundedFeet.cs`) measures the real sole, so body and sculpt count too. The number in a shoe mod does not know about those.
- The height is set with `/heels temp`, because sync plugins send that one to others. Registering a height with Simple Heels was tried first: only the player saw it.
- Every pose and dance has its own height (`5302460`). One height for all left bare feet floating, as some animations lift the feet by themselves.
- Nothing is measured while jumping or being carried.

**The preview reads skeleton files itself** (`RaceSkeleton.cs`), without the memory of the game. Before, a look for another race was drawn on the race played at that moment.
- Bones come from the body, the face, the hair, the hat and the top. The `.est` tables of the game say which extra skeleton belongs to an item, and mods can change those.
- `ReplaceMissing` is the safety net for bones nobody has: they follow the nearest bone, and those of a hat follow the head. By distance alone, the cords of a hat hung on the arms and flew along with them.
- A new kind of file in the preview has to be added in `CollectionFiles.IsWanted`, or files of mods are skipped without a message. That went wrong with skeletons, and again with idles.

**Unpacking an animation is done by the game** (`IdlePose.cs`). An animation that names more bones than the skeleton has crashes the game, so that is checked first.

**`WarmUp.cs` prepares the code in the background.** .NET compiles a method when it is used for the first time. For the whole window at once that took 232 of the 256 ms the game stood still.

## Tried and taken out again
Look here first before building one of these again.

| What | Why it went | Commit |
| --- | --- | --- |
| Live pose in the views of NeuroFit and Sculpt | Taken back the same day. Still poses came instead (`b040444`) | `f75c307`, `391fdcd` |
| Game look: textures in the 3D view, first version | Too slow | `dce71e5` |
| Shrinkwrap on hair | Bends the strands. Hair follows the head instead | `7c1cf84` |
| NeuroPose (Pose Editor) | Not wanted in this plugin any more; maybe a plugin of its own one day. The last version with it is `5e85bd8` | `03db620` |
| NeuroFit (fit clothes to a body by itself) | Clothes went to Neuro Stitch, without the fitting. The last version with it is `5e85bd8` | `03db620` |
| Saved refits in the plugin | Cluttered. They are saved in the mod | `8a8f795` |

## 1.0: the full color preview
The 3D views can show the real colors and textures (`BodyColors.cs`, `LookPainter.cs`, `Paint.cs`), in full detail if wanted, and can be drawn on the graphics card (`GpuRasterizer.cs`). All of it is off at first. The Cotton candy background and, in the Bone Editor, the "Pieces of clothes" row stay in the dev build.

## Lessons that cost time
- **Measure in the real game first.** NeuroSculpt was slow because open clothes were laid on the sculpt again in every frame (`d70c21d`). Tests outside the game could not show that.
- **Time the drawing zoomed in too.** The 3D view was only timed with the whole body in view, and got rough close up.
- **Test with the legs apart and the arms moved.** With straight legs, toes that stay behind are not visible.
- **Look at pictures, not only at numbers.** One fitting change had better numbers and bent the boots.
- **No `stackalloc` in a loop.** See `MAINTAINING.md`; it was fixed twice (`6e64fc8`, `72654a1`).
- **Spots of a model that nearly touch** (under 0.2 mm) made spikes in the saved file. `SculptMesh.cs` is in both plugins: a fix in one belongs in the other. The same goes for `TailWeights.cs`, `MeshRasterizer.cs` and `ModelMeshLoader.cs`.
- **Tails, ears and hair have the race and number of the model in the material name.** If those do not match, the piece is invisible.
- **Capitals in file names:** names in mods often differ from the real file. Windows does not mind, and neither does Wine, which the game uses on Linux. Tests that run outside the game do mind, so look files up with `SculptLive.AnyCase` (`82ea25e`).

## Still open
- The preview does not swing loose cords, hair or skirts: that is physics of the game.
- Opening the visor of a helmet is a pose, and is not in the picture.
