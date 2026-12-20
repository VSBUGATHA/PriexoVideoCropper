using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Security.Principal;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using PriexoVideoCropper.SetupCommon;

namespace PriexoVideoCropper.Setup
{
    public static class SetupProgram
    {
        public const string AppName = "Priexo Video Cropper, Compressor, Trimmer and Joiner";
        public const string InstallFolderName = "Priexo Video Cropper";
        public const string AppVersion = "1.1.0";
        public const string Publisher = "Priexo";
        public const string UninstallRegKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\PriexoVideoCropper";
        public const string PayloadResourceName = "PriexoVideoCropper.Setup.payload.zip";

        [STAThread]
        public static int Main(string[] args)
        {
            bool silent = false;
            string customDir = null;
            if (args != null)
            {
                foreach (string a in args)
                {
                    if (string.Equals(a, "/SILENT", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(a, "/S", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(a, "--silent", StringComparison.OrdinalIgnoreCase))
                    {
                        silent = true;
                    }
                    else if (a.StartsWith("/D=", StringComparison.OrdinalIgnoreCase))
                    {
                        customDir = a.Substring(3).Trim('"');
                    }
                }
            }

            string defaultDir = !string.IsNullOrWhiteSpace(customDir)
                ? customDir
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", InstallFolderName);

            if (silent)
            {
                try
                {
                    InstallCore(defaultDir, createDesktop: true, createStartMenu: true, registerUninstall: true, progress: null);
                    return 0;
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine("Setup failed: " + ex.Message);
                    return 1;
                }
            }

            var app = new Application();
            app.ShutdownMode = ShutdownMode.OnMainWindowClose;
            app.Run(new SetupWindow(defaultDir));
            return 0;
        }

        public static void InstallCore(
            string installDir,
            bool createDesktop,
            bool createStartMenu,
            bool registerUninstall,
            Action<double, string> progress)
        {
            Directory.CreateDirectory(installDir);

            // Kill running instance if updating in-place
            foreach (var p in Process.GetProcessesByName("PriexoVideoCropper"))
            {
                try
                {
                    if (p.MainModule != null &&
                        p.MainModule.FileName.StartsWith(installDir, StringComparison.OrdinalIgnoreCase))
                    {
                        p.Kill();
                        p.WaitForExit(3000);
                    }
                }
                catch { }
            }

            Assembly asm = Assembly.GetExecutingAssembly();
            using (Stream resStream = asm.GetManifestResourceStream(PayloadResourceName))
            {
                if (resStream == null)
                    throw new InvalidOperationException("Embedded installer payload was not found.");

                using (var archive = new ZipArchive(resStream, ZipArchiveMode.Read))
                {
                    int total = Math.Max(1, archive.Entries.Count);
                    int done = 0;
                    string fullDestRoot = Path.GetFullPath(installDir).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;

                    foreach (ZipArchiveEntry entry in archive.Entries)
                    {
                        done++;
                        if (string.IsNullOrEmpty(entry.Name))
                        {
                            string dirOnly = Path.Combine(installDir, entry.FullName);
                            Directory.CreateDirectory(dirOnly);
                            continue;
                        }

                        string targetPath = Path.GetFullPath(Path.Combine(installDir, entry.FullName));
                        if (!targetPath.StartsWith(fullDestRoot, StringComparison.OrdinalIgnoreCase))
                            throw new InvalidOperationException("Unsafe archive path: " + entry.FullName);

                        string parent = Path.GetDirectoryName(targetPath);
                        if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);

                        if (progress != null)
                            progress(done * 85.0 / total, "Extracting " + entry.FullName + "...");

                        entry.ExtractToFile(targetPath, overwrite: true);
                    }
                }
            }

            string exePath = Path.Combine(installDir, "PriexoVideoCropper.exe");
            string iconPath = Path.Combine(installDir, "PriexoVideoCropper.ico");
            string uninstallPath = Path.Combine(installDir, "Uninstall.exe");

            if (progress != null) progress(90, "Creating shortcuts...");
            // Clean up legacy shortcuts when upgrading from v1.0.0
            try
            {
                string legacyDesktop = ShortcutHelper.LegacyDesktopShortcutPath();
                if (File.Exists(legacyDesktop)) File.Delete(legacyDesktop);
                string legacySm = ShortcutHelper.LegacyStartMenuFolderPath();
                if (Directory.Exists(legacySm)) Directory.Delete(legacySm, true);
            }
            catch { }

            if (createDesktop)
            {
                ShortcutHelper.CreateShortcut(
                    ShortcutHelper.DesktopShortcutPath(),
                    exePath,
                    iconPath,
                    AppName + " — Crop, Compress, Trim & Lossless Join");
            }
            if (createStartMenu)
            {
                ShortcutHelper.CreateShortcut(
                    ShortcutHelper.StartMenuAppShortcutPath(),
                    exePath,
                    iconPath,
                    AppName);
                if (File.Exists(uninstallPath))
                {
                    ShortcutHelper.CreateShortcut(
                        ShortcutHelper.StartMenuUninstallShortcutPath(),
                        uninstallPath,
                        iconPath,
                        "Uninstall " + AppName);
                }
            }

            if (registerUninstall)
            {
                if (progress != null) progress(96, "Registering in Windows Apps & Features...");
                long totalKb = ComputeFolderKb(installDir);
                using (RegistryKey key = Registry.CurrentUser.CreateSubKey(UninstallRegKey))
                {
                    if (key != null)
                    {
                        key.SetValue("DisplayName", AppName, RegistryValueKind.String);
                        key.SetValue("DisplayVersion", AppVersion, RegistryValueKind.String);
                        key.SetValue("Publisher", Publisher, RegistryValueKind.String);
                        key.SetValue("InstallLocation", installDir, RegistryValueKind.String);
                        key.SetValue("DisplayIcon", File.Exists(iconPath) ? iconPath : exePath, RegistryValueKind.String);
                        key.SetValue("UninstallString", "\"" + uninstallPath + "\"", RegistryValueKind.String);
                        key.SetValue("QuietUninstallString", "\"" + uninstallPath + "\" /SILENT", RegistryValueKind.String);
                        key.SetValue("EstimatedSize", (int)Math.Min(int.MaxValue, totalKb), RegistryValueKind.DWord);
                        key.SetValue("NoModify", 1, RegistryValueKind.DWord);
                        key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                    }
                }
            }

            if (progress != null) progress(100, "Installation complete!");
        }

        private static long ComputeFolderKb(string folder)
        {
            long bytes = 0;
            foreach (string f in Directory.GetFiles(folder, "*", SearchOption.AllDirectories))
            {
                try { bytes += new FileInfo(f).Length; } catch { }
            }
            return Math.Max(1, bytes / 1024);
        }

        internal static bool IsAdministrator()
        {
            using (WindowsIdentity id = WindowsIdentity.GetCurrent())
            {
                return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
            }
        }
    }

    internal sealed class SetupWindow : Window
    {
        private static readonly SolidColorBrush Bg = new SolidColorBrush(Color.FromRgb(13, 15, 22));
        private static readonly SolidColorBrush Card = new SolidColorBrush(Color.FromRgb(22, 25, 36));
        private static readonly SolidColorBrush Surface = new SolidColorBrush(Color.FromRgb(30, 34, 48));
        private static readonly SolidColorBrush Border = new SolidColorBrush(Color.FromRgb(46, 52, 74));
        private static readonly SolidColorBrush Accent = new SolidColorBrush(Color.FromRgb(124, 107, 255));
        private static readonly SolidColorBrush Cyan = new SolidColorBrush(Color.FromRgb(56, 232, 210));
        private static readonly SolidColorBrush Success = new SolidColorBrush(Color.FromRgb(34, 197, 94));
        private static readonly SolidColorBrush Text = new SolidColorBrush(Color.FromRgb(244, 246, 251));
        private static readonly SolidColorBrush Muted = new SolidColorBrush(Color.FromRgb(152, 162, 184));

        private TextBox _tbDir;
        private CheckBox _chkDesktop;
        private CheckBox _chkStartMenu;
        private CheckBox _chkRegister;
        private ProgressBar _progress;
        private TextBlock _lblStatus;
        private CheckBox _chkLaunch;
        private Button _btnInstall;
        private Button _btnClose;
        private bool _installed;
        private string _installedExe;

        public SetupWindow(string defaultDir)
        {
            Title = SetupProgram.AppName + " Setup";
            Width = 620;
            SizeToContent = SizeToContent.Height;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            ResizeMode = ResizeMode.NoResize;
            Background = Bg;
            Foreground = Text;

            var root = new StackPanel { Margin = new Thickness(22) };

            root.Children.Add(new TextBlock
            {
                Text = SetupProgram.AppName,
                FontSize = 19,
                FontWeight = FontWeights.Bold,
                Foreground = Text,
                TextWrapping = TextWrapping.Wrap
            });
            root.Children.Add(new TextBlock
            {
                Text = "Setup  •  Version " + SetupProgram.AppVersion + "  •  Includes bundled FFmpeg 9.0.2 & Uninstaller",
                FontSize = 12,
                Foreground = Cyan,
                Margin = new Thickness(0, 3, 0, 14)
            });

            // Features summary card
            var featCard = new Border
            {
                Background = Card,
                BorderBrush = Border,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(12),
                Margin = new Thickness(0, 0, 0, 14),
                Child = new TextBlock
                {
                    Text = "• Overlay-resistant top/bottom black bar detection & lossless cropping (PSNR: ∞, up to 8K)\n• Post-crop prompt with True Lossless (PSNR: ∞) or Visually Lossless 24 Mbps 8K VBR compression\n• Integrated lossless stream-copy & frame-exact lossless video trimmer\n• Exact-resolution Lossless Video Joiner (Stream Copy & True Lossless Re-encode for mixed clips)",
                    Foreground = Muted,
                    FontSize = 12.5,
                    TextWrapping = TextWrapping.Wrap
                }
            };
            root.Children.Add(featCard);

            // Install Location
            root.Children.Add(new TextBlock
            {
                Text = "Destination Folder",
                Foreground = Text,
                FontWeight = FontWeights.SemiBold,
                FontSize = 13,
                Margin = new Thickness(0, 0, 0, 6)
            });

            var dirRow = new Grid { Margin = new Thickness(0, 0, 0, 12) };
            dirRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            dirRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _tbDir = new TextBox
            {
                Text = defaultDir,
                Background = Surface,
                Foreground = Text,
                CaretBrush = Text,
                BorderBrush = Border,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(9, 6, 9, 6),
                FontSize = 12.5
            };
            Grid.SetColumn(_tbDir, 0);
            dirRow.Children.Add(_tbDir);

            var btnBrowse = MakeBtn("Browse...", false);
            btnBrowse.Margin = new Thickness(8, 0, 0, 0);
            btnBrowse.Click += (s, e) =>
            {
                var dlg = new System.Windows.Forms.FolderBrowserDialog
                {
                    Description = "Choose installation folder for " + SetupProgram.AppName,
                    SelectedPath = _tbDir.Text
                };
                if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK)
                {
                    string picked = dlg.SelectedPath;
                    if (!picked.EndsWith(SetupProgram.InstallFolderName, StringComparison.OrdinalIgnoreCase))
                        picked = Path.Combine(picked, SetupProgram.InstallFolderName);
                    _tbDir.Text = picked;
                }
            };
            Grid.SetColumn(btnBrowse, 1);
            dirRow.Children.Add(btnBrowse);
            root.Children.Add(dirRow);

            // Options
            _chkDesktop = MakeChk("Create Desktop shortcut", true);
            _chkStartMenu = MakeChk("Create Start Menu shortcuts", true);
            _chkRegister = MakeChk("Register in Windows Apps & Features (with Uninstaller)", true);
            root.Children.Add(_chkDesktop);
            root.Children.Add(_chkStartMenu);
            root.Children.Add(_chkRegister);

            // Progress
            _progress = new ProgressBar
            {
                Height = 10,
                Minimum = 0,
                Maximum = 100,
                Value = 0,
                Background = Surface,
                Foreground = Accent,
                BorderThickness = new Thickness(0),
                Margin = new Thickness(0, 14, 0, 6)
            };
            root.Children.Add(_progress);

            _lblStatus = new TextBlock
            {
                Text = "Ready to install (~225 MB disk space required).",
                Foreground = Muted,
                FontSize = 12,
                Margin = new Thickness(0, 0, 0, 10)
            };
            root.Children.Add(_lblStatus);

            _chkLaunch = MakeChk("Launch " + SetupProgram.AppName + " when finished", true);
            _chkLaunch.Visibility = Visibility.Collapsed;
            _chkLaunch.Margin = new Thickness(0, 0, 0, 10);
            root.Children.Add(_chkLaunch);

            var btnRow = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right
            };
            _btnClose = MakeBtn("Cancel", false);
            _btnClose.Margin = new Thickness(0, 0, 8, 0);
            _btnClose.Click += (s, e) => Close();

            _btnInstall = MakeBtn("Install", true);
            _btnInstall.Click += async (s, e) => await OnInstallClickAsync();

            btnRow.Children.Add(_btnClose);
            btnRow.Children.Add(_btnInstall);
            root.Children.Add(btnRow);

            Content = root;
        }

        private async Task OnInstallClickAsync()
        {
            if (_installed)
            {
                if (_chkLaunch.IsChecked == true && !string.IsNullOrEmpty(_installedExe) && File.Exists(_installedExe))
                    Process.Start(new ProcessStartInfo { FileName = _installedExe, UseShellExecute = true });
                Close();
                return;
            }

            string dir = _tbDir.Text.Trim();
            if (string.IsNullOrEmpty(dir))
            {
                MessageBox.Show(this, "Please specify a valid destination folder.", "Invalid Folder", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            string pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
            bool needsElevation = (dir.StartsWith(pf, StringComparison.OrdinalIgnoreCase) || dir.StartsWith(pf86, StringComparison.OrdinalIgnoreCase))
                && !SetupProgram.IsAdministrator();
            if (needsElevation)
            {
                var r = MessageBox.Show(this,
                    "Installing into Program Files requires Administrator permission.\n\nClick OK to restart Setup as Administrator, or Cancel to choose a user folder.",
                    "Elevation Required", MessageBoxButton.OKCancel, MessageBoxImage.Information);
                if (r == MessageBoxResult.OK)
                {
                    try
                    {
                        Process.Start(new ProcessStartInfo
                        {
                            FileName = Process.GetCurrentProcess().MainModule.FileName,
                            Arguments = "\"/D=" + dir + "\"",
                            Verb = "runas",
                            UseShellExecute = true
                        });
                        Close();
                    }
                    catch { }
                }
                return;
            }

            bool desktop = _chkDesktop.IsChecked == true;
            bool startMenu = _chkStartMenu.IsChecked == true;
            bool reg = _chkRegister.IsChecked == true;

            _btnInstall.IsEnabled = false;
            _btnClose.IsEnabled = false;
            _tbDir.IsEnabled = false;

            try
            {
                await Task.Run(() =>
                {
                    SetupProgram.InstallCore(dir, desktop, startMenu, reg, (pct, msg) =>
                    {
                        Dispatcher.Invoke(() =>
                        {
                            _progress.Value = pct;
                            _lblStatus.Text = msg;
                        });
                    });
                });

                _installed = true;
                _installedExe = Path.Combine(dir, "PriexoVideoCropper.exe");
                _lblStatus.Foreground = Success;
                _lblStatus.Text = SetupProgram.AppName + " installed successfully!";
                _chkLaunch.Visibility = Visibility.Visible;
                _btnInstall.Content = "Finish";
                _btnInstall.IsEnabled = true;
                _btnClose.Visibility = Visibility.Collapsed;
            }
            catch (Exception ex)
            {
                _lblStatus.Foreground = Brushes.IndianRed;
                _lblStatus.Text = "Installation failed: " + ex.Message;
                _btnInstall.IsEnabled = true;
                _btnClose.IsEnabled = true;
                _tbDir.IsEnabled = true;
                MessageBox.Show(this, "Installation failed:\n" + ex.Message, "Setup Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private static CheckBox MakeChk(string text, bool isChecked)
        {
            return new CheckBox
            {
                Content = text,
                IsChecked = isChecked,
                Foreground = Text,
                FontSize = 12.5,
                Margin = new Thickness(0, 0, 0, 5)
            };
        }

        private static Button MakeBtn(string text, bool primary)
        {
            var b = new Button
            {
                Content = text,
                Background = primary ? Accent : Surface,
                Foreground = Text,
                BorderBrush = primary ? Accent : Border,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(16, 7, 16, 7),
                FontSize = 13,
                FontWeight = primary ? FontWeights.SemiBold : FontWeights.Normal
            };
            return b;
        }
    }
}
