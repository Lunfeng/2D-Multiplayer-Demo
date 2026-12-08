using System.Text.Json;
using Game.Battle.Core;

namespace Game.Server;

/// <summary>服务端发布配置入口，读取权威模拟使用的地图及规则。</summary>
public static class BattleRelease
{
    /// <summary>验证配置键与文件摘要后解码地图和规则。错误产物不能用于创建对局。</summary>
    public static BattleConfig Load(out BattleReleaseManifest manifest)
    {
        string root = Path.Combine(AppContext.BaseDirectory, "BattleConfig");
        manifest = JsonSerializer.Deserialize<BattleReleaseManifest>(File.ReadAllText(Path.Combine(root, "release.json")),
            new JsonSerializerOptions { IncludeFields = true }) ?? throw new InvalidDataException("Missing release manifest.");
        var map = File.ReadAllBytes(Path.Combine(root, manifest.MapFile));
        var rules = File.ReadAllBytes(Path.Combine(root, manifest.RulesFile));
        if (!BattleConfigCodec.TryLoad(manifest.Key, map, rules, manifest.Digests, out var config, out var error))
            throw new InvalidDataException($"Battle configuration error: {error}");
        return config;
    }
}
