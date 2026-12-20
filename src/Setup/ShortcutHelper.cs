using System;
using System.IO;
using System.Reflection;

namespace PriexoVideoCropper.SetupCommon
{
    internal static class ShortcutHelper
    {
        public static void CreateShortcut(string shortcutPath, string targetExePath, string iconPath, string description)
        {
            string dir = Path.GetDirectoryName(shortcutPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

            Type shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType == null) throw new InvalidOperationException("WScript.Shell COM component is unavailable.");

            object shell = Activator.CreateInstance(shellType);
            object shortcut = shellType.InvokeMember(
                "CreateShortcut",
                BindingFlags.InvokeMethod,
                null,
                shell,
                new object[] { shortcutPath });

            Type scType = shortcut.GetType();
            scType.InvokeMember("TargetPath", BindingFlags.SetProperty, null, shortcut, new object[] { targetExePath });
            scType.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, shortcut, new object[] { Path.GetDirectoryName(targetExePath) ?? "" });
            if (!string.IsNullOrEmpty(iconPath) && File.Exists(iconPath))
                scType.InvokeMember("IconLocation", BindingFlags.SetProperty, null, shortcut, new object[] { iconPath });
            if (!string.IsNullOrEmpty(description))
                scType.InvokeMember("Description", BindingFlags.SetProperty, null, shortcut, new object[] { description });
            scType.InvokeMember("Save", BindingFlags.InvokeMethod, null, shortcut, null);
        }

        public static string DesktopShortcutPath()
        {
            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                "Priexo Video Cropper, Compressor, Trimmer and Joiner.lnk");
        }

        public static string LegacyDesktopShortcutPath()
        {
            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                "Priexo Video Cropper.lnk");
        }

        public static string StartMenuFolderPath()
        {
            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.Programs),
                "Priexo Video Cropper, Compressor, Trimmer and Joiner");
        }

        public static string LegacyStartMenuFolderPath()
        {
            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.Programs),
                "Priexo Video Cropper");
        }

        public static string StartMenuAppShortcutPath()
        {
            return Path.Combine(StartMenuFolderPath(), "Priexo Video Cropper, Compressor, Trimmer and Joiner.lnk");
        }

        public static string StartMenuUninstallShortcutPath()
        {
            return Path.Combine(StartMenuFolderPath(), "Uninstall Priexo Video Cropper, Compressor, Trimmer and Joiner.lnk");
        }
    }
}
