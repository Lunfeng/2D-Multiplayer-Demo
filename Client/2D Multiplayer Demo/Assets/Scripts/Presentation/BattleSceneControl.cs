using System;
using Fantasy.Helper;
using Game.Network;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace Game.Client
{
    /// <summary>持有战斗地图的相机、表现节点和 HUD，每个地图实例有独立的绘制状态。</summary>
    public sealed class BattleSceneControl : MonoBehaviour
    {
        [SerializeField] private Transform actorRoot;
        [SerializeField] private Text blueScore, redScore, time, status, held, pickupKey, syncStatus;
        [SerializeField] private Image healthFill;
        [SerializeField] private Button leave;
        [SerializeField] private AudioSource fireAudio;

        private BattleState state;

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

        /// <summary>显示地图时监听战斗退出按钮。</summary>
        private void OnEnable()
        {
            leave.onClick.AddListener(RaiseLeave);
            GameManager.Instance.BindBattle(Render, ShowSyncStalled);
            GameManager.Instance.pageManager.FeedbackChanged += SetSyncStatus;
        }

        /// <summary>地图清理时解除该实例的按钮监听。</summary>
        private void OnDisable()
        {
            leave.onClick.RemoveListener(RaiseLeave);
            GameManager.Instance.UnbindBattle(Render, ShowSyncStalled);
            GameManager.Instance.pageManager.FeedbackChanged -= SetSyncStatus;
        }

        /// <summary>点击事件交给本局战斗流程。</summary>
        private void RaiseLeave() => GameManager.Instance.LeaveRoomAsync();

        /// <summary>在战斗帧同步停滞时显示等待提示。</summary>
        private void ShowSyncStalled() => SetSyncStatus("正在等待对局数据…");

        /// <summary>在已有战斗快照时刷新 HUD 倒计时。</summary>
        private void LateUpdate()
        {
            if(state != null)
                RenderClock(state);
        }
        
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
        private void Render(BattleState state, byte seat, BattleEvent[] events)
        {
            //_world.Render(state, seat);
            RenderHud(state, seat);
            RenderClock(state);
            foreach (var item in events)
                if (item.Kind == BattleEventKind.BulletFired)
                    fireAudio.PlayOneShot(fireAudio.clip);
        }

        /// <summary>根据战斗阶段和服务器时钟显示准备或对局剩余时间。</summary>
        internal void RenderClock(BattleState state)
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

        /// <summary>刷新本地座位的生命、复活和道具显示，以及双方得分。</summary>
        private void RenderHud(BattleState state, byte seat)
        {
            var player = state.Players[seat];
            blueScore.text = state.UpperScore.ToString();
            redScore.text = state.LowerScore.ToString();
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

    }
}
