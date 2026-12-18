using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace PinTick
{
    internal sealed partial class BoardWindow
    {
        private ContextMenu integrationMenu;
        private PluginPaths pluginPaths = new PluginPaths();
        private string instanceName;
        private Thread taskListener;
        private readonly Dictionary<string, string> pluginFailures = new Dictionary<string, string>();
        private bool syncingPlugins;
        private int pluginEdits;

        internal async Task UpdateInstalledPlugins(bool restarted)
        {
            if (syncingPlugins || pluginEdits != 0 || exitRequested) return;
            var status = Find<TextBlock>("UpdateStatus");
            var panel = Find<Border>("UpdatePanel");
            if (!LocalPlugin.Active(store.Root))
            {
                if (!restarted)
                {
                    status.Text = "当前已是最新正式版。";
                    updateNotice.Start();
                }
                return;
            }
            syncingPlugins = true;
            updateNotice.Stop();
            panel.Visibility = Visibility.Visible;
            status.Text = "正在检查已安装的 AI 插件…";
            pluginFailures.Clear();
            int updated = 0;
            try
            {
                foreach (string id in LocalPlugin.Providers)
                {
                    if (exitRequested) return;
                    if (!File.Exists(Path.Combine(store.Root, id, "enabled"))) continue;
                    try
                    {
                        bool changed = await Task.Run(() => id == "codex"
                            ? new CodexInstaller(store.Root).UpdateInstalled()
                            : new LocalPlugin(store.Root, id, pluginPaths).UpdateInstalled());
                        if (changed) updated++;
                    }
                    catch (Exception error)
                    {
                        pluginFailures[id] = ShortError(error);
                    }
                }
            }
            finally { syncingPlugins = false; }
            if (exitRequested || panel.Visibility != Visibility.Visible) return;
            status.Text = pluginFailures.Count > 0 ? "部分插件更新失败，请在「AI集成」中重试。" :
                updated > 0 ? "AI 插件已更新，重启对应客户端后生效。" :
                restarted ? "PinTick 已更新。" : "当前已是最新正式版。";
            updateNotice.Start();
        }

        private static string ShortError(Exception error)
        {
            return error.Message.Length <= 90 ? error.Message : error.Message.Substring(0, 89) + "…";
        }

        internal void InitializeIntegration(string name)
        {
            instanceName = name;
            if (name == null || !LocalPlugin.Active(store.Root) ||
                (taskListener != null && taskListener.IsAlive)) return;
            taskListener = new Thread(() => PinTickMcp.Listen(name, this)) { IsBackground = true, Name = "PinTick tasks" };
            taskListener.Start();
        }

        private void ShowIntegrations(Button anchor)
        {
            if (syncingPlugins || updateRequest != null) return;
            if (integrationMenu == null) integrationMenu = CreateIntegrations(anchor);
            integrationMenu.IsOpen = true;
        }

        private ContextMenu CreateIntegrations(Button anchor)
        {
            var menu = BoardMenus.Create(board.Resources, anchor, PlacementMode.Bottom);
            AddIntegration(menu, "codex", "GPT", "Codex");
            AddIntegration(menu, "claude", "Claude", "Desktop / Code");
            AddIntegration(menu, "deepseek", "DeepSeek", "Harness");
            AddIntegration(menu, "gemini", "Gemini",
                File.Exists(Path.Combine(pluginPaths.Home, ".gemini", "settings.json")) ? "Antigravity / CLI" : "Antigravity");
            menu.Opened += (sender, e) =>
            {
                foreach (MenuItem row in menu.Items) RunIntegration(row, false);
            };
            return menu;
        }

        private void AddIntegration(ContextMenu menu, string id, string model, string client)
        {
            var row = new MenuItem {
                Header = model, Icon = client, CommandParameter = id,
                StaysOpenOnClick = true, InputGestureText = "检测中…",
                Template = (ControlTemplate)board.Resources["IntegrationRow"]
            };
            menu.Items.Add(row);
            MouseButtonGuard(row);
            row.Click += (sender, e) => RunIntegration(row, true);
        }

        private static void MouseButtonGuard(MenuItem row)
        {
            System.Windows.Input.MouseButtonEventHandler guard = (sender, e) =>
            {
                var action = row.Template.FindName("Action", row) as Border;
                if (action == null || !action.IsMouseOver) e.Handled = true;
            };
            row.PreviewMouseLeftButtonDown += guard;
            row.PreviewMouseLeftButtonUp += guard;
        }

        private async void RunIntegration(MenuItem row, bool clicked)
        {
            if (!row.IsEnabled || syncingPlugins || updateRequest != null) return;
            string id = row.CommandParameter as string ?? "codex";
            string previous = row.InputGestureText;
            bool remove = clicked && previous == "卸载插件";
            bool update = clicked && previous == "更新插件";
            string path = store.Root;
            string failure;
            if (!clicked && pluginFailures.TryGetValue(id, out failure) && File.Exists(Path.Combine(path, id, "enabled")))
            {
                row.InputGestureText = "更新插件";
                row.Tag = "更新失败，点击重试。" + failure;
                return;
            }
            if (clicked) pluginEdits++;
            row.IsEnabled = false;
            row.Tag = null;
            row.InputGestureText = !clicked ? "检测中…" : remove ? "卸载中…" : update ? "更新中…" : "安装中…";
            try
            {
                string clients = "Codex";
                row.InputGestureText = await Task.Run(() =>
                {
                    if (id == "codex")
                    {
                        var installer = new CodexInstaller(path);
                        if (!clicked) return installer.NeedsUpdate() ? "更新插件" :
                            installer.Installed() ? "卸载插件" : "安装插件";
                        if (remove) installer.Uninstall();
                        else installer.Install();
                    }
                    else
                    {
                        var installer = new LocalPlugin(path, id, pluginPaths);
                        if (!clicked) return installer.Action();
                        if (remove) installer.Uninstall();
                        else installer.Install();
                        clients = installer.Clients;
                    }
                    return remove ? "安装插件" : "卸载插件";
                });
                if (clicked) pluginFailures.Remove(id);
                if (row.InputGestureText == "卸载插件") InitializeIntegration(instanceName);
                if (clicked) row.Tag = remove ? "已卸载，待办已保留。" :
                    (update ? "已更新" : "已安装") + (id == "codex" ? "，在 Codex 新对话中使用。" :
                    "，请重启" + (clients.Contains("、") ? "对应客户端" : " " + clients + " ") + "后使用。");
            }
            catch (Exception error)
            {
                row.InputGestureText = clicked ? previous :
                    File.Exists(Path.Combine(path, id, "enabled")) ? "卸载插件" : "安装插件";
                row.Tag = ShortError(error);
                if (update) pluginFailures[id] = (string)row.Tag;
            }
            finally
            {
                if (clicked) pluginEdits--;
                row.IsEnabled = true;
            }
        }
    }
}
