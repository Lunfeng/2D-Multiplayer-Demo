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
        //[SerializeField] private string endpoint = "127.0.0.1:8081"; 
        [SerializeField] private Text feedback;
        private GameManager _game;

        private void Start()
        {
            _game = GameManager.Instance;
            //_game.SetEndpoint(endpoint);

            _game.pageManager.PageChanged += RenderPage;
            _game.pageManager.FeedbackChanged += RenderFeedback;
            RenderPage(_game.pageManager.Page);
            RenderFeedback(_game.pageManager.Feedback);
        }

        private void OnDisable()
        {
            if (_game == null)
                return;

            _game.pageManager.PageChanged -= RenderPage;
            _game.pageManager.FeedbackChanged -= RenderFeedback;
        }

        private void RenderFeedback(string message) => feedback.text = message;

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
