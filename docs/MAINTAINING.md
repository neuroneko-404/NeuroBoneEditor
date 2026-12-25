# Maintaining Neuro Bone Editor

A short guide for whoever works on the code next. `HISTORY.md` tells why things are the way they are, and what was tried before.

## Build
From the `NeuroBoneEditor` folder (needs the .NET SDK; the submodules must be checked out with `git submodule update --init`):

```
DOTNET_ROLL_FORWARD=Major dotnet build -c Release -nologo -v q -clp:ErrorsOnly
```

The plugin ends up in `NeuroBoneEditor/bin/Release`. To try it in the game, add that folder as a dev plugin location in Dalamud.

The unit tests are in `NeuroBoneEditor.Tests` (`dotnet test`).

## Where things are
| Folder or file | What is in it |
| --- | --- |
| `NeuroBoneEditor/UI/Windows/MainWindow/Tabs` | One file per tab. `SculptTab*.cs` holds NeuroSculpt (`.Picture` = its 3D view). `NeuroLinkTab.cs`, `Templates/`. |
| `NeuroBoneEditor/UI/Windows/Controls/NeuroStyle.cs` | Colors, buttons and notes used by every tab. Use these instead of making new ones. |
| `NeuroBoneEditor/UI/Windows/NeuroChangeLog.cs` | The patch notes shown in the plugin. |
| `NeuroBoneEditor/Features/Sculpt` | Sculpting. `SculptMesh` = the joined body, `SculptField` = carries a sculpt over to other models, `SculptLive` = talks to Penumbra and the game, `SculptModelWriter` = writes the sculpted models. |
| `NeuroBoneEditor/Features/ModelMeshLoader.cs` | Reads game models (.mdl) for the 3D views. |
| `NeuroBoneEditor/Features/MeshRasterizer.cs` | Draws the 3D views (no GPU, draws into a picture). `SeeThrough.cs` = see-through parts such as lashes and hair. |
| `NeuroBoneEditor/Features/BoneSkeletonReader.cs` | Reads bones, colors and shown parts from the live game character. |
| `NeuroBoneEditor/Features/LookModels.cs` | Works out what a NeuroLink preset looks like: the clothes, body and race of its designs. `CollectionFiles.cs` = which files its mods give, `RaceSkeleton.cs` = the bones of any race, `IdlePose.cs` = the pose of an idle. |
| `NeuroBoneEditor/Features/GroundedFeet.cs` | Feet always on the ground. |
| `NeuroBoneEditor/Core/Helpers/WarmUp.cs` | Prepares the code in the background, so the window opens without a freeze. |
| `NeuroBoneEditor/Features/Posing` | The gizmo of the 3D view. |
| `NeuroBoneEditor/Armatures`, `Profiles`, `Templates`, `Api` | Mostly from Customize+: bones, profiles, templates and the IPC for other plugins. Change these as little as possible. |
| `submodules/` | Penumbra, Luna and other libraries. Never change them here. |

## Rules that keep it working
- **Game thread:** game memory (characters, models) may only be read on the game's main thread. Loading and sculpting run in the background and only work on copies.
- **3D views:** pictures are drawn in the background (`PosedPicture.cs`, `SculptTab.Picture.cs`). When the window closes, `MainWindow.OnClose` calls `Rest()` of each tab after ten seconds, which lets go of all models. A new field that holds a model has to be cleared there too.
- **No `stackalloc` inside a loop.** It keeps taking stack until the method ends and can crash the game. Make it once before the loop. The build warns about it as CA2014: keep that warning at zero.
- **Saved files:** do not change what an existing enum value means; settings and presets are saved with these numbers.
- **Texts in the UI:** short and in simple English.

## Making a release
1. `python3 scripts/set-version.py 0.2.0.1` sets the version in the `.csproj`, `NeuroBoneEditor.json` and `repo.json` (and its 3 download links).
2. Add the patch note in `NeuroChangeLog.cs`: a new `Add0_2_0_1` method and its line in the list at the top. At most 10 short lines. Every `0.x.0.0` gets one big note that sums up all small updates since the last one.
3. Commit, then build from a clean clone with `-p:DebugType=none` and a `PathMap`, so no paths from your computer end up in the DLL. Check with `strings -a` and `strings -el`.
4. Zip the contents of `bin/Release` as `NeuroBoneEditor.zip`.
5. Push the tag, create the GitHub release with the zip, check that the download works, and only then push `main` (it holds `repo.json`, which points people to the new zip).
