using Fantasy;
using Fantasy.Platform.Net;
using Game.Server;

// 服务入口先加载注册程序集，再启动 Fantasy。
try
{
    AssemblyHelper.Initialize();
    await Entry.Start(new ConsoleLog());
    return 0;
}
catch (Exception exception)
{
    Console.Error.WriteLine(exception);
    return 1;
}
