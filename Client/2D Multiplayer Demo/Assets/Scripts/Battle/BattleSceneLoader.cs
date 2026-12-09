using System;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Game.Client
{
    internal sealed class BattleSceneLoader
    {
        internal const string BootScene = "Assets/Game/Scenes/Boot.unity";

        private sealed class LoadRequest
        {
            public string SceneKey;
            public Action<Scene> Ready;
            public Action<string> Failed;
        }

        private LoadRequest _pending;
        private AsyncOperation _operation;
        private bool _disposed;

        public void Load(string sceneKey, Action<Scene> ready, Action<string> failed)
        {
            _pending = new LoadRequest { SceneKey = sceneKey, Ready = ready, Failed = failed };
            StartNextLoad();
        }

        private void StartNextLoad()
        {
            if (_disposed || _operation != null || _pending == null)
                return;

            var request = _pending;
            _pending = null;
            var active = SceneManager.GetActiveScene();
            if (request.SceneKey == BootScene && active.path == BootScene)
            {
                request.Ready(active);
                return;
            }

            try
            {
                _operation = SceneManager.LoadSceneAsync(request.SceneKey, LoadSceneMode.Single)
                    ?? throw new InvalidOperationException($"Could not load {request.SceneKey}.");
            }
            catch (Exception error)
            {
                request.Failed(error.Message);
                return;
            }

            _operation.completed += operation => CompleteLoad(operation, request);
        }

        private void CompleteLoad(AsyncOperation operation, LoadRequest request)
        {
            if (_disposed || operation != _operation)
                return;

            _operation = null;
            if (_pending != null)
            {
                StartNextLoad();
                return;
            }

            var scene = SceneManager.GetActiveScene();
            if (scene.path == request.SceneKey || scene.name == request.SceneKey)
                request.Ready(scene);
            else
                request.Failed($"Unexpected active scene: {scene.path}");
        }

        public void Dispose()
        {
            _disposed = true;
            _pending = null;
        }
    }
}
