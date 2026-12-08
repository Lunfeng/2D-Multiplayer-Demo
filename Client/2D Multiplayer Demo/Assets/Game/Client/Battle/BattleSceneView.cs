using System;
using System.Collections.Generic;
using Fantasy.Helper;
using Game.Battle.Core;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace Game.Client
{
    /// <summary>持有战斗地图的相机、表现节点和 HUD，每个地图实例有独立的绘制状态。</summary>
    public sealed class BattleSceneView : MonoBehaviour
    {
        [SerializeField] private Camera mapCamera;
        [SerializeField] private Transform actorRoot;
        [SerializeField] private SpriteRenderer characterPrefab, bulletPrefab, pickupPrefab;
        [SerializeField] private Text score, redScore, time, status, held, pickupKey, syncStatus;
        [SerializeField] private Image healthFill;
        [SerializeField] private Button leave;
        [SerializeField] private AudioSource fireAudio;
        private readonly SpriteRenderer[] _players = new SpriteRenderer[6];
        private readonly Dictionary<uint, SpriteRenderer> _bullets = new();
        private readonly Dictionary<uint, SpriteRenderer> _pickups = new();
        private readonly HashSet<uint> _present = new();
        private readonly List<uint> _removed = new();
        public Camera Camera => mapCamera;

        /// <summary>建立本地图实例使用的短开火音效。</summary>
        private void Awake()
        {
            if (fireAudio == null)
                fireAudio = gameObject.AddComponent<AudioSource>();
            const int sampleRate = 22050;
            var samples = new float[sampleRate / 14];
            for (int index = 0; index < samples.Length; index++)
            {
                float age = index / (float)samples.Length;
                samples[index] = Mathf.Sin(index * (.11f - .07f * age)) * Mathf.Pow(1 - age, 3) * .22f;
            }
            fireAudio.clip = AudioClip.Create("Fire", samples.Length, 1, sampleRate, false);
            fireAudio.clip.SetData(samples, 0);
            fireAudio.playOnAwake = false;
        }

        /// <summary>销毁本地图创建的运行时音频资源。</summary>
        private void OnDestroy()
        {
            if (fireAudio != null)
                Destroy(fireAudio.clip);
        }
        private UnityAction _leaveAction;

        /// <summary>显示地图时监听战斗退出按钮。</summary>
        private void OnEnable() => leave.onClick.AddListener(RaiseLeave);

        /// <summary>地图清理时解除该实例的按钮监听。</summary>
        private void OnDisable() => leave.onClick.RemoveListener(RaiseLeave);

        /// <summary>点击事件交给本局战斗流程。</summary>
        private void RaiseLeave() => _leaveAction?.Invoke();

        /// <summary>绑定当前战斗生命周期的退房入口。</summary>
        public void BindLeave(UnityAction action) => _leaveAction = action;
        /// <summary>按退房等待状态设置战斗 HUD 的退出按钮。</summary>
        public void SetLeaveEnabled(bool enabled) => leave.interactable = enabled;
        /// <summary>在等待恢复或同步失败时显示状态消息。</summary>
        public void SetSyncStatus(string message)
        {
            if (message == null)
                return;
            if (syncStatus == null)
            {
                time.text = message;
                return;
            }
            syncStatus.text = message;
            syncStatus.transform.parent.gameObject.SetActive(true);
        }

        /// <summary>直接显示服务端结算后的状态，并播放该帧的表现事件。</summary>
        public void Render(BattleSyncState state, byte seat, IReadOnlyList<BattleEvent> events)
        {
            RenderPlayers(state, seat);
            RenderBullets(state);
            RenderPickups(state);
            RenderHud(state, seat);
            RenderClock(state);
            foreach (var item in events)
                if (item.Kind == BattleEventKind.BulletFired)
                    fireAudio.PlayOneShot(fireAudio.clip);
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
            var instance = Instantiate(characterPrefab, actorRoot);
            instance.color = CompetitionTheme.TeamColor(seat);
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
                    _bullets.Add(bullet.Id, view = Instantiate(bulletPrefab, actorRoot));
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
                    _pickups.Add(pickup.Id, view = Instantiate(pickupPrefab, actorRoot));
                view.color = pickup.Kind == PickupKind.Health ? Color.green : Color.yellow;
                view.transform.position = At(pickup.Position);
            }
            RemoveMissing(_pickups);
        }

        private void RenderClock(BattleSyncState state)
        {
            long endAt = state.Phase == BattlePhase.Prepare ? state.StartAtMs : state.EndAtMs;
            long seconds = (Math.Max(0, endAt - TimeHelper.ServerNow) + 999) / 1000;
            time.text = state.Phase switch
            {
                BattlePhase.Prepare => $"准备  {seconds}",
                BattlePhase.Finished => syncStatus == null ? "对局结束，等待结算" : "00:00",
                _ => $"{seconds / 60:00}:{seconds % 60:00}"
            };
        }

        private void RenderHud(BattleSyncState state, byte seat)
        {
            var player = state.Players[seat];
            if (redScore == null)
                score.text = $"蓝队  {state.UpperScore}     {state.LowerScore}  红队";
            else
            {
                score.text = state.UpperScore.ToString();
                redScore.text = state.LowerScore.ToString();
            }
            if (syncStatus != null && syncStatus.transform.parent.gameObject.activeSelf)
                syncStatus.transform.parent.gameObject.SetActive(false);
            if (state.Phase == BattlePhase.Finished && syncStatus != null)
                SetSyncStatus("对局结束，等待结算");

            int respawn = player.RespawnFrame - state.CompletedFrame;
            status.text = respawn > 0 ? $"复活  {(respawn + 29) / 30}s" : $"{player.Health} / {state.MaxHealth}";
            if (healthFill != null)
            {
                float fraction = state.MaxHealth > 0 ? Mathf.Clamp01((float)player.Health / state.MaxHealth) : 0;
                healthFill.rectTransform.anchorMax = new Vector2(fraction, 1);
                healthFill.color = player.Health <= 2 ? CompetitionTheme.Red : CompetitionTheme.Accent;
            }

            string pickup = player.HeldPickup == PickupKind.Health ? "生命道具" :
                player.HeldPickup == PickupKind.Score ? "积分道具" : null;
            if (pickupKey != null)
            {
                pickupKey.transform.parent.gameObject.SetActive(pickup != null);
                held.text = pickup ?? "空";
            }
            else
                held.text = pickup == null ? "道具槽  空" : $"道具槽  {pickup}  [E]";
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
                    Destroy(entry.Value.gameObject);
                    _removed.Add(entry.Key);
                }
            foreach (var id in _removed)
                views.Remove(id);
        }
    }
}
