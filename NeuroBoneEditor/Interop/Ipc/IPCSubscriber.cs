namespace NeuroBoneEditor.Interop.Ipc;

public interface IIpcSubscriber : IDisposable
{
    void Initialize();
    bool CheckApiVersion();
}