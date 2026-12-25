<img width="239" height="311" alt="31608129101" src="https://github.com/user-attachments/assets/a34a042b-747a-4b81-8281-893cffe2a37c" />

# Neuro Bone Editor
A Dalamud plugin for shaping your Final Fantasy XIV character in a 3D view, in the style of a character creator. This is an early build.

Made by OnlyCats. Parts of this plugin were written with the help of AI.

Open it in the game with `/neuro` or `/nbe`.

## Install
1. In the game, type `/xlsettings` and open the **Experimental** tab.
2. Under **Custom Plugin Repositories**, paste this link, press the **+** button and save:
   `https://raw.githubusercontent.com/neuroneko-404/NeuroBoneEditor/main/repo.json`
3. Type `/xlplugins`, search for **Neuro** and install **Neuro Bone Editor**, **Neuro Stitch** or both. This one link has both plugins.

Questions are answered in the [FAQ](docs/FAQ.md).

## The two plugins
### Neuro Bone Editor (this one)
- Click a dot on your character in 3D and move, rotate or scale it
- Shape your body, face, ears, tail and hair with brushes
- See your template on your body while you sculpt, in full color if you turn it on
- One preset for your whole look, shown before you put it on, also per character when you log in
- Measure your body with a ruler, or with the circle and square of the Vitruvian Man
- Import whole poses, and keep your templates and profiles the same as in Customize+

### [Neuro Stitch](https://github.com/neuroneko-404/NeuroStitch): for clothes
- Brush clothes: pull out, push in, smooth and more
- Move, turn or resize parts, like a bow
- Hide parts and make toggles for them
- Stitch pieces of different mods, or merge whole mods and upscales, into one new mod
- Saves in the mod, so it works in Penumbra without the plugin

### How is Neuro Bone Editor different from Customize+?
Customize+ changes bones with a list of numbers. Neuro Bone Editor is built on it and adds a 3D view you can click and drag in, brushes that change the shape of the model itself, and presets that link with your other plugins.

Sculpting never changes your mods: it uses its own copies.

## Based on Customize+
Neuro Bone Editor is a modified version (fork) of [Customize+](https://github.com/Aether-Tools/CustomizePlus) 2.2.1.3 by [Risa](https://github.com/RisaDev/) and contributors. It is not made or supported by the Customize+ team, so please do not ask them for help with it.

if you wanna get me a coffee 
https://ko-fi.com/neuroneko






The text below comes from Customize+ and credits the work it is built on.

## Acknowledgements
* User interface and general plugin architecture is heavily based on the code written as a part of [Glamourer](https://github.com/Ottermandias/Glamourer) project and supporting libraries. Original code is licensed under Apache License 2.0.
* Some of the game object interaction code is copied from [Penumbra](https://github.com/xivdev/Penumbra) and [Glamourer](https://github.com/Ottermandias/Glamourer) projects in order to make Customize+ not rely on Penumbra being installed.
* GitHub workflows have been taken from [Glamourer](https://github.com/Ottermandias/Glamourer) project.
* Customize+ is using code from [ECommons](https://github.com/NightmareXIV/ECommons) library for IPC functionality.
* Some of the bone manipulation code was taken from [Ktisis](https://github.com/ktisis-tools/Ktisis).
* How to read an animation file was learned from [VFXEditor](https://github.com/0ceal0t/Dalamud-VFXEditor) (MIT License). This one is for Neuro Bone Editor.
* Thanks to [Dalamud](https://github.com/goatcorp/Dalamud) team for making plugins possible at all.
* Special thanks goes to Yuki, Phenrei, Stoia, dendr01d and others for developing and maintaining original (1.0) version of Customize+.
* Thank you to everyone who contributed new features and bug fixes through pull requests.

## License
Copyright (C) 2026 OnlyCats (neuroneko-404)

Neuro Bone Editor is free software under the [GNU Affero General Public License, version 3](LICENSE.md) (AGPL-3.0-only), unless stated otherwise. You may use, change and share it. If you share something with this code in it, keep the credits and share its source code under the same license. It comes without any warranty.

The parts that come from Customize+ are by its authors and were released under the [Apache License 2.0](LICENSE-Apache-2.0.md). Those parts were changed here. Versions up to 0.2.1.10 were released under the Apache License 2.0.

By contributing code to this repository you agree to license it under the AGPL-3.0-only.

*Customize+ includes code previously licensed to it by its contributors under MIT license. The text of the MIT license can be found [here](https://opensource.org/license/mit/). The Customize+ team relicensed this code under the Apache License 2.0.*

##### Final Fantasy XIV © SQUARE ENIX CO., LTD. All Rights Reserved. Customize+ and its developers are not affiliated with SQUARE ENIX CO., LTD. in any way.


