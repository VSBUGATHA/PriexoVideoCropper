using System;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using PriexoVideoCropper.SetupCommon;

namespace PriexoVideoCropper.Uninstall
{
    public static class UninstallerProgram
    {
        private const string UninstallRegKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\PriexoVideoCropper";

        [STAThread]
        public static int Main(string[] args)
        {
            bool silent = false;
            if (args != null)
            {
                foreach (string a in args)
                {
                    if (string.Equals(a, "/SILENT", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(a, "/S", StringComparison.OrdinalIgnoreCase))
                    {
                        silent = true;
                    }
                }
            }

            string installDir = AppDomain.CurrentDomain.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar);
            if (silent)
            {
                PerformUninstall(installDir, removeUserSettings: false);
                return 0;
            }

            var app = new Application();
            app.ShutdownMode = ShutdownMode.OnMainWindowClose;
            app.Run(new UninstallWindow(installDir));
            return 0;
        }

        public static void PerformUninstall(string installDir, bool removeUserSettings)
        {
            foreach (var p in Process.GetProcessesByName("PriexoVideoCropper"))
            {
                try { p.Kill(); p.WaitForExit(3000); } catch { }
            }

            try
            {
                string desktopLnk = ShortcutHelper.DesktopShortcutPath();
                if (File.Exists(desktopLnk)) File.Delete(desktopLnk);
                string legacyDesktop = ShortcutHelper.LegacyDesktopShortcutPath();
                if (File.Exists(legacyDesktop)) File.Delete(legacyDesktop);
            }
            catch { }

            try
            {
                string smDir = ShortcutHelper.StartMenuFolderPath();
                if (Directory.Exists(smDir)) Directory.Delete(smDir, true);
                string legacySm = ShortcutHelper.LegacyStartMenuFolderPath();
                if (Directory.Exists(legacySm)) Directory.Delete(legacySm, true);
            }
            catch { }

            try
            {
                Registry.CurrentUser.DeleteSubKeyTree(UninstallRegKey, throwOnMissingSubKey: false);
            }
            catch { }

            if (removeUserSettings)
            {
                try
                {
                    string userDir = Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                        "PriexoVideoCropper");
                    if (Directory.Exists(userDir)) Directory.Delete(userDir, true);
                }
                catch { }
            }

            // Delete files inside installDir except running Uninstall.exe, then schedule self-delete
            if (Directory.Exists(installDir))
            {
                string selfExe = Process.GetCurrentProcess().MainModule.FileName;
                foreach (string file in Directory.GetFiles(installDir, "*", SearchOption.AllDirectories))
                {
                    if (string.Equals(file, selfExe, StringComparison.OrdinalIgnoreCase)) continue;
                    try { File.Delete(file); } catch { }
                }
                foreach (string sub in Directory.GetDirectories(installDir))
                {
                    try { Directory.Delete(sub, true); } catch { }
                }

                try
                {
                    string cmdArgs = string.Format("/c ping 127.0.0.1 -n 3 > nul & rmdir /s /q \"{0}\"", installDir);
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = "cmd.exe",
                        Arguments = cmdArgs,
                        WindowStyle = ProcessWindowStyle.Hidden,
                        CreateNoWindow = true,
                        UseShellExecute = false
                    });
                }
                catch { }
            }
        }
    }

    internal sealed class UninstallWindow : Window
    {
        public UninstallWindow(string installDir)
        {
            Title = "Uninstall Priexo Video Cropper, Compressor, Trimmer and Joiner";
            Width = 500;
            SizeToContent = SizeToContent.Height;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            ResizeMode = ResizeMode.NoResize;
            Background = new SolidColorBrush(Color.FromRgb(13, 15, 22));
            Foreground = new SolidColorBrush(Color.FromRgb(244, 246, 251));

            var stack = new StackPanel { Margin = new Thickness(20) };
            stack.Children.Add(new TextBlock
            {
                Text = "Uninstall Priexo Video Cropper, Compressor, Trimmer and Joiner",
                FontSize = 16,
                FontWeight = FontWeights.Bold,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 8)
            });
            stack.Children.Add(new TextBlock
            {
                Text = "This will remove Priexo Video Cropper, Compressor, Trimmer and Joiner, its shortcuts, and bundled FFmpeg from:\n" + installDir,
                Foreground = new SolidColorBrush(Color.FromRgb(152, 162, 184)),
                FontSize = 12.5,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 12)
            });

            var chkSettings = new CheckBox
            {
                Content = "Also remove saved FFmpeg settings",
                Foreground = Foreground,
                FontSize = 12.5,
                Margin = new Thickness(0, 0, 0, 16)
            };
            stack.Children.Add(chkSettings);

            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var btnCancel = new Button { Content = "Cancel", Padding = new Thickness(14, 6, 14, 6), Margin = new Thickness(0, 0, 8, 0) };
            btnCancel.Click += (s, e) => Close();

            var btnRemove = new Button
            {
                Content = "Uninstall",
                Padding = new Thickness(14, 6, 14, 6),
                Background = new SolidColorBrush(Color.FromRgb(239, 68, 68)),
                Foreground = Foreground,
                FontWeight = FontWeights.SemiBold
            };
            btnRemove.Click += (s, e) =>
            {
                UninstallerProgram.PerformUninstall(installDir, chkSettings.IsChecked == true);
                MessageBox.Show(this, "Priexo Video Cropper, Compressor, Trimmer and Joiner has been uninstalled.", "Uninstall Complete", MessageBoxButton.OK, MessageBoxImage.Information);
                Close();
            };

            row.Children.Add(btnCancel);
            row.Children.Add(btnRemove);
            stack.Children.Add(row);
            Content = stack;
        }
    }
}
