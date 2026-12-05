#if UNITY_5_3_OR_NEWER
using System;
using UnityEngine;

namespace Game.Replay
{
    internal static class ReplayEntry
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Run()
        {
            string[] args = Environment.GetCommandLineArgs();
            if (Array.IndexOf(args, "--sample") < 0)
                return;
            try
            {
#if ENABLE_IL2CPP
                const string backend = "IL2CPP";
#else
                const string backend = "Mono";
#endif
                ReplayTool.Run(args, $"Unity {Application.unityVersion}/{Application.platform}/{backend}");
                Application.Quit(0);
            }
            catch (Exception error)
            {
                Debug.LogException(error);
                Application.Quit(1);
            }
        }
    }
}
#endif
