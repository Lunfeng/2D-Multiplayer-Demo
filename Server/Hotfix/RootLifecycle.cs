using Fantasy;
using Fantasy.Async;
using Fantasy.Event;
using Game.Server.Battle;
using Game.Server.Gate;
using Game.Server.Hotfix.Battle;
using Game.Server.Hotfix.Gate;
using MongoDB.Driver;

namespace Game.Server.Hotfix;

/// <summary>按配置场景类型初始化 Root。单局 SubScene 的状态在创建对局时挂载。</summary>
public sealed class RootLifecycle : AsyncEventSystem<OnCreateScene>
{
    /// <summary>只对 Root 分派初始化，同类型 Battle SubScene 复用所属 Root 的调度。</summary>
    protected override async FTask Handler(OnCreateScene data)
    {
        var scene = data.Scene;
        if (scene.SceneRuntimeType != SceneRuntimeType.Root)
            return;

        Log.Info($"Demo root ready. SceneId={scene.SceneConfigId} Type={scene.SceneType} Runtime={scene.SceneRuntimeType} Address={scene.Address}");
        switch (scene.SceneType)
        {
            case SceneType.Gate:
                await InitializeGate(scene);
                break;
            case SceneType.Battle:
                InitializeBattleRoot(scene);
                break;
        }
    }

    /// <summary>挂载 Gate 的业务组件，账号与结算索引都初始化成功后发布就绪。</summary>
    private static async FTask InitializeGate(Scene scene)
    {
        var accounts = scene.AddComponent<GateAccountComponent>(false);
        scene.AddComponent<GateRoomComponent>(false);
        scene.AddComponent<GateMatchesComponent>(false);
        var persistence = scene.AddComponent<GatePersistenceComponent>(false);
        var database = (IMongoDatabase)scene.World.Database.GetDatabaseInstance;
        persistence.Store = new GateMongoStore(database);
        persistence.Settlements = new SettlementStore(database);
        while (!scene.IsDisposed)
        {
            try
            {
                await persistence.Store.Initialize();
                await persistence.Settlements.Initialize();
                accounts.Ready = true;
                Log.Info("Gate account and room services are ready.");
                return;
            }
            catch (Exception error) when (error is MongoException or TimeoutException)
            {
                Log.Error(error);
                await scene.TimerComponent.Net.WaitAsync(1000);
            }
        }
    }

    /// <summary>创建 Battle Root 的对局注册表，并启动该 Root 唯一的调度器。</summary>
    private static void InitializeBattleRoot(Scene scene)
    {
        var registry = scene.AddComponent<BattleRegistryComponent>(false);
        registry.StartTimer();
    }
}
