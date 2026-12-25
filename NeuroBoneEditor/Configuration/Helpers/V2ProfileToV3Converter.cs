using NeuroBoneEditor.Configuration.Data.Version2;
using NeuroBoneEditor.Configuration.Data.Version3;
using NeuroBoneEditor.Core.Data;

namespace NeuroBoneEditor.Configuration.Helpers;

/// <summary>Turns profiles of the second version of Customize+ into those of the third.</summary>
internal static class V2ProfileToV3Converter
{
    public static Version3Profile Convert(Version2Profile v2Profile)
    {
        Version3Profile newProfile = new()
        {
            CharacterName = v2Profile.CharacterName,
            ProfileName = v2Profile.ScaleName,
            Enabled = v2Profile.BodyScaleEnabled
        };

        foreach (var kvp in v2Profile.Bones)
        {
            var novelValues = kvp.Value.Position != Vector3.Zero
                              || kvp.Value.Rotation != Vector3.Zero
                              || kvp.Value.Scale != Vector3.One;

            if (novelValues || kvp.Key == Constants.RootBoneName)
            {
                newProfile.Bones[kvp.Key] = new V3BoneTransform
                {
                    Translation = kvp.Value.Position,
                    Rotation = kvp.Value.Rotation,
                    Scaling = kvp.Value.Scale
                };
            }
        }

        return newProfile;
    }
}
