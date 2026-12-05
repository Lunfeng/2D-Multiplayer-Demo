using System;
using Game.Battle.Core;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Game.Client
{
    public sealed class BattleInputSampler : IDisposable
    {
        private InputActionAsset _asset;
        private InputActionMap _gameplay;
        private InputAction _move, _aim, _fire, _usePickup;
        private bool _shot, _use;

        public void Read(bool enabled)
        {
            if (!enabled)
            {
                _gameplay?.Disable();
                Clear();
                return;
            }
            if (_asset == null)
            {
                // 每个采样器使用自己的 Action Asset 实例，启停动作映射时不会修改共享资源。
                _asset = UnityEngine.Object.Instantiate(Resources.Load<InputActionAsset>("Gameplay"));
                _gameplay = _asset.FindActionMap("Gameplay", true);
                _move = _gameplay.FindAction("Move", true);
                _aim = _gameplay.FindAction("Aim", true);
                _fire = _gameplay.FindAction("Fire", true);
                _usePickup = _gameplay.FindAction("UsePickup", true);
                _fire.performed += PressFire;
                _usePickup.performed += PressUse;
            }
            if (!_gameplay.enabled)
                _gameplay.Enable();
        }

        // 缓存两次逻辑采样之间的按下事件。长按开火另由采样时的 IsPressed 提供。
        private void PressFire(InputAction.CallbackContext _) => _shot = true;
        private void PressUse(InputAction.CallbackContext _) => _use = true;

        public FrameInput Sample(Camera camera, FixVec2 feet)
        {
            var move = _move.ReadValue<Vector2>();
            var point = camera.ScreenToWorldPoint(_aim.ReadValue<Vector2>());
            float aimX = point.x - (float)((double)feet.XRaw / FixedMath.One);
            float aimY = point.y - (float)((double)feet.YRaw / FixedMath.One);
            // 把鼠标相对角色脚底的方向量化为协议允许的整数范围。
            float scale = Mathf.Max(Mathf.Abs(aimX), Mathf.Abs(aimY));
            short horizontal = scale > 0.0001f ? (short)Mathf.RoundToInt(aimX / scale * 32767) : (short)0;
            short vertical = scale > 0.0001f ? (short)Mathf.RoundToInt(aimY / scale * 32767) : (short)0;
            var fire = (_shot ? FireButtons.Pressed : FireButtons.None) |
                (_fire.IsPressed() ? FireButtons.Held : FireButtons.None);
            return new FrameInput((sbyte)Mathf.RoundToInt(move.x), (sbyte)Mathf.RoundToInt(move.y),
                horizontal, vertical, fire, _use);
        }

        public void Clear() => _shot = _use = false;

        public void Dispose()
        {
            Read(false);
            if (_asset == null)
                return;
            _fire.performed -= PressFire;
            _usePickup.performed -= PressUse;
            UnityEngine.Object.Destroy(_asset);
            _asset = null;
            _gameplay = null;
        }
    }
}
