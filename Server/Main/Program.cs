using Fantasy;
using Fantasy.Platform.Net;
using Game.Server;

try
{
    AssemblyHelper.Initialize();
    if (args.Length == 1 && args[0] == "--config-info")
    {
        BattleRelease.PrintInfo();
        return 0;
    }

    await Entry.Start(new ConsoleLog());
    return 0;
}
catch (Exception exception)
{
    Console.Error.WriteLine(exception);
    return 1;
}
