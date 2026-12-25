namespace NeuroBoneEditor.Interop.Ipc;

/// <summary>A link with another plugin.</summary>
public interface IIpcSubscriber : IDisposable
{
    void Initialize();
    bool CheckApiVersion();
}