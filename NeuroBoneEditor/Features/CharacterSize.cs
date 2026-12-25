using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using Penumbra.GameData.Enums;
using Penumbra.GameData.Files;

namespace NeuroBoneEditor.Features;

/// <summary>How large the game shows a character. The models are the same for everyone of a race: the height from the character creation comes on top.</summary>
public static unsafe class CharacterSize
{
    /// <param name="address">Of the character, or 0.</param>
    /// <returns>1 when it is as large as the models, or not known.</returns>
    public static float Of(nint address)
    {
        if (address == 0)
            return 1f;

        var shown = (CharacterBase*)((Character*)address)->GameObject.DrawObject;
        if (shown == null || shown->Skeleton == null)
            return 1f;

        var size = shown->Skeleton->Transform.Scale.Y;
        return float.IsFinite(size) && size is > 0.1f and < 10f ? size : 1f;
    }

    /// <summary>The same for a character that is not in the game now, from what was chosen for it.</summary>
    /// <param name="table">The file human.cmp of the game, with the smallest and largest size of every clan.</param>
    /// <param name="height">From 0 to 100, as in the character creation.</param>
    /// <param name="changed">What a mod makes of a size, or null if no mod does.</param>
    public static float Of(byte[]? table, SubRace clan, bool isFemale, int height, Func<SubRace, RspAttribute, float?> changed)
    {
        if (table == null || table.Length < sizeof(CmpData) || clan < SubRace.Midlander || (int)clan > 16)
            return 1f;

        fixed (byte* start = table)
        {
            // Counted from the end of the file, as the sizes are the last thing in it.
            var scale = ((CmpData.Scale*)(start + table.Length - sizeof(CmpData.RacialScaling)))[((int)clan - 1) / 2 * 10 + ((int)clan - 1) % 2];
            var (least, most) = isFemale ? (RspAttribute.FemaleMinSize, RspAttribute.FemaleMaxSize) : (RspAttribute.MaleMinSize, RspAttribute.MaleMaxSize);
            var between = isFemale ? scale.FemaleHeight : scale.MaleHeight;
            var (low, high) = (changed(clan, least) ?? between.Minimum, changed(clan, most) ?? between.Maximum);
            var size = low + (high - low) * Math.Clamp(height, 0, 100) / 100f;
            return float.IsFinite(size) && size > 0f ? size : 1f;
        }
    }
}
