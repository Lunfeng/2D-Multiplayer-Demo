using System;
using UnityEngine;

namespace Game.Client
{
    /// <summary>发布 Player 的配置验收入口，记录实际打包的版本和摘要。</summary>
    internal static class PlayerConfigEvidence
    {
        /// <summary>按命令行开关输出配置校验证据。</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void PrintConfig()
        {
            if (Application.isEditor || Array.IndexOf(Environment.GetCommandLineArgs(), "-demoConfigInfo") < 0)
                return;
            try
            {
                BattleRelease.Load(out var manifest);
                Debug.Log(manifest.ToString());
                Application.Quit(0);
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
                Application.Quit(1);
            }
        }
    }
}
