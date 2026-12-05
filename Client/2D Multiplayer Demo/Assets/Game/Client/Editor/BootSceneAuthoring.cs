using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace Game.Client
{
    public static class BootSceneAuthoring
    {
        private const string BootPath = "Assets/Game/Scenes/Boot.unity";
        private const string ArenaPath = "Assets/Game/Scenes/DemoArena.unity";
        private static Font _fallback;

        [MenuItem("Multiplayer Demo/Create Boot Scene")]
        public static void Create()
        {
            if (File.Exists(BootPath))
                throw new InvalidOperationException("Boot scene already exists.");
            _fallback = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            try
            {
                var root = new GameObject("Boot", typeof(AppFlowController), typeof(DemoFont));
                SceneManager.MoveGameObjectToScene(root, scene);
                var canvas = new GameObject("Canvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
                canvas.transform.SetParent(root.transform, false);
                canvas.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
                var scaler = canvas.GetComponent<CanvasScaler>();
                scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
                scaler.referenceResolution = new Vector2(960, 540);
                scaler.matchWidthOrHeight = 0.5f;
                var eventSystem = new GameObject("EventSystem", typeof(EventSystem), typeof(StandaloneInputModule));
                eventSystem.transform.SetParent(root.transform, false);
                Panel("Background", canvas.transform, Color.black);

                var loginPage = Panel("Login", canvas.transform);
                Label("LoginHeading", loginPage.transform, "登录", 40, 0, 163, 440, 64, Color.white);
                var account = Input("Account", loginPage.transform, "输入账号", 0, 57, 340, InputField.ContentType.Standard);
                account.characterLimit = 32;
                var login = Button("LoginButton", loginPage.transform, "登录", 0, -20, 340);
                var quitLogin = Button("QuitLogin", loginPage.transform, "退出游戏", 0, -90, 340);

                var lobbyPage = Panel("Lobby", canvas.transform);
                Label("LobbyHeading", lobbyPage.transform, "大厅", 40, 0, 176, 440, 64, Color.white);
                var balance = Label("Balance", lobbyPage.transform, "金币  0", 24, 0, 113, 340, 38, Color.white);
                var create = Button("CreateRoom", lobbyPage.transform, "创建房间", 0, 47, 340);
                var openJoin = Button("OpenJoin", lobbyPage.transform, "进入房间", 0, -16, 340);
                var back = Button("Back", lobbyPage.transform, "返回登录", 0, -79, 340);
                var quitLobby = Button("QuitLobby", lobbyPage.transform, "退出游戏", 0, -142, 340);

                var roomPage = Panel("Room", canvas.transform);
                var roomTitle = Label("RoomTitle", roomPage.transform, "", 34, 0, 179, 650, 55, Color.white);
                var roomStatus = Label("RoomStatus", roomPage.transform, "", 21, 0, 122, 420, 44, Color.white);
                Label("Upper", roomPage.transform, "上队", 18, -313, 54, 84, 54, Color.white);
                Label("Lower", roomPage.transform, "下队", 18, -313, -20, 84, 54, Color.white);
                var seats = new Button[6];
                var labels = new Text[6];
                for (int index = 0; index < seats.Length; index++)
                {
                    seats[index] = Button($"Seat{index}", roomPage.transform, "", -180 + index % 3 * 180,
                        index < 3 ? 54 : -20, 158);
                    labels[index] = seats[index].GetComponentInChildren<Text>();
                }
                var primary = Button("RoomPrimary", roomPage.transform, "准备", -120, -133, 196);
                var leave = Button("LeaveRoom", roomPage.transform, "退出房间", 120, -133, 196);

                var joinDialog = Panel("JoinDialog", canvas.transform, new Color(0, 0, 0, .90f));
                var card = Rect("Card", joinDialog.transform, 0, 0, 468, 246);
                card.gameObject.AddComponent<Image>().color = new Color(.15f, .15f, .15f);
                Label("DialogHeading", card, "输入房间号", 30, 0, 76, 340, 42, Color.white);
                var number = Input("RoomNumber", card, "房间号", 0, 5, 342, InputField.ContentType.IntegerNumber);
                number.characterLimit = 10;
                var join = Button("JoinRoom", card, "确认", -92, -69, 158);
                var close = Button("CloseJoin", card, "取消", 92, -69, 158);
                var feedback = Label("Feedback", canvas.transform, "", 20, 0, -224, 800, 38, Color.white);

                var view = new SerializedObject(root.GetComponent<AppFlowController>());
                Set(view, "loginPage", loginPage); Set(view, "lobbyPage", lobbyPage);
                Set(view, "roomPage", roomPage); Set(view, "joinDialog", joinDialog);
                Set(view, "accountInput", account); Set(view, "roomNumberInput", number);
                Set(view, "balanceText", balance); Set(view, "roomTitle", roomTitle); Set(view, "roomStatus", roomStatus);
                Set(view, "feedback", feedback); Set(view, "primaryLabel", primary.GetComponentInChildren<Text>());
                Set(view, "login", login); Set(view, "create", create); Set(view, "join", join);
                Set(view, "openJoin", openJoin); Set(view, "closeJoin", close); Set(view, "back", back);
                Set(view, "leave", leave); Set(view, "primary", primary);
                SetArray(view, "quitButtons", new[] { quitLogin, quitLobby });
                SetArray(view, "seats", seats); SetArray(view, "seatLabels", labels);
                view.ApplyModifiedPropertiesWithoutUndo();

                lobbyPage.SetActive(false); roomPage.SetActive(false); joinDialog.SetActive(false);
                if (!EditorSceneManager.SaveScene(scene, BootPath))
                    throw new IOException("Boot scene could not be saved.");
                EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(BootPath, true), new EditorBuildSettingsScene(ArenaPath, true) };
                AssetDatabase.SaveAssets();
            }
            finally
            {
                EditorSceneManager.CloseScene(scene, true);
            }
        }

        [MenuItem("Multiplayer Demo/Set Up Settlement Page")]
        public static void AddSettlement()
        {
            _fallback = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            var scene = EditorSceneManager.OpenScene(BootPath, OpenSceneMode.Additive);
            try
            {
                var root = scene.GetRootGameObjects().Single(item => item.GetComponent<AppFlowController>() != null);
                var canvas = root.GetComponentInChildren<Canvas>();
                if (canvas.transform.Find("Settlement") != null)
                    return;
                var page = Panel("Settlement", canvas.transform, Color.black);
                var detail = Label("SettlementDetail", page.transform, "", 28, 0, 49, 560, 270, Color.white);
                var close = Button("CloseSettlement", page.transform, "关闭结算", 0, -145, 280);
                var view = new SerializedObject(root.GetComponent<AppFlowController>());
                Set(view, "settlementPage", page);
                Set(view, "settlementText", detail);
                Set(view, "closeSettlement", close);
                view.ApplyModifiedPropertiesWithoutUndo();
                page.SetActive(false);
                EditorSceneManager.MarkSceneDirty(scene);
                EditorSceneManager.SaveScene(scene);
            }
            finally { EditorSceneManager.CloseScene(scene, true); }
        }

        private static void Set(SerializedObject target, string name, UnityEngine.Object value)
            => target.FindProperty(name).objectReferenceValue = value;

        private static void SetArray(SerializedObject target, string name, UnityEngine.Object[] values)
        {
            var property = target.FindProperty(name);
            property.arraySize = values.Length;
            for (int index = 0; index < values.Length; index++)
                property.GetArrayElementAtIndex(index).objectReferenceValue = values[index];
        }

        private static GameObject Panel(string name, Transform parent, Color? background = null)
        {
            var rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
            rect.SetParent(parent, false);
            rect.anchorMin = Vector2.zero; rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero; rect.offsetMax = Vector2.zero;
            if (background.HasValue)
                rect.gameObject.AddComponent<Image>().color = background.Value;
            return rect.gameObject;
        }

        private static RectTransform Rect(string name, Transform parent, float x, float y, float width, float height)
        {
            var rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
            rect.SetParent(parent, false);
            rect.anchoredPosition = new Vector2(x, y);
            rect.sizeDelta = new Vector2(width, height);
            return rect;
        }

        private static Text Label(string name, Transform parent, string value, int size,
            float x, float y, float width, float height, Color color)
        {
            var label = Rect(name, parent, x, y, width, height).gameObject.AddComponent<Text>();
            label.font = _fallback;
            label.fontSize = size;
            label.alignment = TextAnchor.MiddleCenter;
            label.color = color;
            label.text = value;
            label.raycastTarget = false;
            return label;
        }

        private static Button Button(string name, Transform parent, string value, float x, float y, float width)
        {
            var rect = Rect(name, parent, x, y, width, 48);
            var image = rect.gameObject.AddComponent<Image>();
            image.color = Color.white;
            var button = rect.gameObject.AddComponent<Button>();
            button.targetGraphic = image;
            var label = Label("Text", rect, value, 19, 0, 0, width - 14, 40, Color.black);
            label.resizeTextForBestFit = true;
            label.resizeTextMinSize = 11;
            label.resizeTextMaxSize = 19;
            return button;
        }

        private static InputField Input(string name, Transform parent, string prompt, float x, float y,
            float width, InputField.ContentType contentType)
        {
            var rect = Rect(name, parent, x, y, width, 45);
            var input = rect.gameObject.AddComponent<InputField>();
            input.targetGraphic = rect.gameObject.AddComponent<Image>();
            input.textComponent = Label("Text", rect, "", 20, 0, 0, width - 28, 40, Color.black);
            input.textComponent.alignment = TextAnchor.MiddleLeft;
            var placeholder = Label("Placeholder", rect, prompt, 20, 0, 0, width - 28, 40, Color.gray);
            placeholder.alignment = TextAnchor.MiddleLeft;
            input.placeholder = placeholder;
            input.contentType = contentType;
            return input;
        }
    }
}
