using NeuroBoneEditor.UI.Windows.Controls;
using NeuroBoneEditor.Core.Data;
using NeuroBoneEditor.Core.Helpers;
using NeuroBoneEditor.Features;

namespace NeuroBoneEditor.UI.Windows.MainWindow.Tabs.Templates;

/// <summary>The bone filter: checkboxes that decide which bone dots the 3D view shows.</summary>
public partial class BoneEditorPanel
{
    private const int BoneFilterColumns = 6;

    private static readonly string[] BoneCategories =
    {
        "Body", "Chest", "Arms", "Hands", "Legs", "Feet",
        "Face", "Eyes", "Cheeks", "Lips", "Jaw", "Ears",
        "Hair", "Tail", "Clothes", "YAS", "IVCS", Roots, "Other"
    };

    // Bones that carry a whole part, and lie in the way of the bones people really use.
    private const string Roots = "Roots";

    // Clothing and unnamed physics bones are hidden at first. There are hundreds of them.
    private static readonly string[] HiddenByDefault = { "Clothes", "Other", Roots };

    private HashSet<string> HiddenBoneDots
    {
        get
        {
            var editor = _configuration.EditorConfiguration;
            editor.HiddenBoneDots ??= new HashSet<string>(HiddenByDefault);
            if (!editor.RootDotsHiddenOnce)
            {
                editor.RootDotsHiddenOnce = true;
                editor.HiddenBoneDots.Add(Roots);
            }

            return editor.HiddenBoneDots;
        }
    }

    /// <summary>Which group of the filter a bone is in, by its name in the game.</summary>
    internal static string BoneCategory(string bone)
    {
        if (bone is "n_root" or "j_f_face" or "j_f_mab_l" or "j_f_mab_r")
            return Roots;

        // "Breast B" belongs with the normal breast bones, so it also shows while the other IVCS bones are hidden.
        if (bone.StartsWith("iv_c_mune", StringComparison.Ordinal))
            return "Chest";

        // Extra bones from body and animation mods, kept apart from the game's own.
        if (bone.StartsWith("ya_", StringComparison.Ordinal))
            return "YAS";
        if (bone.StartsWith("iv_", StringComparison.Ordinal))
            return "IVCS";

        switch (BoneData.GetBoneFamily(bone))
        {
            case BoneData.BoneFamily.Root:
            case BoneData.BoneFamily.Spine: return "Body";
            case BoneData.BoneFamily.Chest: return "Chest";
            case BoneData.BoneFamily.Arms: return "Arms";
            case BoneData.BoneFamily.Hands: return "Hands";
            case BoneData.BoneFamily.Legs: return "Legs";
            case BoneData.BoneFamily.Feet: return "Feet";
            case BoneData.BoneFamily.Face: return "Face";
            case BoneData.BoneFamily.Eyes: return "Eyes";
            case BoneData.BoneFamily.Cheeks: return "Cheeks";
            case BoneData.BoneFamily.Lips: return "Lips";
            case BoneData.BoneFamily.Jaw:
            case BoneData.BoneFamily.Tongue: return "Jaw";
            case BoneData.BoneFamily.Ears: return "Ears";
            case BoneData.BoneFamily.Hair: return "Hair";
            case BoneData.BoneFamily.Tail: return "Tail";
            case BoneData.BoneFamily.Groin: return "IVCS";
            case BoneData.BoneFamily.Earrings:
            case BoneData.BoneFamily.Hat:
            case BoneData.BoneFamily.Cape:
            case BoneData.BoneFamily.Armor:
            case BoneData.BoneFamily.Skirt:
            case BoneData.BoneFamily.Equipment: return "Clothes";
        }

        // Bones Customize+ has no entry for: go by how the game names them.
        if (bone.StartsWith("j_f_mab", StringComparison.Ordinal) || bone.StartsWith("j_f_eye", StringComparison.Ordinal) || bone.StartsWith("j_f_iris", StringComparison.Ordinal))
            return "Eyes";
        if (bone.StartsWith("j_f_", StringComparison.Ordinal))
            return "Face";
        if (bone.StartsWith("j_ex_h", StringComparison.Ordinal) || bone.StartsWith("j_kami", StringComparison.Ordinal))
            return "Hair";
        if (bone.StartsWith("j_ex_met", StringComparison.Ordinal) || bone.StartsWith("j_ex_top", StringComparison.Ordinal) || bone.StartsWith("j_sk_", StringComparison.Ordinal))
            return "Clothes";

        return "Other";
    }

    private bool BoneDotShown(string bone)
        => !HiddenBoneDots.Contains(BoneCategory(bone));

    /// <summary>The ticks for which bones get a dot in the view.</summary>
    private void DrawBoneFilter()
    {
        var hidden = HiddenBoneDots;
        if (!Im.Tree.Header(!hidden.SetEquals(HiddenByDefault) ? $"Bone filter (changed)###bonefilter" : $"Bone filter###bonefilter"))
            return;

        var changed = false;
        if (NeuroStyle.Button("Default", "bonefilterdefault", NeuroStyle.Choice, Vector2.Zero))
        {
            hidden.Clear();
            hidden.UnionWith(HiddenByDefault);
            changed = true;
        }
        CtrlHelper.AddHoverText("Shows all groups except Clothes, Roots and Other, as you rarely need those.\nPress this if unsure.");

        Im.Line.Same();
        if (NeuroStyle.Button("All", "bonefilterall", NeuroStyle.Choice, Vector2.Zero))
        {
            hidden.Clear();
            changed = true;
        }
        CtrlHelper.AddHoverText("Shows the dots of every bone. This can be a lot of dots.");

        Im.Line.Same();
        if (NeuroStyle.Button("None", "bonefilternone", NeuroStyle.Choice, Vector2.Zero))
        {
            hidden.UnionWith(BoneCategories);
            changed = true;
        }
        CtrlHelper.AddHoverText("Hides all dots. Then tick just the groups you want to see.");

        Im.Line.Same();
        if (Im.Button($"Only {CreatorPartNames[_creatorPart]}###bonefiltertab"))
        {
            hidden.Clear();
            hidden.UnionWith(BoneCategories);
            foreach (var node in _viewNodes)
            {
                if (node.Name.Length > 0 && BoneCategory(node.Name) != Roots && InCreatorPart(_creatorPart, BoneData.GetBoneFamily(node.Name)))
                    hidden.Remove(BoneCategory(node.Name));
            }

            changed = true;
        }
        CtrlHelper.AddHoverText($"Shows only the dots that belong to the open {CreatorPartNames[_creatorPart]} tab.\nPress it again after opening another tab.");

        var counts = _viewNodes.Where(n => n.Name.Length > 0).Select(n => n.Name).Distinct()
            .GroupBy(BoneCategory).ToDictionary(g => g.Key, g => g.Count());
        using (var table = Im.Table.Begin("bonefiltertable"u8, BoneFilterColumns, TableFlags.SizingStretchSame))
        {
            if (table)
            {
                foreach (var category in BoneCategories)
                {
                    // Skip groups this character has no bones for.
                    if (!counts.TryGetValue(category, out var count))
                        continue;

                    Im.Table.NextColumn();
                    var shown = !hidden.Contains(category);
                    var clicked = CtrlHelper.Checkbox($"{category} ({count})###bonefilter{category}", ref shown);
                    CtrlHelper.AddHoverText(category switch
                    {
                        "YAS" or "IVCS" => "Extra bones that come from mods. They only do something with body or clothing mods made for them.",
                        Roots => "The root of the body, the root of the face and the eye sockets. Each one moves a whole part at once.",
                        "Other" => "Bones without a known name. Leave this off if unsure.",
                        "Clothes" => "Bones that move clothes, like skirts and capes. Leave this off if unsure.",
                        _ => "Shows or hides these dots in the 3D view. Hiding dots does not change your edits.\nThe number is how many bones are in this group."
                    });
                    if (!clicked)
                        continue;

                    if (shown)
                        hidden.Remove(category);
                    else
                        hidden.Add(category);
                    changed = true;
                }
            }
        }

        if (changed)
            _configuration.Save();
    }
}
