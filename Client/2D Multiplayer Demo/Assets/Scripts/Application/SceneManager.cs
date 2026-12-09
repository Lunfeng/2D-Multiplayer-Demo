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

        //public Action<SceneEnum> OnSceneLoaded;

        //private (string Key, Action<Scene> Ready, Action<string> Failed)? _pending;
        //private bool _loading;
        //private bool _disposed;

        //internal static Scene GetActiveScene() => UnityScenes.GetActiveScene();

        //internal void LoadBoot(Action<string> failed) => Load(BootScene, null, failed);

        //internal void Load(string sceneKey, Action<Scene> ready, Action<string> failed)
        //{
        //    _pending = (sceneKey, ready, failed);
        //    if (!_loading)
        //        LoadNext();
        //}

        public SceneEnum CurrentScene = SceneEnum.Boot;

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


        //private void LoadNext()
        //{
        //    var request = _pending.Value;
        //    _pending = null;
        //    var active = GetActiveScene();
        //    if (request.Key == BootScene && active.path == BootScene)
        //    {
        //        request.Ready?.Invoke(active);
        //        return;
        //    }

        //    AsyncOperation operation;
        //    try
        //    {
        //        operation = UnityScenes.LoadSceneAsync(request.Key, LoadSceneMode.Single);
        //    }
        //    catch (Exception error)
        //    {
        //        request.Failed(error.Message);
        //        return;
        //    }

        //    if (operation == null)
        //    {
        //        request.Failed($"Could not load {request.Key}.");
        //        return;
        //    }

        //    _loading = true;
        //    operation.completed += _ =>
        //    {
        //        _loading = false;
        //        if (_disposed)
        //            return;

        //        if (_pending.HasValue)
        //            LoadNext();
        //        else
        //            request.Ready?.Invoke(GetActiveScene());
        //    };
        //}

        //public void Dispose()
        //{
        //    _disposed = true;
        //    _pending = null;
        //}
    }

    public enum SceneEnum
    {
        Boot,
        Battle,
    }
}
