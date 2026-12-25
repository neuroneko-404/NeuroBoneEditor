# FAQ

### Where do I get help or report a bug?
Use the [issues page](https://github.com/neuroneko-404/NeuroBoneEditor/issues) of this project. Please say what you did, what happened, and which body mod you use if it is about the 3D view.

Please do **not** ask the Customize+ team for help. Neuro Bone Editor is a separate plugin and they did not make it.

### How do I open it?
Type `/neuro` or `/nbe` in the game chat.

### Can I use my Customize+ profiles and templates?
Yes. The first time it starts, Neuro Bone Editor copies them into a folder called "Customize+", switched off. Your originals are not changed.

### Where are NeuroFit and NeuroStitch?
Editing clothes and stitching mods is now its own plugin: [Neuro Stitch](https://github.com/neuroneko-404/NeuroStitch). Everything you saved in your mods stays and keeps working.

### Where are the backups?
Close the game and look in the XIVLauncher folder under `backups/NeuroBoneEditor`. On Windows that is `%appdata%\XIVLauncher\backups\NeuroBoneEditor`.

To restore one, take `NeuroBoneEditor.json` and the `NeuroBoneEditor` folder out of `pluginConfigs`, and put the ones from the backup there.

### For plugin developers
The IPC is documented in the code, in `NeuroBoneEditor/Api`.
