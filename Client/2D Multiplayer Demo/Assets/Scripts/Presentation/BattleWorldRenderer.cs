using System.Collections.Generic;
using Game.Network;
using UnityEngine;

namespace Game.Client
{
    /// <summary>按权威投影更新当前地图中的角色、子弹和道具。</summary>
    internal sealed class BattleWorldRenderer
    {
        private readonly Transform _actorRoot;
        private readonly SpriteRenderer _characterPrefab, _bulletPrefab, _pickupPrefab;
        private readonly SpriteRenderer[] _players = new SpriteRenderer[6];
        private readonly Dictionary<uint, SpriteRenderer> _bullets = new();
        private readonly Dictionary<uint, SpriteRenderer> _pickups = new();
        private readonly HashSet<uint> _present = new();
        private readonly List<uint> _removed = new();

        internal BattleWorldRenderer(Transform actorRoot, SpriteRenderer characterPrefab,
            SpriteRenderer bulletPrefab, SpriteRenderer pickupPrefab)
        {
            (_actorRoot, _characterPrefab, _bulletPrefab, _pickupPrefab) =
                (actorRoot, characterPrefab, bulletPrefab, pickupPrefab);
        }

        internal void Render(BattleSyncState state, byte seat)
        {
            RenderPlayers(state, seat);
            RenderBullets(state);
            RenderPickups(state);
        }

        private void RenderPlayers(BattleSyncState state, byte seat)
        {
            for (int index = 0; index < state.Players.Length; index++)
            {
                var player = state.Players[index];
                bool visible = (state.RosterMask & (1 << index)) != 0 &&
                    (state.RetiredMask & (1 << index)) == 0 && player.Health > 0;
                if (!visible && _players[index] == null)
                    continue;
                var instance = _players[index] ??= CreatePlayerSprite(index, index == seat);
                instance.gameObject.SetActive(visible);
                if (visible)
                    instance.transform.position = At(player.Position);
            }
        }

        /// <summary>创建对应队色的角色，并为本机角色添加随角色移动的白色轮廓。</summary>
        private SpriteRenderer CreatePlayerSprite(int seat, bool local)
        {
            var instance = Object.Instantiate(_characterPrefab, _actorRoot);
            instance.color = CompetitionTheme.TeamColor(RoomSeat.TeamFor(seat));
            if (local)
            {
                var outline = new GameObject("Local Player Outline").AddComponent<SpriteRenderer>();
                outline.transform.SetParent(instance.transform, false);
                outline.transform.localScale = new Vector3(1.16f, 1.1f, 1);
                outline.sprite = instance.sprite;
                outline.sharedMaterial = instance.sharedMaterial;
                outline.sortingLayerID = instance.sortingLayerID;
                outline.sortingOrder = instance.sortingOrder - 1;
                outline.color = CompetitionTheme.Text;
            }
            return instance;
        }

        private void RenderBullets(BattleSyncState state)
        {
            _present.Clear();
            foreach (var bullet in state.Bullets)
            {
                _present.Add(bullet.Id);
                if (!_bullets.TryGetValue(bullet.Id, out var view))
                    _bullets.Add(bullet.Id, view = Object.Instantiate(_bulletPrefab, _actorRoot));
                view.transform.position = At(bullet.Position);
            }
            RemoveMissing(_bullets);
        }

        private void RenderPickups(BattleSyncState state)
        {
            _present.Clear();
            foreach (var pickup in state.Pickups)
            {
                _present.Add(pickup.Id);
                if (!_pickups.TryGetValue(pickup.Id, out var view))
                    _pickups.Add(pickup.Id, view = Object.Instantiate(_pickupPrefab, _actorRoot));
                view.color = pickup.Kind == PickupKind.Health ? Color.green : Color.yellow;
                view.transform.position = At(pickup.Position);
            }
            RemoveMissing(_pickups);
        }

        /// <summary>把同步状态中的定点坐标换算成 Unity 世界坐标。</summary>
        private static Vector3 At(FixVec2 point)
            => new Vector3((float)((double)point.XRaw / FixVec2.One), (float)((double)point.YRaw / FixVec2.One), 0);

        /// <summary>销毁投影中已消失的表现对象，并清除对应字典条目。</summary>
        private void RemoveMissing(Dictionary<uint, SpriteRenderer> views)
        {
            _removed.Clear();
            foreach (var entry in views)
                if (!_present.Contains(entry.Key))
                {
                    Object.Destroy(entry.Value.gameObject);
                    _removed.Add(entry.Key);
                }
            foreach (var id in _removed)
                views.Remove(id);
        }
    }
}
