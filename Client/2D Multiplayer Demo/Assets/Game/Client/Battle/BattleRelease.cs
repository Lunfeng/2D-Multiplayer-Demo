using System.IO;
using Game.Battle.Core;
using UnityEngine;

namespace Game.Client
{
    public static class BattleRelease
    {
        public const string ResourceFolder = "BattleConfig/";

        // BattleConfig/release.json 由地图导出器生成，记录模拟版本、地图 ID 和版本、规则版本、
        // 地图和规则的文件名及 SHA-256，以及 Unity 要加载的场景名。
        // 先校验本地文件与清单一致，再生成 BattleConfig。恢复快照时会用配置键确认本局版本，
        // 避免客户端用不同的出生点或规则重算服务端确认帧。
        public static BattleConfig Load(out BattleReleaseManifest manifest)
        {
            var release = Resources.Load<TextAsset>(ResourceFolder + "release");
            if (release == null)
                throw new FileNotFoundException("Missing battle release manifest.");
            manifest = JsonUtility.FromJson<BattleReleaseManifest>(release.text);
            var map = ReadBytes(manifest.MapFile);
            var rules = ReadBytes(manifest.RulesFile);
            if (!BattleConfigCodec.TryLoad(manifest.Key, map, rules, manifest.Digests, out var config, out var error))
                throw new InvalidDataException($"Battle configuration error: {error}");
            return config;
        }

        public static byte[] ReadBytes(string file)
        {
            var asset = Resources.Load<TextAsset>(ResourceFolder + Path.GetFileNameWithoutExtension(file));
            if (asset == null)
                throw new FileNotFoundException($"Missing battle release asset: {file}");
            return asset.bytes;
        }
    }
}
