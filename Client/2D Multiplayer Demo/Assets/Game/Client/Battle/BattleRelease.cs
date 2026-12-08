using System;
using System.IO;
using Game.Battle.Core;
using UnityEngine;

namespace Game.Client
{
    /// <summary>把服务端同步的地图版本映射到本地表现场景。</summary>
    public static class BattleRelease
    {
        [Serializable]
        private sealed class MapManifest
        {
            public uint MapId, MapVersion;
            public string SceneKey;
        }

        public static string SceneFor(BattleSyncState state)
        {
            var release = Resources.Load<TextAsset>("BattleConfig/release");
            if (release == null)
                throw new FileNotFoundException("Missing battle map manifest.");
            var manifest = JsonUtility.FromJson<MapManifest>(release.text);
            if (manifest == null || manifest.MapId != state.MapId || manifest.MapVersion != state.MapVersion ||
                string.IsNullOrWhiteSpace(manifest.SceneKey))
                throw new InvalidDataException("对局地图版本不兼容，请更新客户端。");
            return manifest.SceneKey;
        }
    }
}
