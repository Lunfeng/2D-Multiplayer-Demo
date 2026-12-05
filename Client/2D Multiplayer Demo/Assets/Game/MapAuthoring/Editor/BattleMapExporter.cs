using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Game.Battle.Core;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Game.MapAuthoring
{
    public static class BattleMapExporter
    {
        private const string MapPath = "Assets/Game/Scenes/DemoArena.unity";
        private const string RulesPath = "Assets/Game/MapAuthoring/DemoRules.asset";
        private const string Output = "Assets/Game/Config/Resources/BattleConfig";

        [MenuItem("Multiplayer Demo/Export Battle Configuration")]
        public static void Export()
        {
            var scene = SceneManager.GetSceneByPath(MapPath);
            bool opened = !scene.isLoaded;
            if (opened)
                scene = EditorSceneManager.OpenScene(MapPath, OpenSceneMode.Additive);
            try
            {
                Export(scene, AssetDatabase.LoadAssetAtPath<BattleRulesAsset>(RulesPath), 1, 1);
            }
            finally
            {
                if (opened)
                    EditorSceneManager.CloseScene(scene, true);
            }
        }

        private static void Export(Scene scene, BattleRulesAsset rules, uint mapId, uint mapVersion)
        {
            if (rules == null)
                throw new InvalidOperationException($"Missing rules asset: {RulesPath}");

            var spawns = new FixVec2[6];
            int seats = 0;
            var points = new List<PickupPoint>();
            FixVec2? minimum = null;
            FixVec2? maximum = null;
            foreach (var root in scene.GetRootGameObjects())
            foreach (var marker in root.GetComponentsInChildren<BattleMapMarker>(true))
            {
                var position = marker.transform.position;
                var quantized = new FixVec2(Quantize(position.x), Quantize(position.y));
                switch (marker.Kind)
                {
                    case BattleMapMarker.MarkerKind.BoundsMin:
                        if (minimum.HasValue) throw new InvalidDataException("Duplicate minimum bounds marker.");
                        minimum = quantized;
                        break;
                    case BattleMapMarker.MarkerKind.BoundsMax:
                        if (maximum.HasValue) throw new InvalidDataException("Duplicate maximum bounds marker.");
                        maximum = quantized;
                        break;
                    case BattleMapMarker.MarkerKind.Spawn:
                        if (marker.Seat < 0 || marker.Seat >= 6 || (seats & (1 << marker.Seat)) != 0)
                            throw new InvalidDataException($"Duplicate or invalid spawn seat {marker.Seat}.");
                        spawns[marker.Seat] = quantized;
                        seats |= 1 << marker.Seat;
                        break;
                    case BattleMapMarker.MarkerKind.Pickup:
                        points.Add(new PickupPoint(marker.PointId, quantized));
                        break;
                    default:
                        throw new InvalidDataException($"Unknown marker {marker.name}.");
                }
            }

            if (!minimum.HasValue || !maximum.HasValue || seats != 0x3f)
                throw new InvalidDataException("Both bounds markers and all six spawn seats are required.");
            var manifest = new BattleReleaseManifest
            {
                SimulationVersion = BattleConfigCodec.SimulationVersion, MapId = mapId,
                MapVersion = mapVersion, RulesVersion = rules.Version, SceneKey = scene.name,
                MapFile = $"map-{mapId}-{mapVersion}.bytes", RulesFile = $"rules-{rules.Version}.bytes"
            };
            var map = BattleConfigCodec.EncodeMap(manifest.Key, minimum.Value, maximum.Value, spawns, points);
            var ruleBytes = BattleConfigCodec.EncodeRules(rules.Version, Parse(rules.MoveSpeed), Parse(rules.BulletSpeed),
                Parse(rules.BulletRange), Parse(rules.FootRadius), Parse(rules.BulletRadius), Parse(rules.PickupRadius));
            manifest.MapSha256 = BattleReleaseManifest.Hex(BattleConfigCodec.Sha256(map));
            manifest.RulesSha256 = BattleReleaseManifest.Hex(BattleConfigCodec.Sha256(ruleBytes));
            if (!BattleConfigCodec.TryLoad(manifest.Key, map, ruleBytes, manifest.Digests, out _, out var error))
                throw new InvalidDataException($"Invalid battle configuration: {error}");

            Directory.CreateDirectory(Output);
            string releasePath = Path.Combine(Output, "release.json");
            if (File.Exists(releasePath))
            {
                var previous = JsonUtility.FromJson<BattleReleaseManifest>(File.ReadAllText(releasePath));
                if ((previous.MapId == mapId && previous.MapVersion == mapVersion &&
                    previous.MapSha256 != manifest.MapSha256) ||
                    (previous.RulesVersion == rules.Version && previous.RulesSha256 != manifest.RulesSha256))
                    throw new InvalidDataException("Increment the changed version before exporting.");
            }
            File.WriteAllBytes(Path.Combine(Output, manifest.MapFile), map);
            File.WriteAllBytes(Path.Combine(Output, manifest.RulesFile), ruleBytes);
            File.WriteAllText(releasePath, JsonUtility.ToJson(manifest, true));
            AssetDatabase.Refresh();
            Debug.Log(manifest);
        }

        [MenuItem("Multiplayer Demo/Create Initial Arena")]
        public static void CreateInitialArena()
        {
            if (File.Exists(MapPath) || File.Exists(RulesPath))
                throw new InvalidOperationException("Initial arena or rules already exist.");
            Directory.CreateDirectory(Path.GetDirectoryName(MapPath));
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            try
            {
                Marker(scene, "Minimum", -16, -16, BattleMapMarker.MarkerKind.BoundsMin);
                Marker(scene, "Maximum", 16, 16, BattleMapMarker.MarkerKind.BoundsMax);
                for (int seat = 0; seat < 6; seat++)
                {
                    var spawn = Marker(scene, $"Spawn {seat}", (seat % 3) * 2, seat < 3 ? 4 : -4,
                        BattleMapMarker.MarkerKind.Spawn);
                    spawn.Seat = seat;
                }
                Marker(scene, "Pickup 10", 0, 0, BattleMapMarker.MarkerKind.Pickup).PointId = 10;
                if (!EditorSceneManager.SaveScene(scene, MapPath))
                    throw new IOException($"Could not save {MapPath}.");
                var rules = ScriptableObject.CreateInstance<BattleRulesAsset>();
                AssetDatabase.CreateAsset(rules, RulesPath);
                Export(scene, rules, 1, 1);
            }
            finally
            {
                EditorSceneManager.CloseScene(scene, true);
            }
        }

        private static BattleMapMarker Marker(Scene scene, string name, float x, float y, BattleMapMarker.MarkerKind kind)
        {
            var marker = new GameObject(name).AddComponent<BattleMapMarker>();
            SceneManager.MoveGameObjectToScene(marker.gameObject, scene);
            marker.transform.position = new Vector3(x, y, 0);
            marker.Kind = kind;
            return marker;
        }

        private static decimal Parse(string text)
            => decimal.Parse(text, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);

        private static long Quantize(float coordinate)
        {
            if (float.IsNaN(coordinate) || float.IsInfinity(coordinate))
                throw new InvalidDataException("A marker coordinate must be finite.");
            return checked((long)((double)coordinate * FixedMath.One));
        }
    }
}
