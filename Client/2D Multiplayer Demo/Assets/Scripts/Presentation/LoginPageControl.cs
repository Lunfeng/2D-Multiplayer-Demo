using UnityEngine;
using UnityEngine.UI;

namespace Game.Client
{
    /// <summary>登录页持有账号输入和退出按钮，只向登录流程提交输入值。</summary>
    public sealed class LoginPageControl : MonoBehaviour
    {
        [SerializeField] private InputField accountInput;
        [SerializeField] private Button login, quit;
        [SerializeField] private Text loginLabel;

        /// <summary>显示时监听登录按钮、回车和退出按钮。</summary>
        private GameManager Game { get; set; }

        /// <summary>在登录页启动时绑定按钮与输入框，并订阅忙碌状态。</summary>
        private void Start()
        {
            login.onClick.AddListener(RaiseLogin);
            accountInput.onEndEdit.AddListener(SubmitOnReturn);
            quit.onClick.AddListener(Application.Quit);
            Game = GameManager.Instance;
            Game.pageManager.BusyChanged += Render; 
            Render(Game.pageManager.Busy);
        }

        /// <summary>离开登录页时解绑所有输入，重复切页只会执行一次登录。</summary>
        private void OnDisable()
        {
            login.onClick.RemoveListener(RaiseLogin);
            accountInput.onEndEdit.RemoveListener(SubmitOnReturn);
            quit.onClick.RemoveListener(Application.Quit);
            if (Game != null)
            {
                Game.pageManager.BusyChanged -= Render;
            }
        }

        /// <summary>按钮点击时提交当前账号。</summary>
        private void RaiseLogin() => Submit(accountInput.text);

        /// <summary>仅响应回车提交，点击其他控件导致的失焦继续由对应按钮处理。</summary>
        private void SubmitOnReturn(string account)
        {
            if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter))
                Submit(account);
        }

        /// <summary>等待中禁用登录按钮。</summary>
        public void Render(bool busy)
        {
            login.interactable = !busy;
            if (loginLabel != null)
                loginLabel.color = CompetitionTheme.PrimaryLabelColor(!busy);
        }

        /// <summary>连接 Gate 并按登录投影进入大厅、原房间或待结算。</summary>
        private void Submit(string account)
        {
            string name = account.Trim();
            if (name.Length == 0)
            {
                Game.SetFeedback("请输入账号。");
                return;
            }
            _ = Game.LoginAsync(name);
        }
    }
}
