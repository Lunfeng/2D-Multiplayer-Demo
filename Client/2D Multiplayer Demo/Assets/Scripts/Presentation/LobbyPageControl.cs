using UnityEngine;
using UnityEngine.UI;

namespace Game.Client
{
    /// <summary>显示大厅余额与房间号弹窗，并将大厅动作交给页面流程。</summary>
    public sealed class LobbyPageControl : MonoBehaviour
    {
        [SerializeField] private GameObject joinDialog;
        [SerializeField] private InputField roomNumberInput;
        [SerializeField] private Text balanceText;
        [SerializeField] private Button create, join, openJoin, closeJoin, back, quit;
        [SerializeField] private Text createLabel, joinLabel;
        private bool _joinDialogOpen;

        /// <summary>大厅显示时建立本页 uGUI 订阅。</summary>
        private GameManager Game { get; set; }

        /// <summary>大厅显示时绑定操作和状态监听，并刷新当前页面。</summary>
        private void OnEnable()
        {
            create.onClick.AddListener(RaiseCreate);
            join.onClick.AddListener(RaiseJoin);
            openJoin.onClick.AddListener(OpenJoinDialog);
            closeJoin.onClick.AddListener(CloseJoinDialog);
            back.onClick.AddListener(RaiseBack);
            quit.onClick.AddListener(Application.Quit);
            Game = GameManager.Instance;
            Game.pageManager.BalanceChanged += RenderBalance;
            Game.pageManager.BusyChanged += UpdateButtons;
            Render(Game.pageManager.Balance, Game.pageManager.Busy);
        }

        /// <summary>离开大厅时清理监听和弹窗，下次进入从大厅首页开始。</summary>
        private void OnDisable()
        {
            create.onClick.RemoveListener(RaiseCreate);
            join.onClick.RemoveListener(RaiseJoin);
            openJoin.onClick.RemoveListener(OpenJoinDialog);
            closeJoin.onClick.RemoveListener(CloseJoinDialog);
            back.onClick.RemoveListener(RaiseBack);
            quit.onClick.RemoveListener(Application.Quit);
            _joinDialogOpen = false;
            joinDialog.SetActive(false);
            if (Game != null)
            {
                Game.pageManager.BalanceChanged -= RenderBalance;
                Game.pageManager.BusyChanged -= UpdateButtons;
            }
        }

        /// <summary>提交建房意图。</summary>
        private void RaiseCreate() => _ = Game.CreateRoomAsync();

        /// <summary>提交文本框中的房间号，业务校验由大厅流程负责。</summary>
        private void RaiseJoin() => JoinRoom(roomNumberInput.text);

        /// <summary>提交返回登录页的意图。</summary>
        private void RaiseBack() => Game.Reset("");

        /// <summary>清空旧号码并聚焦房间号输入。</summary>
        private void OpenJoinDialog()
        {
            _joinDialogOpen = true;
            roomNumberInput.text = "";
            joinDialog.SetActive(true);
            roomNumberInput.ActivateInputField();
            UpdateButtons(false);
        }

        /// <summary>关闭号码弹窗并恢复大厅按钮。</summary>
        private void CloseJoinDialog()
        {
            _joinDialogOpen = false;
            joinDialog.SetActive(false);
            UpdateButtons(false);
        }

        /// <summary>按弹窗及请求状态绘制大厅按钮。</summary>
        private void UpdateButtons(bool busy)
        {
            create.interactable = openJoin.interactable = back.interactable = !busy && !_joinDialogOpen;
            join.interactable = closeJoin.interactable = !busy;
            if (createLabel != null)
                createLabel.color = CompetitionTheme.PrimaryLabelColor(create.interactable);
            if (joinLabel != null)
                joinLabel.color = CompetitionTheme.PrimaryLabelColor(join.interactable);
        }

        /// <summary>显示服务器余额和本次请求是否仍在等待。</summary>
        public void Render(long balance, bool busy)
        {
            RenderBalance(balance);
            UpdateButtons(busy);
        }

        /// <summary>将最新余额更新到大厅文本。</summary>
        private void RenderBalance(long balance) => balanceText.text = $"金币  {balance}";

        /// <summary>读取输入的房间号，校验后发起入房。</summary>
        private void JoinRoom(string roomNumber)
        {
            if (!int.TryParse(roomNumber, out int number) || number <= 0)
            {
                Game.SetFeedback("请输入有效房间号。");
                return;
            }
            _ = Game.JoinRoomAsync(number);
        }
    }
}
