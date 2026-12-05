#if DEVELOPMENT_BUILD
using System;
using System.Collections;
using System.Globalization;
using System.IO;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Game.Client
{
    /// <summary>仅开发 Player 启用的双进程 UI 验收驱动。</summary>
    internal sealed class RoomUiAcceptance : MonoBehaviour
    {
        private string _folder, _role, _account;
        private AppFlowController _flow;
        private bool _battle, _verifySettlement;

        /// <summary>解析角色、证据目录和账号前缀，然后挂载验收驱动。</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Begin()
        {
            var arguments = Environment.GetCommandLineArgs();
            int flag = Array.IndexOf(arguments, "-demoRoomAcceptance");
            if (flag < 0 || flag + 3 >= arguments.Length)
                return;
            var flow = FindObjectOfType<AppFlowController>();
            var run = flow.gameObject.AddComponent<RoomUiAcceptance>();
            run._flow = flow;
            run._verifySettlement = Array.IndexOf(arguments, "-demoSettlementAcceptance") >= 0;
            run._battle = run._verifySettlement || Array.IndexOf(arguments, "-demoBattleAcceptance") >= 0;
            run._role = arguments[flag + 1];
            run._folder = arguments[flag + 2];
            run._account = arguments[flag + 3] + run._role;
            run.StartCoroutine(run.Execute());
        }

        /// <summary>使用实际按钮执行双端登录、房间操作，或进入开局验收。</summary>
        private IEnumerator Execute()
        {
            try
            {
                yield return new WaitForEndOfFrame();
                yield return Capture("01-login");
                if (_battle)
                {
                    if (!_verifySettlement)
                        _flow.Battle.DelayLoadUntil = .65;
                    _flow.QaSnapshotFirst = _role == "B";
                }
                Input("Account").text = _account;
                Click("LoginButton");
                yield return Await(() => _flow.Page == ClientPage.Lobby, "lobby");
                yield return Capture("02-lobby");
                if (_role == "A")
                {
                    Click("CreateRoom");
                    yield return Await(() => _flow.Page == ClientPage.Room, "created room");
                    Click("Seat0");
                    yield return Await(() => _flow.CurrentRoom.Find(_flow.PlayerId).Seat == 0, "seat 0");
                    File.WriteAllText(Path.Combine(_folder, "room-number.txt"), _flow.CurrentRoom.Number.ToString(CultureInfo.InvariantCulture));
                    yield return Await(() => _flow.CurrentRoom.Members.Length == 2 && _flow.CurrentRoom.Seats[3] != 0 &&
                        _flow.CurrentRoom.Find(_flow.CurrentRoom.Seats[3]).Ready, "guest ready");
                    if (_battle)
                    {
                        Click("RoomPrimary");
                        yield return _verifySettlement ? VerifySettlement() : BattleResult();
                        yield break;
                    }
                    yield return Capture("03-two-members");
                    yield return Await(() => File.Exists(Path.Combine(_folder, "guest-left.txt")) &&
                        _flow.CurrentRoom.Members.Length == 1, "guest left");
                    Click("LeaveRoom");
                    yield return Await(() => _flow.Page == ClientPage.Lobby, "host left");
                }
                else
                {
                    string roomNumber = Path.Combine(_folder, "room-number.txt");
                    yield return Await(() => File.Exists(roomNumber), "host room number");
                    Click("OpenJoin");
                    yield return Capture("03-join-dialog");
                    Click("CloseJoin");
                    if (GameObject.Find("RoomNumber") != null)
                        throw new InvalidOperationException("Join dialog did not close.");
                    Click("OpenJoin");
                    Input("RoomNumber").text = File.ReadAllText(roomNumber);
                    Click("JoinRoom");
                    yield return Await(() => _flow.Page == ClientPage.Room, "joined room");
                    if (FindButton("RoomPrimary").interactable)
                        throw new InvalidOperationException("Ready enabled before guest was seated.");
                    Click("Seat3");
                    yield return Await(() => _flow.CurrentRoom.Find(_flow.PlayerId).Seat == 3, "seat 3");
                    Click("RoomPrimary");
                    yield return Await(() => _flow.CurrentRoom.Find(_flow.PlayerId).Ready, "guest ready");
                    if (_battle)
                    {
                        yield return _verifySettlement ? VerifySettlement() : BattleResult();
                        yield break;
                    }
                    yield return Capture("04-ready");
                    yield return Await(() => File.Exists(Path.Combine(_folder, "A-03-two-members.png")), "host captured both members");
                    Click("LeaveRoom");
                    yield return Await(() => _flow.Page == ClientPage.Lobby, "guest left");
                    File.WriteAllText(Path.Combine(_folder, "guest-left.txt"), "guest returned to lobby");
                }

                yield return Capture("05-left-room");
                Click("Back");
                yield return Await(() => _flow.Page == ClientPage.Login, "back to login");
                Debug.Log($"ROOM UI {_role} PASS. Login, room operations and return confirmed for account {_account}.");
                File.WriteAllText(Path.Combine(_folder, _role + "-pass.txt"), "PASS");
                Click("QuitLogin");
            }
            finally
            {
                if (!File.Exists(Path.Combine(_folder, _role + "-pass.txt")))
                    Application.Quit(1);
            }
        }

        /// <summary>等待地图与核验帧，校验双方座位和对局后保存证据。</summary>
        private IEnumerator BattleResult()
        {
            yield return Await(() => _flow.Page == ClientPage.Battle, "battle scene");
            yield return Await(() => _flow.Battle.Runner.Verified.CompletedFrame >= 112, "confirmed battle frame 112");
            var battle = _flow.Battle;
            if (battle.Seat != (_role == "A" ? 0 : 3) || battle.Failed)
                throw new InvalidOperationException("Unexpected seat or sync failure.");
            yield return Capture("04-battle");
            File.WriteAllText(Path.Combine(_folder, _role + "-pass.txt"), $"match={battle.MatchId} seat={battle.Seat}");
            Debug.Log($"BATTLE UI {_role} PASS match={battle.MatchId} seat={battle.Seat} verified={battle.Runner.Verified.CompletedFrame}");
            Application.Quit(0);
        }

        /// <summary>在专项快时钟服务端上等待真实结算，并用关闭按钮回到原房与原座位。</summary>
        private IEnumerator VerifySettlement()
        {
            long room = _flow.CurrentRoom.Id;
            int seat = _flow.CurrentRoom.Find(_flow.PlayerId).Seat;
            yield return Await(() => _flow.Page == ClientPage.Settlement, "settlement", 65);
            yield return Capture("04-settlement");
            Click("CloseSettlement");
            yield return Await(() => _flow.Page == ClientPage.Room, "returned to original room");
            if (_flow.CurrentRoom.Id != room || _flow.CurrentRoom.Find(_flow.PlayerId)?.Seat != seat)
                throw new InvalidOperationException("Settlement returned to a different room or seat.");
            yield return Capture("05-settled-room");
            File.WriteAllText(Path.Combine(_folder, _role + "-pass.txt"), $"room={room} seat={seat}");
            Debug.Log($"SETTLEMENT UI {_role} PASS room={room} seat={seat}.");
            Application.Quit(0);
        }

        /// <summary>在有限时间内等待业务条件，失败时记录未完成的步骤及当前页。</summary>
        private IEnumerator Await(Func<bool> condition, string step, float timeoutSeconds = 20)
        {
            float deadline = Time.realtimeSinceStartup + timeoutSeconds;
            while (!condition() && Time.realtimeSinceStartup < deadline)
                yield return null;
            if (!condition())
            {
                Debug.LogError($"ROOM UI {_role} timed out at {step}. Page={_flow.Page}");
                File.WriteAllText(Path.Combine(_folder, _role + "-fail.txt"), step);
                Application.Quit(1);
                throw new InvalidOperationException(step);
            }
            Debug.Log($"ROOM UI {_role} reached {step}.");
        }

        /// <summary>按固定验收控件名获取当前页面输入框。</summary>
        private static InputField Input(string name) => GameObject.Find(name).GetComponent<InputField>();
        /// <summary>按固定验收控件名查找当前页面按钮。</summary>
        private static Button FindButton(string name) => GameObject.Find(name).GetComponent<Button>();

        /// <summary>通过 EventSystem 提交一次指针点击并核对按钮可用。</summary>
        private static void Click(string name)
        {
            var button = FindButton(name);
            if (!button.isActiveAndEnabled || !button.interactable)
                throw new InvalidOperationException($"Unavailable button: {name}");
            ExecuteEvents.Execute(button.gameObject, new PointerEventData(EventSystem.current),
                ExecuteEvents.pointerClickHandler);
        }

        /// <summary>保存当前页面截图，以便关联双端运行时间点。</summary>
        private IEnumerator Capture(string marker)
        {
            ScreenCapture.CaptureScreenshot(Path.Combine(_folder, $"{_role}-{marker}.png"));
            yield return new WaitForEndOfFrame();
            yield return null;
        }
    }
}
#endif
