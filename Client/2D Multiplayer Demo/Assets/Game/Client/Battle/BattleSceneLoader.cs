using System;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Game.Client
{
    /// <summary>串行拥有战斗地图的加载、激活和卸载。取消后的回调只处理原请求拿到的 Scene 句柄。</summary>
    internal sealed class BattleSceneLoader
    {
        /// <summary>一次加载请求及其完成通知，保留到该请求的地图交接或清理完成。</summary>
        private sealed class LoadRequest
        {
            public string SceneKey;
            public double ActivateAt;
            public Action<BattleSceneView> Ready;
            public Action<string> Failed;
            public bool Cancelled;
        }

        private LoadRequest _queued, _loading;
        private AsyncOperation _operation;
        private Scene _scene;
        private BattleSceneView _view;

        /// <summary>当前对局仍在等待地图，包括上一局正在释放地图的时间。</summary>
        public bool IsLoading => _queued != null || _loading != null && !_loading.Cancelled;

        /// <summary>请求装载当前对局的地图。若上一场景尚未完全卸载，请求会排队。</summary>
        /// <param name="activateAt">测试用激活时刻，零表示让 Unity 立即激活。</param>
        public void Load(string sceneKey, double activateAt, Action<BattleSceneView> ready, Action<string> failed)
        {
            Cancel();
            _queued = new LoadRequest { SceneKey = sceneKey, ActivateAt = activateAt, Ready = ready, Failed = failed };
            StartNextLoad();
        }

        /// <summary>解除测试中的激活等待。生产加载直接走 Unity 正常激活。</summary>
        public void Tick(double now)
        {
            if (_loading != null && _operation != null && now >= _loading.ActivateAt && !_operation.allowSceneActivation)
                _operation.allowSceneActivation = true;
        }

        /// <summary>使当前加载失去绑定资格。Unity 无法撤销 Additive 加载，先放行激活，再卸载它自己的句柄。</summary>
        public void Cancel()
        {
            _queued = null;
            if (_loading != null)
            {
                _loading.Cancelled = true;
                if (_operation != null)
                    _operation.allowSceneActivation = true;
                return;
            }
            if (_operation == null)
                UnloadOwnedScene();
        }

        /// <summary>只有上一个操作全部结束才启动新加载，避免同名场景回调相互清理。</summary>
        private void StartNextLoad()
        {
            if (_operation != null || _queued == null || _scene.IsValid())
                return;
            var request = _loading = _queued;
            _queued = null;
            try
            {
                SceneManager.sceneLoaded += CaptureLoadedScene;
                _operation = SceneManager.LoadSceneAsync(request.SceneKey, LoadSceneMode.Additive);
                if (_operation == null)
                    throw new InvalidOperationException("Unity 没有创建场景加载操作。");
                _operation.allowSceneActivation = request.ActivateAt <= 0;
                _operation.completed += CompleteLoad;
            }
            catch (Exception error)
            {
                SceneManager.sceneLoaded -= CaptureLoadedScene;
                _operation = null;
                _loading = null;
                request.Failed($"地图 {request.SceneKey} 加载失败：{error.Message}");
                UnloadOwnedScene();
                StartNextLoad();
            }
        }

        /// <summary>接收 Unity 加载事件携带的实际 Scene 实例。当前加载期间只认目标路径或场景名。</summary>
        private void CaptureLoadedScene(Scene scene, LoadSceneMode mode)
        {
            if (mode == LoadSceneMode.Additive && _loading != null && !_scene.IsValid() &&
                (scene.path == _loading.SceneKey || scene.name == _loading.SceneKey))
                _scene = scene;
        }

        /// <summary>完成加载后交付当前地图，或仅卸载已取消请求生成的实例。</summary>
        private void CompleteLoad(AsyncOperation operation)
        {
            if (operation != _operation)
                return;
            SceneManager.sceneLoaded -= CaptureLoadedScene;
            _operation = null;
            var request = _loading;
            _loading = null;

            if (!request.Cancelled && _scene.IsValid() && _scene.isLoaded)
            {
                foreach (var root in _scene.GetRootGameObjects())
                {
                    _view = root.GetComponentInChildren<BattleSceneView>();
                    if (_view != null)
                        break;
                }
                if (_view != null)
                {
                    request.Ready(_view);
                    return;
                }
            }

            if (!request.Cancelled)
                request.Failed($"地图 {request.SceneKey} 缺少战斗视图。");
            if (_operation == null)
                UnloadOwnedScene();
            StartNextLoad();
        }

        /// <summary>按捕获的句柄卸载地图，确保相同场景名的其他实例不受影响。</summary>
        private void UnloadOwnedScene()
        {
            var scene = _scene;
            _scene = default;
            _view = null;
            if (!scene.IsValid() || !scene.isLoaded)
                return;

            foreach (var root in scene.GetRootGameObjects())
                root.SetActive(false);
            _operation = SceneManager.UnloadSceneAsync(scene);
            if (_operation != null)
                _operation.completed += CompleteUnload;
        }

        /// <summary>旧场景移除后允许下一局开始加载。</summary>
        private void CompleteUnload(AsyncOperation operation)
        {
            if (operation != _operation)
                return;
            _operation = null;
            StartNextLoad();
        }
    }
}
