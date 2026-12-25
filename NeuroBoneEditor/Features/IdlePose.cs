using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text;
using FFXIVClientStructs.Havok.Animation;
using FFXIVClientStructs.Havok.Animation.Animation;
using FFXIVClientStructs.Havok.Animation.Playback;
using FFXIVClientStructs.Havok.Animation.Playback.Control;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Container.Array;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;
using FFXIVClientStructs.Havok.Common.Base.Types;
using FFXIVClientStructs.Havok.Common.Serialize.Resource;
using FFXIVClientStructs.Havok.Common.Serialize.Util;
using NeuroBoneEditor.Features.Posing;
using Penumbra.GameData.Enums;

namespace NeuroBoneEditor.Features;

/// <summary>
/// The first moment of a standing idle, of the game or of a mod, to show a look in. The game itself unpacks the files, and after that nothing
/// of the game is used any more. The way to ask the game for it was learned from VFXEditor (MIT License, 0ceal0t).
/// </summary>
public static unsafe class IdlePose
{
    /// <summary>The highest number of a standing idle. 0 is how everybody stands at first, and /cpose goes to the next.</summary>
    public const int Last = 6;

    /// <summary>What an idle is called in lists.</summary>
    public static string NameOf(int idle)
        => idle == 0 ? "Idle 0 (the normal one)" : $"Idle {idle}";

    /// <summary>The files an idle can come from, the best one first: of the race itself, and then of those it borrows from.</summary>
    public static IEnumerable<(ushort Race, string Path)> Paths(ushort race, int idle)
        => ((GenderRace)race).Dependencies().Select(r => (ushort)r).Where(r => r != 0)
            .Select(r => (r, $"chara/human/c{r:D4}/animation/a0001/bt_common/{(idle == 0 ? "resident/idle" : $"emote/pose{idle:D2}_loop")}.pap"));

    /// <summary>Where the saved movement is in an animation file, and which one in it belongs to it. Null if it is not such a file.</summary>
    internal static (int Start, int End, int Number)? Find(ReadOnlySpan<byte> pap)
    {
        if (pap.Length < 26 || !pap.StartsWith("pap "u8))
            return null;

        var count = BinaryPrimitives.ReadInt16LittleEndian(pap[8..]);
        var info = BinaryPrimitives.ReadInt32LittleEndian(pap[14..]);
        var start = BinaryPrimitives.ReadInt32LittleEndian(pap[18..]);
        var end = BinaryPrimitives.ReadInt32LittleEndian(pap[22..]);
        if (count < 1 || info < 26 || (long)info + count * 40 > pap.Length || start < 26 || end > pap.Length || (long)end - start < 64 || !IsHavok(pap[start..]))
            return null;

        // The file of idle 0 also has what you do when you get hit, and that one comes first.
        var index = 0;
        for (var i = 0; i < count; i++)
        {
            if (Encoding.ASCII.GetString(pap.Slice(info + i * 40, 32)).Split('\0')[0].EndsWith("_id0", StringComparison.Ordinal))
                index = i;
        }

        return (start, end, BinaryPrimitives.ReadInt16LittleEndian(pap[(info + index * 40 + 34)..]));
    }

    /// <summary>The game does not look at what it gets, so only give it what it can read.</summary>
    private static bool IsHavok(ReadOnlySpan<byte> bytes)
        => bytes.Length > 64 && BinaryPrimitives.ReadUInt64LittleEndian(bytes) is 0x10C0C01057E0E057 or 0xD011FACECAB00D1E;

    /// <summary>Lets the game unpack an idle. Only on the main thread.</summary>
    /// <param name="sklb">The skeleton file of the body the idle is shown on.</param>
    /// <param name="race">The race of the body. An idle of another race leaves it its own proportions.</param>
    /// <param name="folder">Where two files can be for a moment.</param>
    /// <returns>Where every bone is, seen from the bone it hangs on. Null if this idle can not be shown on this body.</returns>
    public static Dictionary<string, BonePose>? Read(byte[] pap, byte[] sklb, ushort race, string folder)
    {
        var from = sklb.AsSpan().IndexOf((ReadOnlySpan<byte>)[0x1E, 0x0D, 0xB0, 0xCA, 0xCE, 0xFA, 0x11, 0xD0]);
        if (Find(pap) is not { } place || from < 0 || !IsHavok(sklb.AsSpan(from)))
            return null;

        hkResource* bones = null, movement = null;
        try
        {
            var skeletons = Load(sklb[from..], Path.Combine(folder, "idle_bones.hkx"), out bones);
            var animations = Load(pap[place.Start..place.End], Path.Combine(folder, "idle_movement.hkx"), out movement);
            if (skeletons == null || animations == null || skeletons->Skeletons.Length == 0 || skeletons->Skeletons[0].ptr == null
             || place.Number < 0 || place.Number >= animations->Bindings.Length || animations->Bindings[place.Number].ptr == null)
                return null;

            // The file says itself which race its bones are of. Where it lies does not: mods often give one file to every race.
            var own = BinaryPrimitives.ReadInt16LittleEndian(pap.AsSpan(10)) == race;
            return Sample(skeletons->Skeletons[0].ptr, animations->Bindings[place.Number].ptr, own);
        }
        finally
        {
            if (movement != null)
                movement->RemoveReference();
            if (bones != null)
                bones->RemoveReference();
        }
    }

    /// <summary>Lets the game open one file. What it gives is gone once the resource is given back.</summary>
    private static hkaAnimationContainer* Load(byte[] bytes, string temporary, out hkResource* resource)
    {
        resource = null;
        var registry = hkBuiltinTypeRegistry.Instance();
        if (registry == null)
            return null;

        var path = nint.Zero;
        try
        {
            File.WriteAllBytes(temporary, bytes);
            path = Marshal.StringToHGlobalAnsi(temporary);
            var options = new hkSerializeUtil.LoadOptions
            {
                TypeInfoRegistry = registry->GetTypeInfoRegistry(),
                ClassNameRegistry = registry->GetClassNameRegistry(),
                Flags = new hkFlags<hkSerializeUtil.LoadOptionBits, int> { Storage = (int)hkSerializeUtil.LoadOptionBits.Default },
            };
            resource = hkSerializeUtil.LoadFromFile((byte*)path, null, &options);
            var root = resource == null ? null : (hkRootLevelContainer*)resource->GetContentsPointer("hkRootLevelContainer"u8, registry->GetTypeInfoRegistry());
            return root == null ? null : (hkaAnimationContainer*)root->findObjectByName("hkaAnimationContainer"u8, null);
        }
        finally
        {
            if (path != nint.Zero)
                Marshal.FreeHGlobal(path);
            try
            {
                File.Delete(temporary);
            }
            catch (Exception)
            {
                // Something still looks at it, such as a virus scanner. The next one goes over it.
            }
        }
    }

    /// <summary>The game writes to every bone the animation names without looking if there is one, which breaks its memory. So nothing is used that does not fit.</summary>
    private static bool Fits(hkaSkeleton* skeleton, hkaAnimationBinding* binding, hkaAnimation* animation)
    {
        static bool Inside(hkArray<short> list, int tracks, int there)
        {
            // Without a list, every track goes to the bone with the same number.
            if (list.Length == 0)
                return tracks <= there;
            if (list.Length < tracks || list.Data == null)
                return false;

            for (var i = 0; i < list.Length; i++)
            {
                if (list[i] < 0 || list[i] >= there)
                    return false;
            }

            return true;
        }

        var parts = binding->PartitionIndices;
        for (var i = 0; i < parts.Length; i++)
        {
            if (parts[i] < 0 || parts[i] >= skeleton->Partitions.Length)
                return false;
        }

        return Inside(binding->TransformTrackToBoneIndices, animation->NumberOfTransformTracks, skeleton->Bones.Length)
            && Inside(binding->FloatTrackToFloatSlotIndices, animation->NumberOfFloatTracks, skeleton->FloatSlots.Length);
    }

    /// <summary>Lets the game work out every bone at the first moment, and copies the result.</summary>
    private static Dictionary<string, BonePose>? Sample(hkaSkeleton* skeleton, hkaAnimationBinding* binding, bool own)
    {
        var animation = binding->Animation.ptr;
        var bones = skeleton->Bones.Length;
        // One that only works on top of another can not be shown by itself.
        if (animation == null || bones is 0 or > 2000 || skeleton->ReferencePose.Length < bones || animation->NumberOfTransformTracks <= 0
         || binding->BlendHint.Storage != 0 || !Fits(skeleton, binding, animation))
            return null;

        var control = (hkaAnimationControl*)Zeroed(sizeof(hkaAnimationControl));
        var animated = (hkaAnimatedSkeleton*)Zeroed(sizeof(hkaAnimatedSkeleton));
        var transforms = (hkQsTransformf*)Zeroed((bones + 1) * sizeof(hkQsTransformf));
        var floats = (float*)Zeroed((skeleton->FloatSlots.Length + 4) * sizeof(float));
        var (rest, now) = (new Dictionary<string, BonePose>(), new Dictionary<string, BonePose>());
        try
        {
            control->Ctor1(binding);
            animated->Ctor1(skeleton);
            animated->addAnimationControl(control);
            try
            {
                control->LocalTime = 0;
                animated->sampleAndCombineAnimations(transforms, floats);
            }
            finally
            {
                animated->removeAnimationControl(control);
            }

            for (var i = 0; i < bones; i++)
            {
                var name = skeleton->Bones[i].Name.String ?? string.Empty;
                var made = From(skeleton->ReferencePose[i]);
                if (name.Length > 0 && rest.TryAdd(name, made))
                    now[name] = From(transforms[i]) is { IsUsable: true } usable ? usable : made;
            }
        }
        finally
        {
            NativeMemory.AlignedFree(floats);
            NativeMemory.AlignedFree(transforms);
            NativeMemory.AlignedFree(animated);
            NativeMemory.AlignedFree(control);
        }

        if (!own)
            KeepProportions(rest, now);
        return now;

        static void* Zeroed(int size)
        {
            var made = NativeMemory.AlignedAlloc((nuint)size, 16);
            NativeMemory.Clear(made, (nuint)size);
            return made;
        }
    }

    /// <summary>An idle of another race turns the bones, but does not make them longer. How high the hips are follows the length of the legs.</summary>
    internal static void KeepProportions(Dictionary<string, BonePose> rest, Dictionary<string, BonePose> now)
    {
        var (mine, theirs) = (0f, 0f);
        foreach (var bone in (string[])["j_asi_b_l", "j_asi_c_l", "j_asi_d_l"])
        {
            if (rest.TryGetValue(bone, out var made))
                (mine, theirs) = (mine + made.Position.Length(), theirs + now[bone].Position.Length());
        }

        var share = theirs > 0.01f && mine > 0.01f ? Math.Clamp(mine / theirs, 0.4f, 2.5f) : 1f;
        foreach (var (name, made) in rest)
            now[name] = now[name] with { Position = name is "n_root" or "n_hara" ? now[name].Position * share : made.Position };
    }

    private static BonePose From(in hkQsTransformf t)
        => new(new Vector3(t.Translation.X, t.Translation.Y, t.Translation.Z), new Quaternion(t.Rotation.X, t.Rotation.Y, t.Rotation.Z, t.Rotation.W), new Vector3(t.Scale.X, t.Scale.Y, t.Scale.Z));
}
