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
    internal sealed class RoomUiAcceptance : MonoBehaviour
    {
        private string _folder, _role, _account;
        private AppFlowController _flow;
        private bool _battle;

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
            run._battle = Array.IndexOf(arguments, "-demoBattleAcceptance") >= 0;
            run._role = arguments[flag + 1];
            run._folder = arguments[flag + 2];
            run._account = arguments[flag + 3] + run._role;
            run.StartCoroutine(run.Execute());
        }

        private IEnumerator Execute()
        {
            try
            {
                yield return new WaitForEndOfFrame();
                yield return Capture("01-login");
                if (_battle)
                {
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
                        yield return BattleResult();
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
                        yield return BattleResult();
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

        private IEnumerator Await(Func<bool> condition, string step)
        {
            float deadline = Time.realtimeSinceStartup + 20;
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

        private static InputField Input(string name) => GameObject.Find(name).GetComponent<InputField>();
        private static Button FindButton(string name) => GameObject.Find(name).GetComponent<Button>();

        private static void Click(string name)
        {
            var button = FindButton(name);
            if (!button.isActiveAndEnabled || !button.interactable)
                throw new InvalidOperationException($"Unavailable button: {name}");
            ExecuteEvents.Execute(button.gameObject, new PointerEventData(EventSystem.current),
                ExecuteEvents.pointerClickHandler);
        }

        private IEnumerator Capture(string marker)
        {
            ScreenCapture.CaptureScreenshot(Path.Combine(_folder, $"{_role}-{marker}.png"));
            yield return new WaitForEndOfFrame();
            yield return null;
        }
    }
}
#endif
