using UnityEngine;

namespace Game.Client
{
    /// <summary>深色竞技主题。座位编号沿用联机约定，页面、比分和角色使用同一套队色。</summary>
    public static class CompetitionTheme
    {
        public const string BlueTeam = "蓝队";
        public const string RedTeam = "红队";
        public static readonly Color Background = new Color32(17, 29, 42, 255);
        public static readonly Color Panel = new Color32(23, 38, 53, 255);
        public static readonly Color Inset = new Color32(14, 25, 37, 255);
        public static readonly Color Border = new Color32(52, 73, 91, 255);
        public static readonly Color Text = new Color32(243, 248, 250, 255);
        public static readonly Color Muted = new Color32(181, 196, 209, 255);
        public static readonly Color Accent = new Color32(204, 242, 126, 255);
        public static readonly Color AccentInk = new Color32(23, 32, 9, 255);
        public static readonly Color Blue = new Color32(105, 185, 255, 255);
        public static readonly Color Red = new Color32(255, 114, 123, 255);

        /// <summary>主按钮禁用时仍用高对比文字提示当前可执行的操作。</summary>
        public static Color PrimaryLabelColor(bool interactable) => interactable ? AccentInk : Text;

        /// <summary>根据联机座位归属返回角色与座位共用的队色。</summary>
        public static Color TeamColor(int seat) => seat < 3 ? Blue : Red;

        /// <summary>根据已入座玩家的座位返回界面中的队名。</summary>
        public static string TeamName(int seat) => seat < 3 ? BlueTeam : RedTeam;
    }
}
