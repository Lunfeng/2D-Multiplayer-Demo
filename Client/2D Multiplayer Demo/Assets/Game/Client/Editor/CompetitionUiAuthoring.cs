using System;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using Image = UnityEngine.UI.Image;
using Button = UnityEngine.UI.Button;
using Object = UnityEngine.Object;

namespace Game.Client
{
    /// <summary>为现有 Boot 和竞技场场景应用深色主题，复用页面、按钮和业务组件的 Inspector 引用。</summary>
    public static class CompetitionUiAuthoring
    {
        private const string BootPath = "Assets/Game/Scenes/Boot.unity";
        private const string ArenaPath = "Assets/Game/Scenes/DemoArena.unity";
        private static readonly Vector2 Center = new Vector2(.5f, .5f);
        private static readonly Vector2 Top = new Vector2(.5f, 1);
        private static readonly Vector2 TopRight = Vector2.one;
        private static readonly Vector2 BottomRight = Vector2.right;

        /// <summary>应用所有页面主题，并序列化新增的 View 引用。</summary>
        [MenuItem("Multiplayer Demo/Apply Competition UI")]
        public static void ApplyAll()
        {
            EditScene(BootPath, StyleBoot);
            EditScene(ArenaPath, StyleArena);
        }

        /// <summary>复用已打开的目标场景，拒绝覆盖用户尚未保存的场景编辑。</summary>
        private static void EditScene(string path, Action<Scene> style)
        {
            var scene = SceneManager.GetSceneByPath(path);
            bool opened = !scene.IsValid() || !scene.isLoaded;
            if (opened)
                scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
            else if (scene.isDirty)
                throw new InvalidOperationException($"请先保存场景 {path}。");

            try
            {
                style(scene);
                EditorSceneManager.MarkSceneDirty(scene);
                if (!EditorSceneManager.SaveScene(scene))
                    throw new InvalidOperationException($"无法保存场景 {path}。");
            }
            finally
            {
                if (opened)
                    EditorSceneManager.CloseScene(scene, true);
            }
        }

        /// <summary>定位持有现有页面和弹窗的启动画布。</summary>
        private static Transform GetBootCanvas(Scene scene)
            => scene.GetRootGameObjects().Single(item => item.GetComponent<AppFlowController>() != null).transform.Find("Canvas");

        /// <summary>在 Boot 场景生成和主题更新时使用同一套布局。</summary>
        internal static void StyleBoot(Scene scene)
        {
            var canvas = GetBootCanvas(scene);
            StyleBackground(canvas);
            StyleRoom(canvas.Find("Room"));
            StyleLogin(canvas.Find("Login"));
            StyleLobby(canvas.Find("Lobby"), canvas.Find("JoinDialog"));
            StyleSettlement(canvas.Find("Settlement"));

            var feedback = canvas.Find("Feedback").GetComponent<Text>();
            Position(feedback.rectTransform, Center, 0, -236, 720, 28);
            Typography(feedback, 15, new Color32(255, 189, 157, 255), TextAnchor.MiddleCenter);
            feedback.transform.SetAsLastSibling();
        }

        /// <summary>给菜单提供较深的外围背景和轻量的上下边缘层次。</summary>
        private static void StyleBackground(Transform canvas)
        {
            var background = canvas.Find("Background").GetComponent<Image>();
            background.color = CompetitionTheme.Inset;
            background.raycastTarget = false;
        }

        /// <summary>布局蓝左红右的双列房间、六个原按钮和控制器驱动的底部操作。</summary>
        private static void StyleRoom(Transform room)
        {
            Backplate(room, "RoomPanel", 0, 0, 800, 430, CompetitionTheme.Background);
            Label(room, "RoomHeading", "对战房间", 33, -235, 155, 250, 45, CompetitionTheme.Text, TextAnchor.MiddleLeft, true);
            Restyle(room, "RoomTitle", 15, -235, 119, 250, 26, CompetitionTheme.Muted, TextAnchor.MiddleLeft);
            var occupancy = Label(room, "Occupancy", "00 / 06", 24, 270, 151, 180, 34,
                CompetitionTheme.Text, TextAnchor.MiddleRight, true);
            Label(room, "OccupancyCaption", "已入座", 13, 270, 121, 180, 23, CompetitionTheme.Muted, TextAnchor.MiddleRight);
            var blue = StyleTeamHeading(room, "Upper", CompetitionTheme.BlueTeam, -187, CompetitionTheme.Blue);
            var red = StyleTeamHeading(room, "Lower", CompetitionTheme.RedTeam, 187, CompetitionTheme.Red);

            var binding = new SerializedObject(room.GetComponent<RoomPageView>());
            var detailLabels = new Text[6];
            var marks = new Text[6];
            var borders = new Image[6];
            var highlights = new Image[6];
            var seatLabels = binding.FindProperty("seatLabels");
            for (int i = 0; i < detailLabels.Length; i++)
            {
                var seat = room.Find($"Seat{i}").GetComponent<Button>();
                var rect = (RectTransform)seat.transform;
                Position(rect, Center, i < 3 ? -187 : 187, 42 - i % 3 * 58, 356, 50);
                borders[i] = Surface(rect, "SeatBorder", 0, 0, 358, 52, CompetitionTheme.Border);
                borders[i].transform.SetAsFirstSibling();
                var face = Surface(rect, "SeatFace", 0, 0, 356, 50, Color.white, true);
                face.transform.SetSiblingIndex(1);

                // 座位外框独立于按钮本体，避免 Color Tint 把本人队色一起置灰。
                var originalImage = seat.GetComponent<Image>();
                originalImage.raycastTarget = false;
                originalImage.color = Color.clear;
                seat.targetGraphic = face;
                StyleTint(seat, CompetitionTheme.Panel, CompetitionTheme.Border, CompetitionTheme.Inset, CompetitionTheme.Panel);
                highlights[i] = Surface(rect, "LocalSeatMark", -175, 0, 3, 34, CompetitionTheme.TeamColor(i));
                highlights[i].enabled = false;
                marks[i] = Label(rect, "SeatMark", "+", 17, -153, 0, 26, 40, CompetitionTheme.TeamColor(i), TextAnchor.MiddleCenter, true);
                var name = (Text)seatLabels.GetArrayElementAtIndex(i).objectReferenceValue;
                Position(name.rectTransform, Center, 15, 8, 292, 24);
                Typography(name, 16, CompetitionTheme.Text, TextAnchor.MiddleLeft, true);
                name.horizontalOverflow = HorizontalWrapMode.Wrap;
                name.verticalOverflow = VerticalWrapMode.Truncate;
                name.resizeTextForBestFit = true;
                name.resizeTextMinSize = 12;
                name.resizeTextMaxSize = 16;
                detailLabels[i] = Label(rect, "SeatState", "", 12, 15, -10, 292, 18, CompetitionTheme.Muted, TextAnchor.MiddleLeft);
                name.transform.SetAsLastSibling();
            }

            Surface(room, "RoomFooterLine", 0, -109, 730, 1, CompetitionTheme.Border, rounded: false);
            Restyle(room, "RoomStatus", 15, -147, -149, 430, 37, CompetitionTheme.Muted, TextAnchor.MiddleLeft);
            StyleButton(room, "LeaveRoom", "退出房间", 142, -149, 116, 42, false);
            StyleButton(room, "RoomPrimary", "开始游戏", 298, -149, 128, 42, true);
            Bind(binding, "occupancy", occupancy);
            Bind(binding, "blueOccupancy", blue);
            Bind(binding, "redOccupancy", red);
            BindArray(binding, "seatDetails", detailLabels);
            BindArray(binding, "seatMarks", marks);
            BindArray(binding, "seatBorders", borders);
            BindArray(binding, "seatHighlights", highlights);
            binding.ApplyModifiedPropertiesWithoutUndo();
        }

        /// <summary>替换队伍标题并给对应的入座计数保留右对齐位置。</summary>
        private static Text StyleTeamHeading(Transform room, string node, string name, float x, Color color)
        {
            var label = Restyle(room, node, 16, x - 68, 81, 214, 26, color, TextAnchor.MiddleLeft, true);
            label.text = name;
            Surface(room, node + "Line", x, 70, 356, 1, CompetitionTheme.Border, rounded: false);
            return Label(room, node + "Occupancy", "0 / 3", 13, x + 123, 81, 108, 24,
                CompetitionTheme.Muted, TextAnchor.MiddleRight);
        }

        /// <summary>给登录页添加居中层次，沿用账号输入与回车提交。</summary>
        private static void StyleLogin(Transform page)
        {
            Backplate(page, "LoginPanel", 0, 0, 476, 362, CompetitionTheme.Background);
            Surface(page, "LoginAccent", -142, 132, 48, 3, CompetitionTheme.Accent, rounded: false);
            var heading = Restyle(page, "LoginHeading", 34, 0, 98, 334, 49, CompetitionTheme.Text, TextAnchor.MiddleLeft, true);
            heading.text = "联机对战";
            Label(page, "AccountCaption", "账号", 14, 0, 39, 334, 24, CompetitionTheme.Muted, TextAnchor.MiddleLeft);
            StyleInput(page.Find("Account").GetComponent<InputField>(), 0, 1, 334, 45);
            var login = StyleButton(page, "LoginButton", "登录", 0, -59, 334, 44, true);
            StyleButton(page, "QuitLogin", "退出游戏", 0, -119, 334, 40, false);
            var binding = new SerializedObject(page.GetComponent<LoginPageView>());
            Bind(binding, "loginLabel", login);
            binding.ApplyModifiedPropertiesWithoutUndo();
        }

        /// <summary>突出大厅的建房和入房操作，统一房间号弹窗的样式。</summary>
        private static void StyleLobby(Transform page, Transform dialog)
        {
            Backplate(page, "LobbyPanel", 0, 0, 640, 378, CompetitionTheme.Background);
            Restyle(page, "LobbyHeading", 34, -154, 123, 238, 49, CompetitionTheme.Text, TextAnchor.MiddleLeft, true);
            Surface(page, "BalancePanel", 206, 123, 124, 32, CompetitionTheme.Panel);
            Restyle(page, "Balance", 15, 206, 123, 120, 31, CompetitionTheme.Accent, TextAnchor.MiddleCenter, true)
                .transform.SetAsLastSibling();
            Surface(page, "LobbyDivider", 0, 76, 548, 1, CompetitionTheme.Border, rounded: false);
            var create = StyleButton(page, "CreateRoom", "创建房间", -142, 12, 264, 73, true);
            StyleButton(page, "OpenJoin", "进入房间", 142, 12, 264, 73, false);
            StyleButton(page, "Back", "返回登录", -142, -110, 264, 43, false);
            StyleButton(page, "QuitLobby", "退出游戏", 142, -110, 264, 43, false);

            dialog.GetComponent<Image>().color = new Color32(6, 12, 21, 215);
            var card = dialog.Find("Card");
            Paint(card.GetComponent<Image>(), CompetitionTheme.Background);
            Position((RectTransform)card, Center, 0, 0, 408, 236);
            Restyle(card, "DialogHeading", 25, 0, 72, 320, 38, CompetitionTheme.Text, TextAnchor.MiddleLeft, true);
            StyleInput(card.Find("RoomNumber").GetComponent<InputField>(), 0, 12, 320, 45);
            StyleButton(card, "CloseJoin", "取消", -84, -64, 152, 43, false);
            var join = StyleButton(card, "JoinRoom", "确认", 84, -64, 152, 43, true);
            var binding = new SerializedObject(page.GetComponent<LobbyPageView>());
            Bind(binding, "createLabel", create);
            Bind(binding, "joinLabel", join);
            binding.ApplyModifiedPropertiesWithoutUndo();
        }

        /// <summary>布置胜负标题、本人队伍、蓝红比分与奖励，保留原关闭结算操作。</summary>
        internal static void StyleSettlement(Transform page)
        {
            page.GetComponent<Image>().color = CompetitionTheme.Inset;
            Backplate(page, "ResultPanel", 0, 0, 580, 410, CompetitionTheme.Background);
            Restyle(page, "SettlementDetail", 44, 0, 130, 460, 60, CompetitionTheme.Text, TextAnchor.MiddleCenter, true);
            var localTeam = Label(page, "LocalTeam", "", 14, 0, 83, 460, 24, CompetitionTheme.Muted);
            var scores = Surface(page, "ResultScorePanel", 0, 14, 430, 98, CompetitionTheme.Panel).rectTransform;
            var blue = ScoreColumn(scores, -119, CompetitionTheme.BlueTeam, CompetitionTheme.Blue, "Blue", 31);
            var red = ScoreColumn(scores, 119, CompetitionTheme.RedTeam, CompetitionTheme.Red, "Red", 31);
            Label(scores, "ScoreSeparator", "—", 24, 0, -13, 34, 28, CompetitionTheme.Muted);
            var reward = Label(page, "MatchReward", "", 16, -109, -63, 204, 26, CompetitionTheme.Accent);
            var balance = Label(page, "CoinBalance", "", 16, 109, -63, 204, 26, CompetitionTheme.Text);
            var returnLabel = StyleButton(page, "CloseSettlement", "返回房间", 0, -133, 260, 45, true);
            var binding = new SerializedObject(page.GetComponent<SettlementPageView>());
            Bind(binding, "returnLabel", returnLabel);
            Bind(binding, "localTeam", localTeam);
            Bind(binding, "blueScore", blue);
            Bind(binding, "redScore", red);
            Bind(binding, "reward", reward);
            Bind(binding, "coinBalance", balance);
            binding.ApplyModifiedPropertiesWithoutUndo();
        }

        /// <summary>更新竞技场 HUD，沿用原相机、角色节点及退出事件。</summary>
        internal static void StyleArena(Scene scene)
        {
            var view = scene.GetRootGameObjects().Select(item => item.GetComponent<BattleSceneView>()).Single(item => item != null);
            var canvas = view.transform.Find("Battle HUD");
            var binding = new SerializedObject(view);
            var scoreboard = Surface(canvas, "Scoreboard", 0, -59, 372, 83, CompetitionTheme.Background, anchor: Top).rectTransform;
            scoreboard.SetAsFirstSibling();
            Text blue = (Text)binding.FindProperty("score").objectReferenceValue;
            MoveLabel(blue, scoreboard, -119, -13, 92, 36, 31, CompetitionTheme.Blue, true);
            BlueRedLabel(scoreboard, "BlueTeam", CompetitionTheme.BlueTeam, -119, CompetitionTheme.Blue);
            var red = ScoreColumn(scoreboard, 119, CompetitionTheme.RedTeam, CompetitionTheme.Red, "Red", 31);
            Surface(scoreboard, "BlueDivider", -60, 0, 1, 52, CompetitionTheme.Border, rounded: false);
            Surface(scoreboard, "RedDivider", 60, 0, 1, 52, CompetitionTheme.Border, rounded: false);
            Label(scoreboard, "ClockCaption", "对局时间", 12, 0, 20, 112, 20, CompetitionTheme.Muted);
            var time = (Text)binding.FindProperty("time").objectReferenceValue;
            MoveLabel(time, scoreboard, 0, -12, 114, 35, 21, CompetitionTheme.Text, true);
            time.resizeTextForBestFit = true;
            time.resizeTextMinSize = 12;
            time.resizeTextMaxSize = 21;

            var sync = Surface(canvas, "SyncNotice", 0, -115, 310, 30, CompetitionTheme.Background, anchor: Top);
            var syncText = Label(sync.transform, "Message", "", 14, 0, 0, 294, 25, CompetitionTheme.Text);
            sync.gameObject.SetActive(false);

            var life = Surface(canvas, "LifePanel", 97, 53, 154, 66, CompetitionTheme.Background, anchor: Vector2.zero).rectTransform;
            Label(life, "LifeCaption", "生命", 13, 0, 18, 118, 21, CompetitionTheme.Muted, TextAnchor.MiddleLeft);
            MoveLabel((Text)binding.FindProperty("status").objectReferenceValue,
                life, 0, -1, 118, 25, 18, CompetitionTheme.Text, true, TextAnchor.MiddleLeft);
            var healthTrack = Surface(life, "HealthTrack", 0, -19, 118, 5, CompetitionTheme.Border, rounded: false);
            var healthFill = Surface(healthTrack.transform, "HealthFill", 0, 0, 118, 5, CompetitionTheme.Accent, rounded: false);
            healthFill.sprite = null;
            healthFill.type = Image.Type.Simple;
            healthFill.rectTransform.anchorMin = Vector2.zero;
            healthFill.rectTransform.anchorMax = Vector2.one;
            healthFill.rectTransform.offsetMin = healthFill.rectTransform.offsetMax = Vector2.zero;

            var pickup = Surface(canvas, "PickupPanel", -106, 53, 172, 66, CompetitionTheme.Background, anchor: BottomRight).rectTransform;
            Label(pickup, "PickupCaption", "道具", 13, -11, 16, 120, 21, CompetitionTheme.Muted, TextAnchor.MiddleLeft);
            MoveLabel((Text)binding.FindProperty("held").objectReferenceValue,
                pickup, -11, -9, 120, 25, 16, CompetitionTheme.Text, true, TextAnchor.MiddleLeft);
            var key = Surface(pickup, "PickupKey", 60, -7, 24, 25, CompetitionTheme.Panel);
            var keyText = Label(key.transform, "KeyLabel", "E", 14, 0, 0, 20, 23, CompetitionTheme.Text, TextAnchor.MiddleCenter, true);
            key.gameObject.SetActive(false);
            StyleButton(canvas, "Exit Battle", "退出对局", -75, -35, 110, 36, false, TopRight);

            Bind(binding, "redScore", red);
            Bind(binding, "syncStatus", syncText);
            Bind(binding, "healthFill", healthFill);
            Bind(binding, "pickupKey", keyText);
            binding.ApplyModifiedPropertiesWithoutUndo();
        }

        /// <summary>为一侧比分绘制队名和独立色彩的大号数值。</summary>
        private static Text ScoreColumn(Transform parent, float x, string team, Color color, string key, int size)
        {
            BlueRedLabel(parent, key + "Team", team, x, color);
            return Label(parent, key + "Score", "300", size, x, -13, 98, 39, color, TextAnchor.MiddleCenter, true);
        }

        /// <summary>在比分上方使用和房间页相同的队名及颜色。</summary>
        private static void BlueRedLabel(Transform parent, string node, string team, float x, Color color)
            => Label(parent, node, team, 13, x, 22, 104, 22, color, TextAnchor.MiddleCenter, true);

        /// <summary>配置按钮的主次色、过渡及保持可读的文字。</summary>
        private static Text StyleButton(Transform parent, string node, string label, float x, float y,
            float width, float height, bool primary, Vector2? anchor = null)
        {
            var button = parent.Find(node).GetComponent<Button>();
            Position((RectTransform)button.transform, anchor ?? Center, x, y, width, height);
            Paint(button.image, Color.white);
            StyleTint(button, primary ? CompetitionTheme.Accent : CompetitionTheme.Panel,
                primary ? new Color32(224, 252, 167, 255) : CompetitionTheme.Border,
                primary ? new Color32(169, 210, 89, 255) : CompetitionTheme.Inset,
                primary ? CompetitionTheme.Border : CompetitionTheme.Inset);
            var text = button.transform.Find("Text").GetComponent<Text>();
            Position(text.rectTransform, Center, 0, 0, width - 12, height - 4);
            Typography(text, height > 50 ? 20 : 16,
                primary ? CompetitionTheme.AccentInk : CompetitionTheme.Text, TextAnchor.MiddleCenter, true);
            text.resizeTextForBestFit = false;
            text.text = label;
            return text;
        }

        /// <summary>统一鼠标、键盘焦点、按下与禁用状态的颜色。</summary>
        private static void StyleTint(Button button, Color normal, Color hover, Color pressed, Color disabled)
        {
            button.transition = Selectable.Transition.ColorTint;
            button.colors = new ColorBlock
            {
                normalColor = normal,
                highlightedColor = hover,
                selectedColor = hover,
                pressedColor = pressed,
                disabledColor = disabled,
                colorMultiplier = 1,
                fadeDuration = .12f
            };
        }

        /// <summary>使用高对比文本与浅色光标更新已有输入框。</summary>
        private static void StyleInput(InputField input, float x, float y, float width, float height)
        {
            Position((RectTransform)input.transform, Center, x, y, width, height);
            Paint(input.image, CompetitionTheme.Inset);
            input.customCaretColor = true;
            input.caretColor = CompetitionTheme.Text;
            input.selectionColor = new Color32(105, 185, 255, 100);
            var colors = input.colors;
            colors.highlightedColor = colors.selectedColor = Color.white;
            input.colors = colors;
            var placeholder = (Text)input.placeholder;
            foreach (var text in new[] { input.textComponent, placeholder })
            {
                Position(text.rectTransform, Center, 0, 0, width - 28, height - 4);
                Typography(text, 18, text == placeholder ? CompetitionTheme.Muted : CompetitionTheme.Text, TextAnchor.MiddleLeft);
            }
        }

        /// <summary>绘制一层细边框和面板底色，并保持其位于控件后方。</summary>
        private static void Backplate(Transform parent, string node, float x, float y, float w, float h, Color fill)
        {
            var border = Surface(parent, node + "Border", x, y, w + 2, h + 2, CompetitionTheme.Border);
            var face = Surface(parent, node, x, y, w, h, fill);
            face.transform.SetAsFirstSibling();
            border.transform.SetAsFirstSibling();
        }

        /// <summary>创建或更新装饰背景，只有指定为交互目标的图形参加射线检测。</summary>
        private static Image Surface(Transform parent, string node, float x, float y, float w, float h,
            Color color, bool raycast = false, bool rounded = true, Vector2? anchor = null)
        {
            var rect = FindOrCreate(parent, node);
            Position(rect, anchor ?? Center, x, y, w, h);
            var image = rect.GetComponent<Image>() ?? rect.gameObject.AddComponent<Image>();
            if (rounded)
                Paint(image, color);
            else
                image.color = color;
            image.raycastTarget = raycast;
            return image;
        }

        /// <summary>用 Unity 自带九宫格圆角维护不同尺寸下的边角。</summary>
        private static void Paint(Image image, Color color)
        {
            image.sprite = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/UISprite.psd");
            image.type = Image.Type.Sliced;
            image.color = color;
        }

        /// <summary>创建独立文字节点，继承启动与战斗场景的中文字体处理。</summary>
        private static Text Label(Transform parent, string node, string value, int size, float x, float y, float w, float h,
            Color color, TextAnchor alignment = TextAnchor.MiddleCenter, bool bold = false)
        {
            var rect = FindOrCreate(parent, node);
            var text = rect.GetComponent<Text>() ?? rect.gameObject.AddComponent<Text>();
            text.text = value;
            MoveLabel(text, parent, x, y, w, h, size, color, bold, alignment);
            return text;
        }

        /// <summary>保持原文字组件和引用，调整样式与位置。</summary>
        private static Text Restyle(Transform parent, string node, int size, float x, float y, float w, float h,
            Color color, TextAnchor alignment, bool bold = false)
        {
            return MoveLabel(parent.Find(node).GetComponent<Text>(), parent, x, y, w, h, size, color, bold, alignment);
        }

        /// <summary>把现有 HUD 文案移到相关面板中，保留绑定的组件实例。</summary>
        private static Text MoveLabel(Text text, Transform parent, float x, float y, float w, float h,
            int size, Color color, bool bold, TextAnchor alignment = TextAnchor.MiddleCenter)
        {
            if (text.transform.parent != parent)
                text.transform.SetParent(parent, false);
            Position(text.rectTransform, Center, x, y, w, h);
            Typography(text, size, color, alignment, bold);
            return text;
        }

        /// <summary>应用统一字体层级与对齐，文字不拦截按钮交互。</summary>
        private static void Typography(Text text, int size, Color color, TextAnchor alignment, bool bold = false)
        {
            if (text.font == null)
                text.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            text.fontSize = size;
            text.fontStyle = bold ? FontStyle.Bold : FontStyle.Normal;
            text.color = color;
            text.alignment = alignment;
            text.raycastTarget = false;
        }

        /// <summary>复用已有装饰节点，重复应用主题不会添加同名对象。</summary>
        private static RectTransform FindOrCreate(Transform parent, string node)
        {
            var existing = parent.Find(node) as RectTransform;
            if (existing != null)
                return existing;

            var rect = new GameObject(node, typeof(RectTransform)).GetComponent<RectTransform>();
            rect.SetParent(parent, false);
            return rect;
        }

        /// <summary>按画布参考尺寸设置锚点与中心位置，HUD 的角落控件随屏幕边缘对齐。</summary>
        private static void Position(RectTransform rect, Vector2 anchor, float x, float y, float w, float h)
        {
            rect.anchorMin = rect.anchorMax = anchor;
            rect.pivot = Center;
            rect.anchoredPosition = new Vector2(x, y);
            rect.sizeDelta = new Vector2(w, h);
        }

        /// <summary>将新控件赋值给现有 View 的序列化引用。</summary>
        private static void Bind(SerializedObject target, string field, Object value)
            => target.FindProperty(field).objectReferenceValue = value;

        /// <summary>按联机座位编号顺序写入外观控件引用。</summary>
        private static void BindArray(SerializedObject target, string field, Object[] values)
        {
            var array = target.FindProperty(field);
            array.arraySize = values.Length;
            for (int i = 0; i < values.Length; i++)
                array.GetArrayElementAtIndex(i).objectReferenceValue = values[i];
        }
    }
}
