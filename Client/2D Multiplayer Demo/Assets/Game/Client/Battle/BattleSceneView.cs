using System.Collections.Generic;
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
        private readonly Dictionary<int, SpriteRenderer> _previews = new();
        private readonly HashSet<(byte Seat, int Frame)> _heard = new();
        public Camera Camera => mapCamera;
        public int FireEffectsPlayed { get; private set; }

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

        /// <summary>按座位与开火帧去重，预测和确认只播放一次。</summary>
        private void PlayFire(BattleEvent item)
        {
            // 预测与确认可报告同一发开火，按座位和开火帧只播放一次音效。
            if (!_heard.Add((item.Seat, item.Frame)))
                return;
            FireEffectsPlayed++;
            fireAudio.PlayOneShot(fireAudio.clip);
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

        /// <summary>按核验态、预测态和表现事件依次更新地图及 HUD。</summary>
        public void Render(BattleFrameRunner runner, byte seat, IReadOnlyList<BattleEvent> events)
        {
            BattleState verified = runner.Verified;
            BattleState predicted = runner.Predicted;
            RenderPlayers(verified, predicted, seat);
            PlayConfirmedFire(events, seat);
            RenderConfirmedBullets(verified);
            RenderPredictedBullets(runner, verified, predicted, seat);
            RenderPickups(verified);
            RenderHud(runner.GetHudState());
        }

        /// <summary>本地角色采用预测位置，远端和角色的参赛身份来自核验状态。</summary>
        private void RenderPlayers(BattleState verified, BattleState predicted, byte seat)
        {
            for (int index = 0; index < 6; index++)
            {
                var player = index == seat ? predicted.GetPlayer(index) : verified.GetPlayer(index);
                bool visible = (verified.RosterMask & (1 << index)) != 0 &&
                    (verified.RetiredMask & (1 << index)) == 0 && player.Health > 0;
                if (!visible && _players[index] == null)
                    continue;
                var instance = _players[index] ??= CreatePlayerSprite(index, index == seat);
                instance.gameObject.SetActive(visible);
                if (!visible)
                    continue;
                Vector3 position = At(player.Position);
                if (index == seat && instance.transform.position != Vector3.zero)
                    position = Vector3.Lerp(instance.transform.position, position, .65f);
                instance.transform.position = position;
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

        /// <summary>播放确认开火事件，并将可复用的本地预览弹交给确认弹体集合。</summary>
        private void PlayConfirmedFire(IReadOnlyList<BattleEvent> events, byte seat)
        {
            foreach (var battleEvent in events)
            {
                if (battleEvent.Kind != BattleEventKind.BulletFired)
                    continue;
                PlayFire(battleEvent);
                // 本地开火获得确认时，把预览对象转入正式弹体集合，沿用原有 SpriteRenderer。
                if (battleEvent.Seat == seat && _previews.Remove(battleEvent.Frame, out var preview))
                    _bullets[battleEvent.ObjectId] = preview;
            }
        }

        /// <summary>按核验态更新已确认弹体及其位置。</summary>
        private void RenderConfirmedBullets(BattleState verified)
        {
            var livingBullets = new HashSet<uint>();
            for (int index = 0; index < verified.BulletCount; index++)
            {
                var bullet = verified.GetBullet(index);
                livingBullets.Add(bullet.Id);
                if (!_bullets.TryGetValue(bullet.Id, out var view))
                    _bullets.Add(bullet.Id, view = Instantiate(bulletPrefab, actorRoot));
                view.transform.position = At(bullet.Position);
            }
            RemoveMissing(_bullets, livingBullets);
        }

        /// <summary>显示本地预测的开火，并清理预测纠正后消失的预览。</summary>
        private void RenderPredictedBullets(BattleFrameRunner runner, BattleState verified, BattleState predicted, byte seat)
        {
            foreach (var previewEvent in runner.FutureEvents)
                PlayFire(previewEvent);

            var previewFrames = new HashSet<int>();
            for (int index = 0; index < predicted.BulletCount; index++)
            {
                var bullet = predicted.GetBullet(index);
                if (bullet.ShooterSeat != seat || bullet.SpawnFrame <= verified.CompletedFrame)
                    continue;
                previewFrames.Add(bullet.SpawnFrame);
                if (!_previews.TryGetValue(bullet.SpawnFrame, out var view))
                    _previews.Add(bullet.SpawnFrame, view = Instantiate(bulletPrefab, actorRoot));
                view.transform.position = At(bullet.Position);
            }
            // 被预测回滚撤销或已不在场上的预览弹在这里清理。
            RemoveMissing(_previews, previewFrames);
        }

        /// <summary>按核验态绘制地图道具。</summary>
        private void RenderPickups(BattleState verified)
        {
            var livingPickups = new HashSet<uint>();
            for (int index = 0; index < verified.PickupCount; index++)
            {
                var pickup = verified.GetPickup(index);
                livingPickups.Add(pickup.Id);
                if (!_pickups.TryGetValue(pickup.Id, out var view))
                    _pickups.Add(pickup.Id, view = Instantiate(pickupPrefab, actorRoot));
                view.color = pickup.Kind == PickupKind.Health ? Color.green : Color.yellow;
                view.transform.position = At(pickup.Position);
            }
            RemoveMissing(_pickups, livingPickups);
        }

        /// <summary>只绘制帧执行器提供的权威 HUD 数值。</summary>
        private void RenderHud(in BattleHudState hud)
        {
            if (redScore == null)
                score.text = $"蓝队  {hud.UpperScore}     {hud.LowerScore}  红队";
            else
            {
                score.text = hud.UpperScore.ToString();
                redScore.text = hud.LowerScore.ToString();
            }
            if (syncStatus != null && syncStatus.transform.parent.gameObject.activeSelf)
                syncStatus.transform.parent.gameObject.SetActive(false);
            int remaining = hud.RemainingFrames;
            time.text = hud.Phase switch
            {
                BattlePhase.Prepare => $"准备  {(remaining + 29) / 30}",
                BattlePhase.Finished => "对局结束，等待结算",
                _ => $"{(remaining + 29) / 1800:00}:{(remaining + 29) / 30 % 60:00}"
            };
            if (hud.Phase == BattlePhase.Finished && syncStatus != null)
            {
                time.text = "00:00";
                SetSyncStatus("对局结束，等待结算");
            }
            status.text = hud.RespawnFrames > 0 ? $"复活  {(hud.RespawnFrames + 29) / 30}s" : $"{hud.Health} / {hud.MaxHealth}";
            if (healthFill != null)
            {
                float fraction = hud.MaxHealth > 0 ? Mathf.Clamp01((float)hud.Health / hud.MaxHealth) : 0;
                healthFill.rectTransform.anchorMax = new Vector2(fraction, 1);
                healthFill.color = hud.Health <= 2 ? CompetitionTheme.Red : CompetitionTheme.Accent;
            }

            string pickup = hud.HeldPickup == PickupKind.Health ? "生命道具" :
                hud.HeldPickup == PickupKind.Score ? "积分道具" : null;
            if (pickupKey != null)
            {
                pickupKey.transform.parent.gameObject.SetActive(pickup != null);
                held.text = pickup ?? "空";
            }
            else
                held.text = pickup == null ? "道具槽  空" : $"{pickup}  [E]";
        }

        /// <summary>把共享模拟的定点坐标换算成 Unity 世界坐标。</summary>
        private static Vector3 At(FixVec2 point)
            => new Vector3((float)((double)point.XRaw / FixedMath.One), (float)((double)point.YRaw / FixedMath.One), 0);

        /// <summary>销毁投影中已消失的表现对象，并清除对应字典条目。</summary>
        private static void RemoveMissing<T>(Dictionary<T, SpriteRenderer> views, HashSet<T> present)
        {
            var removed = new List<T>();
            foreach (var entry in views)
                if (!present.Contains(entry.Key))
                {
                    Destroy(entry.Value.gameObject);
                    removed.Add(entry.Key);
                }
            foreach (var id in removed)
                views.Remove(id);
        }
    }
}
