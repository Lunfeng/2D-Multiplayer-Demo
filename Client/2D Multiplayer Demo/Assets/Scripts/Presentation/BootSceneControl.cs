using UnityEngine;
using UnityEngine.UI;

namespace Game.Client
{
    public sealed class BootSceneControl : MonoBehaviour
    {
        [SerializeField] private GameObject background;
        [SerializeField] private LoginPageControl loginView;
        [SerializeField] private LobbyPageControl lobbyView;
        [SerializeField] private RoomPageControl roomView;
        [SerializeField] private SettlementPageControl settlementView;
        [SerializeField] private Text feedback;
        private GameManager _game;

        /// <summary>在场景启动时订阅页面与反馈状态，并渲染当前值。</summary>
        private void Start()
        {
            _game = GameManager.Instance;
            //_game.SetEndpoint(endpoint);

            _game.pageManager.PageChanged += RenderPage;
            _game.pageManager.FeedbackChanged += RenderFeedback;
            RenderPage(_game.pageManager.Page);
            RenderFeedback(_game.pageManager.Feedback);
        }

        /// <summary>场景组件禁用时解除页面和反馈订阅。</summary>
        private void OnDisable()
        {
            if (_game == null)
                return;

            _game.pageManager.PageChanged -= RenderPage;
            _game.pageManager.FeedbackChanged -= RenderFeedback;
        }

        /// <summary>将最新反馈文本写入场景提示控件。</summary>
        private void RenderFeedback(string message) => feedback.text = message;

        /// <summary>按当前页面切换背景和对应的页面视图。</summary>
        private void RenderPage(ClientPage page)
        {
            background.SetActive(page != ClientPage.Battle);
            loginView.gameObject.SetActive(page == ClientPage.Login);
            lobbyView.gameObject.SetActive(page == ClientPage.Lobby);
            roomView.gameObject.SetActive(page == ClientPage.Room || page == ClientPage.LoadingBattle);
            settlementView.gameObject.SetActive(page == ClientPage.Settlement);
        }
    }
}
