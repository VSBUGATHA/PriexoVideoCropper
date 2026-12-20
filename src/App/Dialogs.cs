using System;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using PriexoVideoCropper.Core;

namespace PriexoVideoCropper.App
{
    internal enum PostCropAction
    {
        Done,
        CompressLosslessNow,
        CompressVbrNow,
        OpenInCompressTab
    }

    internal static class Dialogs
    {
        public static PostCropAction ShowPostCropCompressPrompt(Window owner, JobResult cropResult, CropBox box)
        {
            var action = PostCropAction.Done;

            var dlg = new Window
            {
                Owner = owner,
                Title = "Cropping Completed — Next Step",
                Width = 620,
                SizeToContent = SizeToContent.Height,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                ResizeMode = ResizeMode.NoResize,
                Background = Theme.BgBrush,
                Foreground = Theme.TextBrush
            };

            var root = new StackPanel { Margin = new Thickness(20) };

            var title = new TextBlock
            {
                Text = "Cropping Complete! Compress the Video Next?",
                Foreground = Theme.SuccessBrush,
                FontSize = 17,
                FontWeight = FontWeights.Bold,
                Margin = new Thickness(0, 0, 0, 8)
            };
            root.Children.Add(title);

            string outSize = cropResult.OutputInfo != null
                ? VideoInfo.FormatBytes(cropResult.OutputInfo.FileSizeBytes)
                : (File.Exists(cropResult.OutputPath) ? VideoInfo.FormatBytes(new FileInfo(cropResult.OutputPath).Length) : "");
            string aspectTag = "";
            if (cropResult.OutputInfo != null && cropResult.OutputInfo.Height > 0)
            {
                double ar = (double)cropResult.OutputInfo.Width / cropResult.OutputInfo.Height;
                aspectTag = Math.Abs(ar - (16.0 / 9.0)) <= 0.015 ? " (16:9 Full Screen)" : string.Format(CultureInfo.InvariantCulture, " ({0:0.00}:1)", ar);
            }
            string dims = cropResult.OutputInfo != null
                ? string.Format(CultureInfo.InvariantCulture, "{0}×{1}{2} @ {3:0.##} fps", cropResult.OutputInfo.Width, cropResult.OutputInfo.Height, aspectTag, cropResult.OutputInfo.Fps)
                : (box != null ? string.Format(CultureInfo.InvariantCulture, "{0}×{1} ({2})", box.Width, box.Height, box.AspectRatioLabel) : "");

            var infoCard = new StackPanel();
            infoCard.Children.Add(Theme.MakeMuted("Cropped file saved to:", 12));
            infoCard.Children.Add(new TextBlock
            {
                Text = cropResult.OutputPath,
                Foreground = Theme.TextBrush,
                FontSize = 12.5,
                FontWeight = FontWeights.SemiBold,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 2, 0, 6)
            });
            infoCard.Children.Add(Theme.MakeMuted(
                string.Format(CultureInfo.InvariantCulture, "Output: {0}  •  Size: {1}  •  Time: {2:mm\\:ss}", dims, outSize, cropResult.Elapsed),
                12));
            if (!string.IsNullOrEmpty(cropResult.SsimSummary))
            {
                infoCard.Children.Add(new TextBlock
                {
                    Text = cropResult.SsimSummary,
                    Foreground = Theme.CyanBrush,
                    FontSize = 12,
                    Margin = new Thickness(0, 4, 0, 0)
                });
            }
            root.Children.Add(Theme.MakeCard(infoCard, new Thickness(12), new Thickness(0, 4, 0, 12)));

            root.Children.Add(new TextBlock
            {
                Text = "Would you like to compress this cropped video further in the next step? Choose Auto Smart Compress (smaller file size, visually lossless at the cropped resolution) or True Mathematical Lossless (PSNR: ∞ — very large archival file).",
                Foreground = Theme.TextBrush,
                FontSize = 13,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 16)
            });

            var btnRow = new WrapPanel
            {
                HorizontalAlignment = HorizontalAlignment.Right
            };

            var btnDone = Theme.MakeButton("Skip / Done");
            btnDone.Margin = new Thickness(0, 0, 8, 6);
            btnDone.Click += (s, e) => { action = PostCropAction.Done; dlg.Close(); };

            var btnReview = Theme.MakeButton("Open in Compress Tab");
            btnReview.Margin = new Thickness(0, 0, 8, 6);
            btnReview.Click += (s, e) => { action = PostCropAction.OpenInCompressTab; dlg.Close(); };

            var btnCompressLossless = Theme.MakeButton("Lossless (PSNR: ∞, Large)");
            btnCompressLossless.Margin = new Thickness(0, 0, 8, 6);
            btnCompressLossless.Click += (s, e) => { action = PostCropAction.CompressLosslessNow; dlg.Close(); };

            var btnCompressVbr = Theme.MakeButton("Compress Smaller (Auto VBR)", primary: true);
            btnCompressVbr.Margin = new Thickness(0, 0, 0, 6);
            btnCompressVbr.Click += (s, e) => { action = PostCropAction.CompressVbrNow; dlg.Close(); };

            btnRow.Children.Add(btnDone);
            btnRow.Children.Add(btnReview);
            btnRow.Children.Add(btnCompressLossless);
            btnRow.Children.Add(btnCompressVbr);
            root.Children.Add(btnRow);

            dlg.Content = root;
            dlg.ShowDialog();
            return action;
        }

        public static void ShowSettingsDialog(Window owner, FfmpegPaths current, Action onSaved)
        {
            var dlg = new Window
            {
                Owner = owner,
                Title = "Priexo Video Cropper, Compressor, Trimmer and Joiner — FFmpeg Settings",
                Width = 560,
                SizeToContent = SizeToContent.Height,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                ResizeMode = ResizeMode.NoResize,
                Background = Theme.BgBrush,
                Foreground = Theme.TextBrush
            };

            var root = new StackPanel { Margin = new Thickness(20) };
            root.Children.Add(Theme.MakeTitle("FFmpeg & FFprobe Engine Location", 15));
            root.Children.Add(Theme.MakeMuted(
                "Priexo automatically checks its bundled ffmpeg folder, Filee's engine folder, and system PATH. You can also choose a custom ffmpeg.exe below.",
                12));

            string activeText = current != null && current.IsValid
                ? current.SourceLabel + ": " + current.FfmpegExe
                : "Not found";
            var activeLbl = new TextBlock
            {
                Text = "Active: " + activeText,
                Foreground = current != null && current.IsValid ? Theme.CyanBrush : Theme.DangerBrush,
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 10, 0, 10)
            };
            root.Children.Add(activeLbl);

            var row = new Grid { Margin = new Thickness(0, 0, 0, 14) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var tbPath = Theme.MakeTextBox(current != null ? (current.FfmpegExe ?? "") : "");
            Grid.SetColumn(tbPath, 0);
            row.Children.Add(tbPath);

            var btnBrowse = Theme.MakeButton("Browse...");
            btnBrowse.Margin = new Thickness(8, 0, 0, 0);
            btnBrowse.Click += (s, e) =>
            {
                var ofd = new OpenFileDialog
                {
                    Filter = "ffmpeg.exe|ffmpeg.exe|All Executables|*.exe",
                    Title = "Select ffmpeg.exe (ffprobe.exe must be in the same folder)"
                };
                if (ofd.ShowDialog(dlg) == true) tbPath.Text = ofd.FileName;
            };
            Grid.SetColumn(btnBrowse, 1);
            row.Children.Add(btnBrowse);
            root.Children.Add(row);

            var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var btnReset = Theme.MakeButton("Reset to Auto");
            btnReset.Margin = new Thickness(0, 0, 8, 0);
            btnReset.Click += (s, e) =>
            {
                FfmpegLocator.SaveCustomFfmpegPath(null);
                if (onSaved != null) onSaved();
                dlg.Close();
            };

            var btnSave = Theme.MakeButton("Save Custom Path", primary: true);
            btnSave.Click += (s, e) =>
            {
                string p = tbPath.Text.Trim();
                if (!File.Exists(p))
                {
                    MessageBox.Show(dlg, "Selected ffmpeg.exe was not found.", "Invalid Path", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                string probe = Path.Combine(Path.GetDirectoryName(p) ?? "", "ffprobe.exe");
                if (!File.Exists(probe))
                {
                    MessageBox.Show(dlg, "ffprobe.exe must exist in the same folder as ffmpeg.exe.", "Missing ffprobe.exe", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                FfmpegLocator.SaveCustomFfmpegPath(p);
                if (onSaved != null) onSaved();
                dlg.Close();
            };

            actions.Children.Add(btnReset);
            actions.Children.Add(btnSave);
            root.Children.Add(actions);

            dlg.Content = root;
            dlg.ShowDialog();
        }
    }
}
