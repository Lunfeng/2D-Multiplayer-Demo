using UnityEngine;
using UnityEngine.UI;

namespace Game.Client
{
    /// <summary>为演示界面的文字应用本机可用的中文字体。</summary>
    public sealed class DemoFont : MonoBehaviour
    {
        private static Font _font;
        /// <summary>为启动页面中的 uGUI 文本设置支持中文的字体。</summary>
        private void Awake()
        {
            if (_font == null)
                _font = Font.CreateDynamicFontFromOSFont(new[] { "Noto Sans SC", "Microsoft YaHei", "DengXian", "Arial" }, 32);
            foreach (var text in GetComponentsInChildren<Text>(true))
                text.font = _font;
        }
    }
}
