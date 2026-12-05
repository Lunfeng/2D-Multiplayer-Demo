using Fantasy;
using Fantasy.Async;
using Fantasy.Entitas;
using Fantasy.Event;
using Game.Server.Gate;
using MongoDB.Driver;

namespace Game.Server.Hotfix.Gate;

public sealed class GatePersistence : Entity
{
    public GateMongoStore Store;
    public SettlementStore Settlements;
}

public sealed class InitializeGate : AsyncEventSystem<OnCreateScene>
{
    protected override async FTask Handler(OnCreateScene message)
    {
        var scene = message.Scene;
        if (scene.SceneConfigId != 1001)
            return;

        var accounts = scene.AddComponent<GateAccountComponent>(false);
        scene.AddComponent<GateRoomComponent>(false);
        scene.AddComponent<GateMatchesComponent>(false);
        var persistence = scene.AddComponent<GatePersistence>(false);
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
}
