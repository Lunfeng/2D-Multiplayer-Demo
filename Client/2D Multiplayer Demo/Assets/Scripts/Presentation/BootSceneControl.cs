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
        [SerializeField] private string endpoint = "127.0.0.1:8081";
        [SerializeField] private Text feedback;
        private GameManager _game;

        private void OnEnable()
        {
            _game = GameManager.GetOrCreate();
            _game.SetEndpoint(endpoint);

            _game.State.PageChanged += RenderPage;
            _game.State.FeedbackChanged += RenderFeedback;
            RenderPage();
            RenderFeedback();
        }

        private void OnDisable()
        {
            if (_game == null)
                return;

            _game.State.PageChanged -= RenderPage;
            _game.State.FeedbackChanged -= RenderFeedback;
        }

        private void RenderFeedback() => feedback.text = _game.State.Feedback;

        private void RenderPage()
        {
            var page = _game.State.Page;
            background.SetActive(page != ClientPage.Battle);
            loginView.gameObject.SetActive(page == ClientPage.Login);
            lobbyView.gameObject.SetActive(page == ClientPage.Lobby);
            roomView.gameObject.SetActive(page == ClientPage.Room || page == ClientPage.LoadingBattle);
            settlementView.gameObject.SetActive(page == ClientPage.Settlement);
        }
    }
}
