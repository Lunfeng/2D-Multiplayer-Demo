using System.Collections.Generic;
using Game.Battle.Core;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace Game.Client
{
    public sealed class BattleSceneView : MonoBehaviour
    {
        [SerializeField] private Camera mapCamera;
        [SerializeField] private Transform actorRoot;
        [SerializeField] private SpriteRenderer characterPrefab, bulletPrefab, pickupPrefab;
        [SerializeField] private Text score, time, status, held;
        [SerializeField] private Button leave;
        [SerializeField] private AudioSource fireAudio;
        private readonly SpriteRenderer[] _players = new SpriteRenderer[6];
        private readonly Dictionary<uint, SpriteRenderer> _bullets = new();
        private readonly Dictionary<uint, SpriteRenderer> _pickups = new();
        private readonly Dictionary<int, SpriteRenderer> _previews = new();
        private readonly HashSet<(byte Seat, int Frame)> _heard = new();
        public Camera Camera => mapCamera;
        public int FireEffectsPlayed { get; private set; }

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

        private void PlayFire(BattleEvent item)
        {
            // 预测与确认可报告同一发开火，按座位和开火帧只播放一次音效。
            if (!_heard.Add((item.Seat, item.Frame)))
                return;
            FireEffectsPlayed++;
            fireAudio.PlayOneShot(fireAudio.clip);
        }

        private void OnDestroy()
        {
            if (fireAudio != null)
                Destroy(fireAudio.clip);
        }
        public void BindLeave(UnityAction action) => leave.onClick.AddListener(action);
        public void SetLeaveEnabled(bool enabled) => leave.interactable = enabled;
        public void SetSyncStatus(string message) { if (message != null) time.text = message; }

        public void Render(BattleFrameRunner runner, byte seat, IReadOnlyList<BattleEvent> events)
        {
            BattleState verified = runner.Verified;
            BattleState predicted = runner.Predicted;
            for (int index = 0; index < 6; index++)
            {
                var player = index == seat ? predicted.GetPlayer(index) : verified.GetPlayer(index);
                bool visible = (verified.RosterMask & (1 << index)) != 0 &&
                    (verified.RetiredMask & (1 << index)) == 0 && player.Health > 0;
                if (!visible && _players[index] == null)
                    continue;
                var instance = _players[index] ??= Instantiate(characterPrefab, actorRoot);
                instance.gameObject.SetActive(visible);
                if (!visible)
                    continue;
                Vector3 position = At(player.Position);
                if (index == seat && instance.transform.position != Vector3.zero)
                    position = Vector3.Lerp(instance.transform.position, position, .65f);
                instance.transform.position = position;
                instance.color = index < 3 ? new Color(.21f, .77f, 1) : new Color(1, .50f, .35f);
            }

            foreach (var battleEvent in events)
            {
                if (battleEvent.Kind != BattleEventKind.BulletFired)
                    continue;
                PlayFire(battleEvent);
                // 本地开火获得确认时，把预览对象转入正式弹体集合，沿用原有 SpriteRenderer。
                if (battleEvent.Seat == seat && _previews.Remove(battleEvent.Frame, out var preview))
                    _bullets[battleEvent.ObjectId] = preview;
            }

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

            // HUD 使用已核验的比分、生命和道具槽，本地移动可以单独使用预测状态。
            var local = verified.GetPlayer(seat);
            score.text = $"上队  {verified.UpperScore}     {verified.LowerScore}  下队";
            int remaining = verified.Phase == BattlePhase.Prepare ? verified.LastPrepareFrame - verified.CompletedFrame :
                verified.LastBattleFrame - verified.CompletedFrame;
            time.text = verified.Phase switch
            {
                BattlePhase.Prepare => $"准备  {(remaining + 29) / 30}",
                BattlePhase.Finished => "对局结束，等待结算",
                _ => $"{(remaining + 29) / 1800:00}:{(remaining + 29) / 30 % 60:00}"
            };
            status.text = local.RespawnFrame > 0
                ? $"复活  {(local.RespawnFrame - verified.CompletedFrame + 29) / 30}" : $"生命  {local.Health}";
            held.text = local.HeldPickup == PickupKind.Health ? "生命道具  [E]" :
                local.HeldPickup == PickupKind.Score ? "积分道具  [E]" : "道具槽  空";
        }

        private static Vector3 At(FixVec2 point)
            => new Vector3((float)((double)point.XRaw / FixedMath.One), (float)((double)point.YRaw / FixedMath.One), 0);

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
