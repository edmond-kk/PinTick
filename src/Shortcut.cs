using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;

namespace PinTick
{
    internal sealed partial class BoardWindow
    {
        private const int NoShortcut = -1, Oem3 = 0xC0;
        private const int HotkeyMessage = 0x0312, NoRepeat = 0x4000;
        private IntPtr shortcutWindow;
        private int registeredId, passId;
        private bool clickThrough;

        [DllImport("user32.dll", EntryPoint = "GetWindowLongW", SetLastError = true)]
        private static extern int GetWindowLong(IntPtr hwnd, int index);

        [DllImport("user32.dll", EntryPoint = "SetWindowLongW", SetLastError = true)]
        private static extern int SetWindowLong(IntPtr hwnd, int index, int value);

        [DllImport("user32.dll")]
        private static extern bool RegisterHotKey(IntPtr window, int id, int modifiers, int key);

        [DllImport("user32.dll")]
        private static extern bool UnregisterHotKey(IntPtr window, int id);

        private void InitializeShortcut(HwndSource source)
        {
            shortcutWindow = source.Handle;
            source.AddHook(HandleGlobalShortcut);
            Closed += (sender, e) =>
            {
                if (registeredId != 0)
                    UnregisterHotKey(shortcutWindow, registeredId);
                if (passId != 0)
                    UnregisterHotKey(shortcutWindow, passId);
                shortcutWindow = IntPtr.Zero;
            };
            ApplyShortcut(state.ToggleShortcut, false);
            ApplyShortcut(state.PassShortcut, false, true);
        }

        private static bool ValidCombination(int code)
        {
            int key = code & 255;
            var mods = (ModifierKeys)(code >> 8);
            if (mods <= 0 || (int)mods > 7 || mods == ModifierKeys.Shift)
                return false;
            if (key == Oem3)
                return true;
            if (key >= 0x70 && key <= 0x7A)
                return !(key == 0x73 && mods.HasFlag(ModifierKeys.Alt));
            // Keep ordinary editing shortcuts and the board's own shortcuts available.
            return mods != ModifierKeys.Control && mods != ModifierKeys.Alt &&
                   !(mods == (ModifierKeys.Control | ModifierKeys.Shift) && key == 'P') &&
                   ((key >= 'A' && key <= 'Z') || (key >= '0' && key <= '9'));
        }

        private int ReserveDefault(int code, int reserved)
        {
            if (shortcutWindow == IntPtr.Zero) return 0;
            if (code == state.ToggleShortcut && registeredId != 0) return registeredId;
            if (code == state.PassShortcut && passId != 0) return passId;
            int id = Enumerable.Range(1, 4).First(i => i != registeredId && i != passId && i != reserved);
            return RegisterHotKey(shortcutWindow, id, (code >> 8) | NoRepeat, code & 255) ? id : -1;
        }

        private string ResetShortcuts()
        {
            // Reuse either existing binding, including when the two shortcuts were swapped.
            int hide = ReserveDefault(MemoState.DefaultShortcut, 0);
            int pass = ReserveDefault(MemoState.DefaultPassShortcut, hide);
            bool available = hide >= 0 && pass >= 0;
            bool saved = available && ((state.ToggleShortcut == MemoState.DefaultShortcut &&
                state.PassShortcut == MemoState.DefaultPassShortcut) ||
                Save(tasks.ToList(), Topmost, state.BackgroundOpacity, state.AccentColor,
                     MemoState.DefaultShortcut, MemoState.DefaultPassShortcut));
            if (!saved)
            {
                foreach (int id in new[] { hide, pass })
                    if (id > 0 && id != registeredId && id != passId) UnregisterHotKey(shortcutWindow, id);
                return available ? "快捷键保存失败，已保留原设置。" : "默认快捷键被占用，已保留原快捷键。";
            }
            foreach (int id in new[] { registeredId, passId })
                if (id > 0 && id != hide && id != pass) UnregisterHotKey(shortcutWindow, id);
            registeredId = hide;
            passId = pass;
            return null;
        }

        private bool ApplyShortcut(int code, bool persist, bool pass = false)
        {
            int currentId = pass ? passId : registeredId;
            int currentCode = pass ? state.PassShortcut : state.ToggleShortcut;
            if (persist && code == currentCode && (code == NoShortcut || currentId != 0))
                return true;
            int nextId = 0;
            if (code != NoShortcut)
            {
                // Keep the old combination until both registration and the disk write succeed.
                nextId = Enumerable.Range(1, 4).First(i => i != registeredId && i != passId);
                bool duplicate = code == (pass ? state.ToggleShortcut : state.PassShortcut) && (persist || pass);
                if (duplicate || !ValidCombination(code) ||
                    !RegisterHotKey(shortcutWindow, nextId, (code >> 8) | NoRepeat, code & 255))
                {
                    string message = duplicate ? "隐藏和穿透不能使用同一快捷键" :
                        (pass ? "穿透" : "隐藏") + "快捷键已被占用或不可用，请换一组";
                    if (preferencesWindow != null)
                        preferencesWindow.ShowShortcutError(message);
                    else
                    {
                        var status = Find<TextBlock>("Status");
                        status.Text = message;
                        status.Visibility = Visibility.Visible;
                    }
                    return false;
                }
            }
            if (persist && !Save(tasks.ToList(), Topmost, state.BackgroundOpacity, state.AccentColor,
                                 pass ? state.ToggleShortcut : code, pass ? code : state.PassShortcut))
            {
                if (nextId != 0)
                    UnregisterHotKey(shortcutWindow, nextId);
                if (preferencesWindow != null)
                    preferencesWindow.ShowShortcutError("保存失败，请检查本地数据目录");
                return false;
            }
            if (currentId != 0)
                UnregisterHotKey(shortcutWindow, currentId);
            if (pass) passId = nextId;
            else registeredId = nextId;
            return true;
        }

        private IntPtr HandleGlobalShortcut(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (message != HotkeyMessage || wParam == IntPtr.Zero) return IntPtr.Zero;
            bool pass = wParam.ToInt32() == passId;
            if (pass || wParam.ToInt32() == registeredId)
            {
                handled = true;
                if (preferencesWindow != null)
                    preferencesWindow.RegisteredShortcutPressed(pass);
                else if (pass)
                {
                    if (IsVisible && IsEnabled && palette == null && draftPhoto == null && dragItem == null &&
                        !exitRequested && (clickThrough || FinishInput()))
                        SetClickThrough(!clickThrough);
                }
                else
                    ToggleBoard();
            }
            return IntPtr.Zero;
        }

        private void SetClickThrough(bool enabled)
        {
            if (clickThrough == enabled || shortcutWindow == IntPtr.Zero) return;
            // AllowsTransparency already makes the board layered. Change only WS_EX_TRANSPARENT.
            const int extendedStyle = -20, transparent = 0x20;
            int style = GetWindowLong(shortcutWindow, extendedStyle);
            int next = enabled ? style | transparent : style & ~transparent;
            if (style == 0 || (style != next && SetWindowLong(shortcutWindow, extendedStyle, next) == 0))
            {
                var status = Find<TextBlock>("Status");
                status.Text = "无法切换鼠标穿透，请重新打开 PinTick";
                status.Visibility = Visibility.Visible;
                return;
            }
            clickThrough = enabled;
            UpdateHover();
            if (trayIcon != null)
                trayIcon.Text = enabled ? "PinTick · 鼠标穿透中，单击恢复操作" : Title;
        }

        private void ToggleBoard()
        {
            if (!IsEnabled || palette != null || draftPhoto != null || dragItem != null || trayIcon == null || exitRequested)
                return;
            if (IsVisible)
                MinimizeToTray();
            else
                RestoreBoard();
        }

        private string ShortcutLabel(bool pass)
        {
            int code = pass ? state.PassShortcut : state.ToggleShortcut;
            string label = "已停用";
            if (code > 0)
            {
                int vk = code & 255;
                string key = vk == Oem3 ? "`" : (vk >= '0' && vk <= '9' ? ((char)vk).ToString() :
                    KeyInterop.KeyFromVirtualKey(vk).ToString());
                label = ValidCombination(code)
                    ? new ModifierKeysConverter().ConvertToInvariantString((ModifierKeys)(code >> 8)) + "+" + key
                    : "不可用";
                if ((pass ? passId : registeredId) == 0 && ValidCombination(code))
                    label += "（不可用）";
            }
            return label;
        }
    }
}
