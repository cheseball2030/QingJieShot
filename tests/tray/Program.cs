using System.Reflection;
using CommandAShot.Windows;

internal static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        using var menu = new TrayMenu();
        foreach (string name in new[] { "截图", "截图翻译", "提取文字", "-", "取消滚动长截图", "关闭所有贴图",
            "暂停快捷键", "开机自启", "-", "设置…", "OpenRouter 云端 OCR…", "清空剪贴板", "快捷键说明", "-", "退出" })
        {
            if (name == "-") { menu.Items.Add(new ToolStripSeparator()); continue; }
            menu.Items.Add(new ToolStripMenuItem(name)
            {
                Checked = name is "开机自启" or "OpenRouter 云端 OCR…",
                ShortcutKeyDisplayString = name switch
                {
                    "截图" => "Alt+A", "截图翻译" => "Alt+A  F", "提取文字" => "Alt+A  T", _ => ""
                }
            });
        }
        _ = menu.Handle;
        if (args.Length == 1) Directory.CreateDirectory(args[0]);
        foreach (int dpi in new[] { 96, 120, 144, 192, 96 })
        foreach (bool dark in new[] { false, true })
        {
            menu.Items[4].Available = menu.Items[5].Available = dark;
            menu.Prepare(dark, dpi);
            menu.PerformLayout();
            menu.Items[0].Select();
            var move = typeof(TrayMenu).GetMethod("ProcessArrowKey", BindingFlags.NonPublic | BindingFlags.Instance)!;
            move.Invoke(menu, new object[] { Keys.Down });
            if (!menu.Items[1].Selected) throw new InvalidOperationException("键盘无法选择翻译");
            int bottom = menu.Items[0].Bounds.Top;
            foreach (ToolStripItem item in menu.Items)
            {
                if (!item.Available) continue;
                if (!menu.ClientRectangle.Contains(item.Bounds) || item.Bounds.Top != bottom)
                    throw new InvalidOperationException($"错位或裁切 {dpi} {item.Text} {item.Bounds} {menu.Size}");
                bottom = item.Bounds.Bottom;
            }
            using var image = new Bitmap(menu.Width, menu.Height);
            menu.DrawToBitmap(image, menu.ClientRectangle);
            foreach (ToolStripItem item in menu.Items)
            {
                if (item is not ToolStripMenuItem || !item.Available) continue;
                var rect = item.Bounds;
                int ink = 0;
                for (int y = rect.Top; y < rect.Bottom; ++y)
                for (int x = 50*dpi/96; x < 80*dpi/96; ++x)
                    if (Math.Abs(image.GetPixel(x, y).GetBrightness() - image.GetPixel(1, y).GetBrightness()) > .25) ink++;
                if (ink < 12) throw new InvalidOperationException("菜单文字不可见 " + item.Text);
            }
            string style = dark ? "dark" : "light";
            if (args.Length == 1)
                image.Save(Path.Combine(args[0], $"{style}-{dpi}.png"), System.Drawing.Imaging.ImageFormat.Png);
            Console.WriteLine($"OK {style} {dpi} dpi {menu.Width}×{menu.Height}");
        }
    }
}
