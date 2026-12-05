using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace Game.Client
{
    /// <summary>通过 Unity 场景 API 构建竞技场的角色、相机与战斗 HUD。</summary>
    public static class ArenaSceneAuthoring
    {
        /// <summary>生成竞技场视图和表现资源，再应用深色主题。</summary>
        [MenuItem("Multiplayer Demo/Set Up Battle View")]
        public static void BuildView()
        {
            const string path = "Assets/Game/Scenes/DemoArena.unity";
            const string art = "Assets/Game/BattleView";
            Directory.CreateDirectory(art);
            AssetDatabase.Refresh();
            var avatar = MakeSpritePrefab(art, "Character", 40, 64, true);
            var bullet = MakeSpritePrefab(art, "Bullet", 16, 16, false);
            var pickup = MakeSpritePrefab(art, "Pickup", 26, 26, false);
            var scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
            try
            {
                foreach (var old in scene.GetRootGameObjects())
                    if (old.name == "Battle View")
                        Object.DestroyImmediate(old);
                var root = new GameObject("Battle View", typeof(BattleSceneView), typeof(DemoFont));
                SceneManager.MoveGameObjectToScene(root, scene);
                var socket = Child(root.transform, "Actors");
                var camera = Child(root.transform, "Arena Camera").AddComponent<Camera>();
                camera.orthographic = true;
                camera.orthographicSize = 9.5f;
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = new Color(.055f, .08f, .105f);
                camera.transform.localPosition = new Vector3(2, 0, -10);
                camera.depth = 1;
                for (int coordinate = -16; coordinate <= 16; coordinate += 2)
                {
                    Line(root.transform, coordinate, 0, coordinate == 16 || coordinate == -16 ? .07f : .025f, 32);
                    Line(root.transform, 0, coordinate, 32, coordinate == 0 ? .08f : .025f);
                }

                var canvas = new GameObject("Battle HUD", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
                canvas.transform.SetParent(root.transform, false);
                var display = canvas.GetComponent<Canvas>();
                display.renderMode = RenderMode.ScreenSpaceOverlay;
                display.sortingOrder = 10;
                var scaler = canvas.GetComponent<CanvasScaler>();
                scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
                scaler.referenceResolution = new Vector2(960, 540);
                var score = Label(canvas.transform, "Score", new Vector2(.5f, 1), 0, -26, 480, 32, 22, "300");
                var timer = Label(canvas.transform, "Time", new Vector2(.5f, 1), 0, -57, 420, 27, 19, "准备");
                var status = Label(canvas.transform, "Life", new Vector2(0, 0), 82, 30, 145, 37, 19, "生命  10");
                var held = Label(canvas.transform, "Held Pickup", new Vector2(.5f, 0), 0, 30, 245, 37, 19, "道具槽  空");
                var buttonRect = Rect(canvas.transform, "Exit Battle", Vector2.one, -82, -29, 132, 39);
                var buttonImage = buttonRect.gameObject.AddComponent<Image>();
                var leave = buttonRect.gameObject.AddComponent<Button>();
                leave.targetGraphic = buttonImage;
                Label(buttonRect, "Text", new Vector2(.5f, .5f), 0, 0, 128, 36, 16, "退出游戏").color = Color.black;

                var bindings = new SerializedObject(root.GetComponent<BattleSceneView>());
                Set(bindings, "mapCamera", camera); Set(bindings, "actorRoot", socket.transform);
                Set(bindings, "characterPrefab", avatar); Set(bindings, "bulletPrefab", bullet); Set(bindings, "pickupPrefab", pickup);
                Set(bindings, "score", score); Set(bindings, "time", timer); Set(bindings, "status", status); Set(bindings, "held", held);
                Set(bindings, "leave", leave);
                bindings.ApplyModifiedPropertiesWithoutUndo();
                CompetitionUiAuthoring.StyleArena(scene);
                EditorSceneManager.MarkSceneDirty(scene);
                EditorSceneManager.SaveScene(scene);
            }
            finally { EditorSceneManager.CloseScene(scene, true); }
        }

        /// <summary>生成带透明背景的表现精灵，并保存为场景可引用的 Prefab。</summary>
        private static SpriteRenderer MakeSpritePrefab(string folder, string name, int width, int height, bool capsule)
        {
            string imagePath = $"{folder}/{name}.png";
            var texture = new Texture2D(width, height, TextureFormat.RGBA32, false);
            float radius = width / 2f - 1;
            for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                float dx = x + .5f - width / 2f;
                float dy = y + .5f - Mathf.Clamp(y + .5f, radius, height - radius);
                texture.SetPixel(x, y, dx * dx + dy * dy <= radius * radius ? Color.white : Color.clear);
            }
            texture.Apply();
            File.WriteAllBytes(imagePath, texture.EncodeToPNG());
            Object.DestroyImmediate(texture);
            AssetDatabase.ImportAsset(imagePath);
            var importer = (TextureImporter)AssetImporter.GetAtPath(imagePath);
            importer.textureType = TextureImporterType.Sprite;
            importer.spritePixelsPerUnit = 64;
            importer.alphaIsTransparency = true;
            importer.SaveAndReimport();

            var root = new GameObject(name, typeof(SpriteRenderer));
            var renderer = root.GetComponent<SpriteRenderer>();
            renderer.sprite = AssetDatabase.LoadAssetAtPath<Sprite>(imagePath);
            renderer.sortingOrder = capsule ? 3 : 4;
            if (capsule)
                renderer.spriteSortPoint = SpriteSortPoint.Pivot;
            var saved = PrefabUtility.SaveAsPrefabAsset(root, $"{folder}/{name}.prefab");
            Object.DestroyImmediate(root);
            return saved.GetComponent<SpriteRenderer>();
        }

        /// <summary>绘制一条竞技场网格参考线。</summary>
        private static void Line(Transform parent, float x, float y, float width, float height)
        {
            var line = Child(parent, "Grid");
            var renderer = line.AddComponent<LineRenderer>();
            renderer.useWorldSpace = false;
            renderer.positionCount = 2;
            renderer.startWidth = renderer.endWidth = Mathf.Min(width, height);
            renderer.startColor = renderer.endColor = new Color(.14f, .21f, .28f);
            renderer.sharedMaterial = new Material(Shader.Find("Sprites/Default"));
            line.transform.localPosition = new Vector3(x, y, 0);
            renderer.SetPosition(0, width > height ? Vector3.left * width / 2 : Vector3.down * height / 2);
            renderer.SetPosition(1, width > height ? Vector3.right * width / 2 : Vector3.up * height / 2);
        }

        /// <summary>创建保持父节点局部坐标的子节点。</summary>
        private static GameObject Child(Transform parent, string name)
        {
            var child = new GameObject(name);
            child.transform.SetParent(parent, false);
            return child;
        }

        /// <summary>按参考画布锚点和尺寸创建一个控件节点。</summary>
        private static RectTransform Rect(Transform parent, string name, Vector2 anchor,
            float x, float y, float width, float height)
        {
            var rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
            rect.SetParent(parent, false);
            rect.anchorMin = rect.anchorMax = anchor;
            rect.anchoredPosition = new Vector2(x, y);
            rect.sizeDelta = new Vector2(width, height);
            return rect;
        }

        /// <summary>创建一个用于战斗 HUD 的文本组件。</summary>
        private static Text Label(Transform parent, string name, Vector2 anchor,
            float x, float y, float width, float height, int size, string value)
        {
            var text = Rect(parent, name, anchor, x, y, width, height).gameObject.AddComponent<Text>();
            text.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            text.color = Color.white;
            text.fontSize = size;
            text.raycastTarget = false;
            text.alignment = TextAnchor.MiddleCenter;
            text.text = value;
            return text;
        }

        /// <summary>写入现有视图的 Inspector 引用。</summary>
        private static void Set(SerializedObject target, string name, Object value)
            => target.FindProperty(name).objectReferenceValue = value;
    }
}
