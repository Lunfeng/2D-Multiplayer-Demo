using Fantasy;
using Fantasy.Async;
using Fantasy.Event;

namespace Game.Server.Hotfix;

public sealed class RootLifecycle : AsyncEventSystem<OnCreateScene>
{
    protected override async FTask Handler(OnCreateScene data)
    {
        Log.Info($"Demo root ready. SceneId={data.Scene.SceneConfigId} Address={data.Scene.Address}");
        await FTask.CompletedTask;
    }
}
