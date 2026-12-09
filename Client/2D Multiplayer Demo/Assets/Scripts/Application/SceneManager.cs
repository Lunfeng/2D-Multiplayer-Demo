using System;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityScenes = UnityEngine.SceneManagement.SceneManager;

namespace Game.Client
{
    internal sealed class SceneManager : Singleton<SceneManager>
    {
        internal const string BootScene = "Assets/Scenes/Boot.unity";
        internal const string BattleScene = "Assets/Scenes/Battle.unity";

        public SceneEnum CurrentScene = SceneEnum.Boot;

        /// <summary>按场景枚举加载单场景，并通过传入的回调通知加载结果。</summary>
        public void LoadScene(SceneEnum scene, Action<SceneEnum> ready = default, Action<SceneEnum> failed = default)
        {
            AsyncOperation operation;
            try
            {
                operation = UnityScenes.LoadSceneAsync(((int)scene), LoadSceneMode.Single); 
            }
            catch (Exception error)
            {
                Debug.LogError(error.Message);
                if(failed != null)
                {
                    failed.Invoke(scene);
                }
                return;
            }


            if (operation == null)
            {
                Debug.LogError($"Could not load {scene}.");
                return;
            }

            if(ready != null)
            {
                operation.completed += ((obj) =>
                {
                    CurrentScene = scene;
                    ready.Invoke(scene);
                });
            }
        }
    }

    public enum SceneEnum
    {
        Boot,
        Battle,
    }
}
