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
    /// <summary>通过 Unity 场景 API 创建并绑定启动场景的 uGUI 页面。</summary>
    public static class BootSceneAuthoring
    {
        private const string BootPath = "Assets/Game/Scenes/Boot.unity";
        private const string ArenaPath = "Assets/Game/Scenes/DemoArena.unity";
        private static Font _fallback;

        /// <summary>构建带四个页面 View 的 Boot 场景，写入 Inspector 引用和构建场景列表。</summary>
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
                var background = Panel("Background", canvas.transform, Color.black);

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

                var app = new SerializedObject(root.GetComponent<AppFlowController>());
                var loginView = loginPage.AddComponent<LoginPageView>();
                var lobbyView = lobbyPage.AddComponent<LobbyPageView>();
                var roomView = roomPage.AddComponent<RoomPageView>();
                Set(app, "background", background);
                Set(app, "loginView", loginView);
                Set(app, "lobbyView", lobbyView);
                Set(app, "roomView", roomView);
                Set(app, "feedback", feedback);
                BindSettlement(app, canvas.transform);
                app.ApplyModifiedPropertiesWithoutUndo();

                var loginFields = new SerializedObject(loginView);
                Set(loginFields, "accountInput", account);
                Set(loginFields, "login", login);
                Set(loginFields, "quit", quitLogin);
                loginFields.ApplyModifiedPropertiesWithoutUndo();

                var lobbyFields = new SerializedObject(lobbyView);
                Set(lobbyFields, "joinDialog", joinDialog);
                Set(lobbyFields, "roomNumberInput", number);
                Set(lobbyFields, "balanceText", balance);
                Set(lobbyFields, "create", create);
                Set(lobbyFields, "openJoin", openJoin);
                Set(lobbyFields, "join", join);
                Set(lobbyFields, "closeJoin", close);
                Set(lobbyFields, "back", back);
                Set(lobbyFields, "quit", quitLobby);
                lobbyFields.ApplyModifiedPropertiesWithoutUndo();

                var roomFields = new SerializedObject(roomView);
                Set(roomFields, "roomTitle", roomTitle);
                Set(roomFields, "roomStatus", roomStatus);
                Set(roomFields, "primaryLabel", primary.GetComponentInChildren<Text>());
                Set(roomFields, "primary", primary);
                Set(roomFields, "leave", leave);
                SetArray(roomFields, "seats", seats);
                SetArray(roomFields, "seatLabels", labels);
                roomFields.ApplyModifiedPropertiesWithoutUndo();

                lobbyPage.SetActive(false);
                roomPage.SetActive(false);
                joinDialog.SetActive(false);
                CompetitionUiAuthoring.StyleBoot(scene);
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

        /// <summary>为已存在的启动场景补齐结算页。</summary>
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
                var app = new SerializedObject(root.GetComponent<AppFlowController>());
                BindSettlement(app, canvas.transform);
                app.ApplyModifiedPropertiesWithoutUndo();
                CompetitionUiAuthoring.StyleSettlement(canvas.transform.Find("Settlement"));
                EditorSceneManager.MarkSceneDirty(scene);
                EditorSceneManager.SaveScene(scene);
            }
            finally { EditorSceneManager.CloseScene(scene, true); }
        }

        /// <summary>创建结算页并保存页面和按钮的 Inspector 引用。</summary>
        private static void BindSettlement(SerializedObject app, Transform canvas)
        {
            var page = Panel("Settlement", canvas, Color.black);
            var detail = Label("SettlementDetail", page.transform, "", 28, 0, 49, 560, 270, Color.white);
            var close = Button("CloseSettlement", page.transform, "关闭结算", 0, -145, 280);
            var view = page.AddComponent<SettlementPageView>();
            var fields = new SerializedObject(view);
            Set(fields, "settlementText", detail);
            Set(fields, "closeSettlement", close);
            fields.ApplyModifiedPropertiesWithoutUndo();
            Set(app, "settlementView", view);
            page.SetActive(false);
        }

        /// <summary>给指定场景组件写入一个序列化对象引用。</summary>
        private static void Set(SerializedObject target, string name, UnityEngine.Object value)
            => target.FindProperty(name).objectReferenceValue = value;

        /// <summary>按页面的显示顺序写入 Inspector 引用数组。</summary>
        private static void SetArray(SerializedObject target, string name, UnityEngine.Object[] values)
        {
            var property = target.FindProperty(name);
            property.arraySize = values.Length;
            for (int index = 0; index < values.Length; index++)
                property.GetArrayElementAtIndex(index).objectReferenceValue = values[index];
        }

        /// <summary>创建填充父节点的面板，可选择绘制背景。</summary>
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

        /// <summary>创建居中定位的 UI 节点，尺寸和坐标以画布单位表示。</summary>
        private static RectTransform Rect(string name, Transform parent, float x, float y, float width, float height)
        {
            var rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
            rect.SetParent(parent, false);
            rect.anchoredPosition = new Vector2(x, y);
            rect.sizeDelta = new Vector2(width, height);
            return rect;
        }

        /// <summary>创建使用演示字体的静态文字。</summary>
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

        /// <summary>创建 uGUI 按钮及其内部文案。</summary>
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

        /// <summary>创建输入框以及文本和占位符组件。</summary>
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
