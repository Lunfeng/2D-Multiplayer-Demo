using UnityEngine;
using UnityEngine.UI;

namespace Game.Client
{
    public sealed class DemoFont : MonoBehaviour
    {
        private static Font _font;
        private void Awake()
        {
            if (_font == null)
                _font = Font.CreateDynamicFontFromOSFont(new[] { "Noto Sans SC", "Microsoft YaHei", "DengXian", "Arial" }, 32);
            foreach (var text in GetComponentsInChildren<Text>(true))
                text.font = _font;
        }
    }
}
