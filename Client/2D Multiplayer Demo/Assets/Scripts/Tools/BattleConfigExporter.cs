using UnityEngine;

#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Game.Network;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityScenes = UnityEngine.SceneManagement.SceneManager;
#endif

namespace Game.Client
{
    [DisallowMultipleComponent]
    public sealed class BattleConfigExporter : MonoBehaviour
    {
        [SerializeField] private Transform spawns;
        [SerializeField] private Transform pickups;
        [SerializeField] private Transform boundsMin;
        [SerializeField] private Transform boundsMax;

        internal Transform Spawns => spawns;
        internal Transform Pickups => pickups;
        internal Transform BoundsMin => boundsMin;
        internal Transform BoundsMax => boundsMax;

#if UNITY_EDITOR
        private const string RelativeConfigPath = "../../../Server/Main/BattleConfig/BattleConfig.json";
        private const int SeatCount = 6;

        /// <summary>从编辑器菜单导出当前战斗场景的服务端配置。</summary>
        [MenuItem("Tools/ExportBattleConfig")]
        public static void ExportBattleConfig()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                return;

            try
            {
                FindActiveSceneExporter().ExportToServer();
            }
            catch (InvalidOperationException error)
            {
                Debug.LogError($"导出 BattleConfig 失败：{error.Message}");
            }
        }

        /// <summary>定位活动场景中唯一的战斗配置导出组件。</summary>
        private static BattleConfigExporter FindActiveSceneExporter()
        {
            var scene = UnityScenes.GetActiveScene();
            if (!scene.isLoaded)
                throw new InvalidOperationException("请先打开战斗场景。");

            var exporters = scene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<BattleConfigExporter>(true))
                .Take(2)
                .ToArray();
            if (exporters.Length != 1)
                throw new InvalidOperationException($"活动场景 {scene.name} 必须有且只有一个 BattleConfigExporter。");

            return exporters[0];
        }

        /// <summary>将场景标记转换为配置并写入仓库的服务端配置路径。</summary>
        internal void ExportToServer()
        {
            try
            {
                var configPath = Path.GetFullPath(Path.Combine(Application.dataPath, RelativeConfigPath));
                Export(this, configPath, configPath);
                Debug.Log($"已导出 BattleConfig 到 {configPath}", this);
            }
            catch (Exception error)
            {
                Debug.LogError($"导出 BattleConfig 失败：{error.Message}", this);
            }
        }

        /// <summary>读取现有配置，从场景提取标记数据并写出更新后的配置。</summary>
        internal static void Export(BattleConfigExporter exporter, string sourcePath, string outputPath)
        {
            var config = JObject.Parse(File.ReadAllText(sourcePath));
            if (!(config["Rules"] is JObject))
                throw new InvalidDataException("现有配置缺少 Rules。");

            var scene = exporter.gameObject.scene;
            if (string.IsNullOrEmpty(scene.path))
                throw new InvalidDataException("请先保存战斗场景。");

            foreach (var marker in new[] { exporter.Spawns, exporter.Pickups, exporter.BoundsMin, exporter.BoundsMax })
            {
                if (marker == null || marker.gameObject.scene != scene)
                    throw new InvalidDataException("请在组件上指定同一场景的 Spawns、Pickups、Minimum 和 Maximum。");
            }

            var min = ToFixed(exporter.BoundsMin.position);
            var max = ToFixed(exporter.BoundsMax.position);
            if (min.XRaw >= max.XRaw || min.YRaw >= max.YRaw)
                throw new InvalidDataException("Minimum 的 X/Y 必须分别小于 Maximum。");
            if (exporter.Spawns.childCount != SeatCount)
                throw new InvalidDataException("Spawns 必须包含 6 个直接子物件，名称为 Spawn 0 至 Spawn 5。");
            if (exporter.Pickups.childCount == 0)
                throw new InvalidDataException("Pickups 至少需要一个道具点。");

            var spawns = new JObject[SeatCount];
            foreach (Transform marker in exporter.Spawns)
            {
                uint seat = ReadId(marker, "Spawn ");
                if (seat >= SeatCount || spawns[seat] != null)
                    throw new InvalidDataException($"出生点座位无效或重复：{marker.name}。");
                spawns[seat] = WritePosition(ReadPoint(marker, min, max));
            }

            var pickups = new SortedDictionary<uint, JObject>();
            foreach (Transform marker in exporter.Pickups)
            {
                uint id = ReadId(marker, "Pickup ");
                if (id == 0 || pickups.ContainsKey(id))
                    throw new InvalidDataException($"道具点 ID 必须大于零且不能重复：{marker.name}。");
                pickups.Add(id, new JObject
                {
                    ["Id"] = id,
                    ["Position"] = WritePosition(ReadPoint(marker, min, max))
                });
            }

            config["SceneKey"] = scene.name;
            config["Map"] = new JObject
            {
                ["BoundsMin"] = WritePosition(min),
                ["BoundsMax"] = WritePosition(max),
                ["SpawnBySeat"] = new JArray(spawns),
                ["PickupPoints"] = new JArray(pickups.Values)
            };
            WriteConfig(outputPath, config.ToString(Formatting.Indented) + Environment.NewLine);
        }

        /// <summary>按指定前缀解析场景标记名称中的编号。</summary>
        private static uint ReadId(Transform marker, string prefix)
        {
            if (!marker.name.StartsWith(prefix, StringComparison.Ordinal) ||
                !uint.TryParse(marker.name.Substring(prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out uint id))
                throw new InvalidDataException($"物件 {marker.name} 应命名为 {prefix}<数字>。");
            return id;
        }

        /// <summary>读取场景标记的世界位置，并检查它是否位于战斗边界内。</summary>
        private static FixVec2 ReadPoint(Transform marker, FixVec2 min, FixVec2 max)
        {
            var point = ToFixed(marker.position);
            if (point.XRaw < min.XRaw || point.XRaw > max.XRaw || point.YRaw < min.YRaw || point.YRaw > max.YRaw)
                throw new InvalidDataException($"{marker.name} 超出战斗边界。");
            return point;
        }

        /// <summary>将 Unity 世界坐标转换为服务端使用的二维定点值。</summary>
        private static FixVec2 ToFixed(Vector3 point) => new FixVec2(
            checked((long)Math.Round((double)point.x * FixVec2.One, MidpointRounding.AwayFromZero)),
            checked((long)Math.Round((double)point.y * FixVec2.One, MidpointRounding.AwayFromZero)));

        /// <summary>把二维定点坐标编码为配置中的 JSON 对象。</summary>
        private static JObject WritePosition(FixVec2 point) => new JObject
        {
            ["XRaw"] = point.XRaw,
            ["YRaw"] = point.YRaw
        };

        /// <summary>将 JSON 内容写入目标配置路径。</summary>
        private static void WriteConfig(string path, string json)
        {
            var temporaryPath = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temporaryPath, json);
                if (File.Exists(path))
                    File.Replace(temporaryPath, path, null);
                else
                    File.Move(temporaryPath, path);
            }
            finally
            {
                File.Delete(temporaryPath);
            }
        }
#endif
    }
}
