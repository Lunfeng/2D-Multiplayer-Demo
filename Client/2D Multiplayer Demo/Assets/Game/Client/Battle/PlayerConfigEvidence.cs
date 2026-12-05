using System;
using UnityEngine;

namespace Game.Client
{
    internal static class PlayerConfigEvidence
    {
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
