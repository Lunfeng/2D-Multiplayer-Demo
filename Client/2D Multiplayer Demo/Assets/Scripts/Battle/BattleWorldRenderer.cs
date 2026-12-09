using System.Collections.Generic;
using Game.Network;
using UnityEngine;

namespace Game.Client
{
    /// <summary>按权威投影更新当前地图中的角色、子弹和道具。</summary>
    internal sealed class BattleWorldRenderer : MonoBehaviour
    {
        private readonly Transform _actorRoot;
        [SerializeField] private BattlePlayer _characterPrefab;
        [SerializeField] private Bullet _bulletPrefab;
        [SerializeField] private Pickup _pickupPrefab;
        private readonly BattlePlayer[] _players = new BattlePlayer[6];
        private readonly Dictionary<uint, Bullet> _bullets = new();
        private readonly Dictionary<uint, Pickup> _pickups = new();
        private readonly HashSet<uint> _present = new();
        private readonly List<uint> _removed = new();

        /// <summary>启用渲染组件时订阅战斗帧。</summary>
        public void OnEnable()
        {
            GameManager.Instance.BindBattle(Render);
        }

        /// <summary>按当前权威帧刷新角色、子弹和道具表现。</summary>
        internal void Render(BattleState state, byte seat, BattleEvent[] events)
        {
            RenderPlayers(state, seat);
            RenderBullets(state);
            RenderPickups(state);
        }

        /// <summary>按座位同步角色位置与存活显示，并按需创建角色实例。</summary>
        private void RenderPlayers(BattleState state, byte seat)
        {
            for (int index = 0; index < state.Players.Length; index++)
            {
                var player = state.Players[index];
                bool visible = (state.RosterMask & (1 << index)) != 0 &&
                    (state.RetiredMask & (1 << index)) == 0 && player.Health > 0;
                var instance = _players[index];
                if (instance == null)
                {
                    if (!visible)
                        continue;

                    instance = Object.Instantiate(_characterPrefab, _actorRoot);
                    instance.Configure(CompetitionTheme.TeamColor(RoomData.TeamForSeat(index)), index == seat);
                    _players[index] = instance;
                }

                if (visible)
                    instance.transform.position = At(player.Position);
                instance.gameObject.SetActive(visible);
            }
        }

        /// <summary>按服务端编号创建或移动子弹实例，回收已经消失的子弹。</summary>
        private void RenderBullets(BattleState state)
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

        /// <summary>按服务端编号同步道具的位置和种类，回收已经消失的道具。</summary>
        private void RenderPickups(BattleState state)
        {
            _present.Clear();
            foreach (var pickup in state.Pickups)
            {
                _present.Add(pickup.Id);
                if (!_pickups.TryGetValue(pickup.Id, out var view))
                    _pickups.Add(pickup.Id, view = Object.Instantiate(_pickupPrefab, _actorRoot));
                view.SetKind(pickup.Kind);
                view.transform.position = At(pickup.Position);
            }
            RemoveMissing(_pickups);
        }

        /// <summary>把同步状态中的定点坐标换算成 Unity 世界坐标。</summary>
        private static Vector3 At(FixVec2 point)
            => new Vector3((float)((double)point.XRaw / FixVec2.One), (float)((double)point.YRaw / FixVec2.One), 0);

        /// <summary>销毁投影中已消失的表现对象，并清除对应字典条目。</summary>
        private void RemoveMissing<TView>(Dictionary<uint, TView> views) where TView : Component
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
