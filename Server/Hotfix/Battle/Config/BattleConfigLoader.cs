using System.Text.Json;
using System.Text.Json.Serialization;
using Game.Battle.Core;

namespace Game.Server.Hotfix.Battle.Config;

/// <summary>从发布文件加载权威战斗配置。</summary>
public static class BattleConfigLoader
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        IncludeFields = true,
        RespectRequiredConstructorParameters = true,
        Converters = { new FixedVectorConverter() }
    };

    /// <summary>读取发布目录的 JSON，将地图坐标和规则转换为权威战斗配置。</summary>
    public static BattleConfig Load()
    {
        string path = Path.Combine(AppContext.BaseDirectory, "BattleConfig", "BattleConfig.json");
        var release = JsonSerializer.Deserialize<Release>(File.ReadAllText(path), JsonOptions);
        if (release?.Map == null)
            throw new InvalidDataException($"Missing map in {path}.");

        var map = release.Map;
        if (map.PickupPoints == null || map.PickupPoints.Any(point => point == null))
            throw new InvalidDataException($"Invalid pickup points in {path}.");

        return new BattleConfig(release.SceneKey, map.BoundsMin, map.BoundsMax, map.SpawnBySeat,
            map.PickupPoints.Select(point => new PickupPoint(point.Id, point.Position)).ToArray(), release.Rules);
    }

    private sealed class Release
    {
        public required string SceneKey { get; init; }
        public required MapConfig Map { get; init; }
        public required BattleRules Rules { get; init; }
    }

    private sealed class MapConfig
    {
        public required FixVec2 BoundsMin { get; init; }
        public required FixVec2 BoundsMax { get; init; }
        public required FixVec2[] SpawnBySeat { get; init; }
        public required MapPickupPoint[] PickupPoints { get; init; }
    }

    private sealed class MapPickupPoint
    {
        public required uint Id { get; init; }
        public required FixVec2 Position { get; init; }
    }

    private sealed class FixedVectorConverter : JsonConverter<FixVec2>
    {
        /// <summary>从 JSON 的原始整数分量恢复定点向量。</summary>
        public override FixVec2 Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            var vector = JsonSerializer.Deserialize<Vector>(ref reader, options);
            return new FixVec2(vector.XRaw, vector.YRaw);
        }

        /// <summary>把定点向量写成包含原始整数分量的 JSON 对象。</summary>
        public override void Write(Utf8JsonWriter writer, FixVec2 value, JsonSerializerOptions options)
            => JsonSerializer.Serialize(writer, new Vector { XRaw = value.XRaw, YRaw = value.YRaw }, options);

        private struct Vector
        {
            public required long XRaw { get; init; }
            public required long YRaw { get; init; }
        }
    }
}
