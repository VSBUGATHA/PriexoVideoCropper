using System;
using System.IO;

namespace PriexoVideoCropper.Core
{
    public sealed class FfmpegPaths
    {
        public string FfmpegExe { get; set; }
        public string FfprobeExe { get; set; }
        public string SourceLabel { get; set; }

        public bool IsValid
        {
            get
            {
                return !string.IsNullOrEmpty(FfmpegExe) && File.Exists(FfmpegExe)
                    && !string.IsNullOrEmpty(FfprobeExe) && File.Exists(FfprobeExe);
            }
        }
    }

    public static class FfmpegLocator
    {
        private static string SettingsPath
        {
            get
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "PriexoVideoCropper",
                    "ffmpeg_path.txt");
            }
        }

        public static void SaveCustomFfmpegPath(string ffmpegExePath)
        {
            string dir = Path.GetDirectoryName(SettingsPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            if (string.IsNullOrWhiteSpace(ffmpegExePath))
            {
                if (File.Exists(SettingsPath)) File.Delete(SettingsPath);
            }
            else
            {
                File.WriteAllText(SettingsPath, ffmpegExePath.Trim());
            }
        }

        public static FfmpegPaths Locate()
        {
            // 1. User-configured override
            try
            {
                if (File.Exists(SettingsPath))
                {
                    string custom = File.ReadAllText(SettingsPath).Trim();
                    FfmpegPaths customPaths = TryFolder(Path.GetDirectoryName(custom), "Custom FFmpeg", custom);
                    if (customPaths != null) return customPaths;
                }
            }
            catch { }

            // 2. Bundled inside app directory (<App>\ffmpeg\ffmpeg.exe or <App>\ffmpeg.exe)
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            FfmpegPaths bundledSub = TryFolder(Path.Combine(baseDir, "ffmpeg"), "Bundled FFmpeg");
            if (bundledSub != null) return bundledSub;

            FfmpegPaths bundledRoot = TryFolder(baseDir, "Bundled FFmpeg");
            if (bundledRoot != null) return bundledRoot;

            // 3. Filee's installed FFmpeg engine fallback
            string fileeFfmpegDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Filee", "engines", "ffmpeg", "bin");
            FfmpegPaths filee = TryFolder(fileeFfmpegDir, "Filee FFmpeg Engine");
            if (filee != null) return filee;

            // 4. System PATH
            string pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
            foreach (string entry in pathEnv.Split(Path.PathSeparator))
            {
                if (string.IsNullOrWhiteSpace(entry)) continue;
                FfmpegPaths fromPath = TryFolder(entry.Trim(), "System PATH FFmpeg");
                if (fromPath != null) return fromPath;
            }

            return new FfmpegPaths { SourceLabel = "FFmpeg not found" };
        }

        private static FfmpegPaths TryFolder(string folder, string label, string explicitFfmpegExe = null)
        {
            if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder)) return null;
            string ffmpeg = !string.IsNullOrEmpty(explicitFfmpegExe)
                ? explicitFfmpegExe
                : Path.Combine(folder, "ffmpeg.exe");
            string ffprobe = Path.Combine(folder, "ffprobe.exe");
            if (File.Exists(ffmpeg) && File.Exists(ffprobe))
            {
                return new FfmpegPaths
                {
                    FfmpegExe = ffmpeg,
                    FfprobeExe = ffprobe,
                    SourceLabel = label
                };
            }
            return null;
        }
    }
}
