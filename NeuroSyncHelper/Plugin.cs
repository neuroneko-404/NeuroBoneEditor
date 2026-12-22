using Dalamud.Plugin;

namespace NeuroSyncHelper;

/// <summary>
/// Empty on purpose. Lightless looks for a loaded plugin with the internal name "CustomizePlus" before it asks for
/// body shapes. Neuro Bone Editor answers those questions; this only makes Lightless ask them.
/// </summary>
public sealed class Plugin : IDalamudPlugin
{
    public void Dispose()
    { }
}
