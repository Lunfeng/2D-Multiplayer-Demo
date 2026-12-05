using System.Text.Json;
using Game.Battle.Core;

namespace Game.Server;

public static class BattleRelease
{
    // 构建时把 Unity 导出的 BattleConfig/release.json 和两个 .bytes 文件复制到服务端目录。
    // 清单指定地图和规则文件、配置版本及 SHA-256。加载时核对版本和文件内容，防止混用不同批次的产物。
    // 开局用加载后的 BattleConfig 初始化权威模拟，并把配置键写进战斗快照供客户端核对。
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

    public static void PrintInfo()
    {
        Load(out var manifest);
        Console.WriteLine(manifest);
    }
}
