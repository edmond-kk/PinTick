using System;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Shapes;

namespace PinTick
{
    internal static class BoardMenus
    {
        public static void Load(ResourceDictionary theme)
        {
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Menus.xaml"))
                theme.MergedDictionaries.Add((ResourceDictionary)XamlReader.Load(stream));
        }

        public static ContextMenu Create(ResourceDictionary theme, FrameworkElement anchor, PlacementMode placement)
        {
            var menu = new ContextMenu
            {
                PlacementTarget = anchor,
                Placement = placement,
                Style = (Style)theme["PopupMenu"]
            };
            menu.Resources.MergedDictionaries.Add(theme);
            return menu;
        }

        public static MenuItem Item(string header, string glyph)
        {
            var icon = new Path { Width = 16, Height = 16 };
            icon.SetResourceReference(Path.StyleProperty, "Icon");
            icon.SetResourceReference(Path.DataProperty, glyph);
            return new MenuItem { Header = header, Icon = icon };
        }

        public static void AttachEditor(ResourceDictionary theme, TextBox editor)
        {
            if (editor.ContextMenu != null)
                return;
            var menu = Create(theme, editor, PlacementMode.MousePoint);
            EditCommand(menu, editor, "撤销", ApplicationCommands.Undo, "Ctrl+Z");
            EditCommand(menu, editor, "重做", ApplicationCommands.Redo, "Ctrl+Y");
            menu.Items.Add(new Separator());
            EditCommand(menu, editor, "剪切", ApplicationCommands.Cut, "Ctrl+X");
            EditCommand(menu, editor, "复制", ApplicationCommands.Copy, "Ctrl+C");
            EditCommand(menu, editor, "粘贴", ApplicationCommands.Paste, "Ctrl+V");
            menu.Items.Add(new Separator());
            EditCommand(menu, editor, "全选", ApplicationCommands.SelectAll, "Ctrl+A");
            editor.ContextMenu = menu;
        }

        private static void EditCommand(ContextMenu menu, TextBox editor, string name, RoutedCommand command, string keys)
        {
            var item = new MenuItem { Header = name, InputGestureText = keys };
            // Query clipboard-dependent commands only while the editor menu is open.
            menu.Opened += (sender, e) =>
            {
                try { item.IsEnabled = command.CanExecute(null, editor); }
                catch (UnauthorizedAccessException) { item.IsEnabled = false; }
                catch (ExternalException) { item.IsEnabled = false; }
            };
            item.Click += (sender, e) => command.Execute(null, editor);
            menu.Items.Add(item);
        }
    }
}
