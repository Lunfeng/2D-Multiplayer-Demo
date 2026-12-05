using Fantasy.Helper;
using Fantasy;
using Game.Server.Hotfix;

namespace Game.Server;

internal static class AssemblyHelper
{
    internal static void Initialize()
    {
        typeof(C2G_LoginRequest).Assembly.EnsureLoaded();
        typeof(RootLifecycle).Assembly.EnsureLoaded();
        typeof(AssemblyHelper).Assembly.EnsureLoaded();
    }
}
