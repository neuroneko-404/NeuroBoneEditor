#!/usr/bin/env python3
"""Sets the plugin version in every file that holds it, so none is missed.

Use: python3 scripts/set-version.py 0.1.3.1
Then add the patch note in NeuroBoneEditor/UI/Windows/NeuroChangeLog.cs (the script says if it is missing).
"""
import pathlib
import re
import sys

ROOT = pathlib.Path(__file__).resolve().parent.parent


def change(path, pattern, new, count):
    file = ROOT / path
    text = file.read_text(encoding="utf-8")
    result, found = re.subn(pattern, new, text)
    if found != count:
        sys.exit(f"Stopped, nothing was saved: expected {count} version(s) in {path}, found {found}.")
    return file, result


def main():
    if len(sys.argv) != 2 or not re.fullmatch(r"\d+\.\d+\.\d+\.\d+", sys.argv[1]):
        sys.exit("Use: python3 scripts/set-version.py 0.1.3.1")
    version = sys.argv[1]
    v = r"\d+\.\d+\.\d+\.\d+"

    # All files are checked first, and only saved when every one of them is right.
    changes = [
        change("NeuroBoneEditor/NeuroBoneEditor.csproj", rf"<Version>{v}</Version>", f"<Version>{version}</Version>", 1),
        change("NeuroBoneEditor/NeuroBoneEditor.json", rf'"AssemblyVersion": "{v}"', f'"AssemblyVersion": "{version}"', 1),
    ]
    file, text = change("repo.json", rf'"AssemblyVersion": "{v}"', f'"AssemblyVersion": "{version}"', 1)
    text, links = re.subn(rf"/releases/download/{v}/", f"/releases/download/{version}/", text)
    if links != 3:
        sys.exit(f"Stopped, nothing was saved: expected 3 download links in repo.json, found {links}.")
    changes.append((file, text))

    for file, text in changes:
        file.write_text(text, encoding="utf-8")
    print(f"Version {version} set in the .csproj, NeuroBoneEditor.json and repo.json (version and 3 download links).")

    log = (ROOT / "NeuroBoneEditor/UI/Windows/NeuroChangeLog.cs").read_text(encoding="utf-8")
    name = "Add" + version.replace(".", "_")
    if f"void {name}(" not in log or f"{name}\n" not in log.replace("\r\n", "\n").replace(",", ""):
        print(f"Still to do: add {name} to NeuroChangeLog.cs (the method and its line in the list at the top).")


if __name__ == "__main__":
    main()
