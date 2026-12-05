using System;
using System.Globalization;
using System.IO;

namespace Game.Battle.Core
{
    [Serializable]
    public sealed class BattleReleaseManifest
    {
        public uint SimulationVersion;
        public uint MapId;
        public uint MapVersion;
        public uint RulesVersion;
        public string MapFile;
        public string RulesFile;
        public string MapSha256;
        public string RulesSha256;
        public string SceneKey;

        public BattleConfigKey Key => new BattleConfigKey(SimulationVersion, MapId, MapVersion, RulesVersion);

        public BattleConfigDigests Digests => new BattleConfigDigests(ReadDigest(MapSha256), ReadDigest(RulesSha256));

        public static string Hex(byte[] bytes) => BitConverter.ToString(bytes).Replace("-", "").ToLowerInvariant();

        public override string ToString()
            => $"Config=({SimulationVersion},{MapId},{MapVersion},{RulesVersion}) " +
               $"MapSHA256={MapSha256} RulesSHA256={RulesSha256} StateSchemaVersion={BattleStateCodec.StateSchemaVersion}";

        private static byte[] ReadDigest(string hex)
        {
            if (hex == null || hex.Length != 64)
                throw new InvalidDataException("A release SHA-256 value must contain 64 hex digits.");
            var bytes = new byte[32];
            for (int index = 0; index < bytes.Length; index++)
                bytes[index] = byte.Parse(hex.Substring(index * 2, 2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);
            return bytes;
        }
    }
}
