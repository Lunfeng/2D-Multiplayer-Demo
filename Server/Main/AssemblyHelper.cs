using Fantasy.Helper;
using Fantasy;
using Game.Server.Hotfix;

namespace Game.Server;

/// <summary>确保协议、业务和入口程序集被 Fantasy 的注册流程加载。</summary>
internal static class AssemblyHelper
{
    /// <summary>在服务启动之前加载三份程序集，使生成的 Handler 和生命周期系统可被发现。</summary>
    internal static void Initialize()
    {
        typeof(C2G_LoginRequest).Assembly.EnsureLoaded();
        typeof(OnCreateSceneHandler).Assembly.EnsureLoaded();
        typeof(AssemblyHelper).Assembly.EnsureLoaded();
    }
}
