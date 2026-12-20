using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace PriexoVideoCropper.Core
{
    public static class BlackBarDetector
    {
        private static readonly Regex CropDetectLineRegex = new Regex(
            @"x1:(?<x1>-?\d+)\s+x2:(?<x2>-?\d+)\s+y1:(?<y1>-?\d+)\s+y2:(?<y2>-?\d+)\s+w:(?<w>-?\d+)\s+h:(?<h>-?\d+)\s+x:(?<x>-?\d+)\s+y:(?<y>-?\d+)",
            RegexOptions.Compiled);

        private static readonly Regex CropOnlyRegex = new Regex(
            @"crop=(?<w>-?\d+):(?<h>-?\d+):(?<x>-?\d+):(?<y>-?\d+)",
            RegexOptions.Compiled);

        private static readonly Regex SignalStatsRegex = new Regex(
            @"lavfi\.signalstats\.(?<key>YMIN|YAVG|YMAX)=(?<val>[0-9]+(?:\.[0-9]+)?)",
            RegexOptions.Compiled);

        private static readonly double[] SampleFractions = new[]
        {
            0.04, 0.12, 0.20, 0.28, 0.36, 0.45, 0.55, 0.65, 0.75, 0.85, 0.94
        };

        public static List<double> GetSampleTimestamps(double durationSeconds)
        {
            var list = new List<double>();
            if (durationSeconds <= 1.5)
            {
                list.Add(0.0);
                return list;
            }
            if (durationSeconds < 12.0)
            {
                int count = Math.Max(2, Math.Min(5, (int)Math.Floor(durationSeconds / 2.0)));
                for (int i = 0; i < count; i++)
                {
                    double t = Math.Round(0.5 + i * (durationSeconds - 1.0) / Math.Max(1, count - 1), 2);
                    if (!list.Contains(t)) list.Add(t);
                }
                return list;
            }

            foreach (double frac in SampleFractions)
            {
                double t = Math.Round(durationSeconds * frac, 1);
                t = Math.Max(1.0, Math.Min(durationSeconds - 1.5, t));
                if (!list.Contains(t)) list.Add(t);
            }
            return list;
        }

        public static CropSample ParseLastCropLine(string output, double timestampSeconds)
        {
            if (string.IsNullOrEmpty(output)) return null;
            CropSample last = null;
            string[] lines = output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (string line in lines)
            {
                Match m = CropDetectLineRegex.Match(line);
                if (m.Success)
                {
                    last = new CropSample
                    {
                        TimestampSeconds = timestampSeconds,
                        X1 = int.Parse(m.Groups["x1"].Value, CultureInfo.InvariantCulture),
                        X2 = int.Parse(m.Groups["x2"].Value, CultureInfo.InvariantCulture),
                        Y1 = int.Parse(m.Groups["y1"].Value, CultureInfo.InvariantCulture),
                        Y2 = int.Parse(m.Groups["y2"].Value, CultureInfo.InvariantCulture),
                        Width = int.Parse(m.Groups["w"].Value, CultureInfo.InvariantCulture),
                        Height = int.Parse(m.Groups["h"].Value, CultureInfo.InvariantCulture),
                        X = int.Parse(m.Groups["x"].Value, CultureInfo.InvariantCulture),
                        Y = int.Parse(m.Groups["y"].Value, CultureInfo.InvariantCulture),
                        RawLine = line.Trim()
                    };
                    continue;
                }

                Match m2 = CropOnlyRegex.Match(line);
                if (m2.Success)
                {
                    int w = int.Parse(m2.Groups["w"].Value, CultureInfo.InvariantCulture);
                    int h = int.Parse(m2.Groups["h"].Value, CultureInfo.InvariantCulture);
                    int x = int.Parse(m2.Groups["x"].Value, CultureInfo.InvariantCulture);
                    int y = int.Parse(m2.Groups["y"].Value, CultureInfo.InvariantCulture);
                    last = new CropSample
                    {
                        TimestampSeconds = timestampSeconds,
                        X1 = x,
                        X2 = x + w - 1,
                        Y1 = y,
                        Y2 = y + h - 1,
                        Width = w,
                        Height = h,
                        X = x,
                        Y = y,
                        RawLine = line.Trim()
                    };
                }
            }
            return last;
        }

        /// <summary>
        /// Overlay-resistant consensus black bar detector.
        /// Unlike naive cropdetect (which picks the largest box and fails when social/channel banners
        /// appear inside black bars), this finds the dominant consistent active picture bounds
        /// across all sampled timestamps.
        /// </summary>
        public static CropBox ComputeConsensusCropBox(IReadOnlyList<CropSample> samples, int videoWidth, int videoHeight)
        {
            var box = new CropBox
            {
                SourceWidth = videoWidth,
                SourceHeight = videoHeight,
                X = 0,
                Y = 0,
                Width = videoWidth & ~1,
                Height = videoHeight & ~1
            };

            if (samples == null || samples.Count == 0 || videoWidth <= 0 || videoHeight <= 0)
            {
                box.Diagnostics = "No valid cropdetect samples; defaulting to full frame.";
                return box;
            }

            box.Samples.AddRange(samples);

            var valid = samples
                .Where(s => s != null && s.Width >= videoWidth * 0.25 && s.Height >= videoHeight * 0.25)
                .ToList();

            if (valid.Count == 0)
            {
                box.Diagnostics = "All sampled frames were near-black; defaulting to full frame.";
                return box;
            }

            // Prefer frames that span the active horizontal width (ignores dark intro shots where
            // only a small center object was lit, e.g. x=2118 w=5328).
            var fullWidthCandidates = valid.Where(s => s.Width >= videoWidth * 0.90).ToList();
            List<CropSample> pool = fullWidthCandidates.Count >= 2 ? fullWidthCandidates : valid;

            // Cluster left and right edges (tolerance 8 px)
            int leftEdge = PickDominantEdge(pool.Select(s => s.X).ToList(), tolerance: 8, preferTighter: false);
            int rightEdge = PickDominantEdge(pool.Select(s => s.X + s.Width).ToList(), tolerance: 8, preferTighter: false);

            // Cluster top and bottom edges (tolerance 8 px)
            // On near-ties, prefer tighter (larger top, smaller bottom) so sporadic banners
            // inside the black bars (e.g. /TseriesTelugu, @tseriessouth, Apple Music) are excluded.
            int topEdge = PickDominantEdge(pool.Select(s => s.Y).ToList(), tolerance: 8, preferTighter: true, isTopOrLeft: true);
            int bottomEdge = PickDominantEdge(pool.Select(s => s.Y + s.Height).ToList(), tolerance: 8, preferTighter: true, isTopOrLeft: false);

            // Snap negligible edge offsets (<= 4 px) to frame edges so we don't needlessly shave pixels
            if (leftEdge <= 4) leftEdge = 0;
            if (rightEdge >= videoWidth - 4) rightEdge = videoWidth;
            if (topEdge <= 4) topEdge = 0;
            if (bottomEdge >= videoHeight - 4) bottomEdge = videoHeight;

            // Even-pixel alignment (required by 4:2:0 encoders; nudge inward on bars if odd)
            if ((leftEdge & 1) != 0) leftEdge++;
            if ((topEdge & 1) != 0) topEdge++;
            if ((rightEdge & 1) != 0) rightEdge--;
            if ((bottomEdge & 1) != 0) bottomEdge--;

            int w = Math.Max(16, (rightEdge - leftEdge) & ~1);
            int h = Math.Max(16, (bottomEdge - topEdge) & ~1);

            if (leftEdge + w > videoWidth) w = (videoWidth - leftEdge) & ~1;
            if (topEdge + h > videoHeight) h = (videoHeight - topEdge) & ~1;

            box.X = leftEdge;
            box.Y = topEdge;
            box.Width = w;
            box.Height = h;

            var sb = new StringBuilder();
            sb.AppendFormat(CultureInfo.InvariantCulture, "Sampled {0} point(s); consensus box: {1} (top bar {2}px, bottom bar {3}px, left {4}px, right {5}px).",
                samples.Count, box.FfmpegFilter, box.TopBar, box.BottomBar, box.LeftBar, box.RightBar);
            int outlierCount = pool.Count(s => Math.Abs((s.Y + s.Height) - bottomEdge) > 16 || Math.Abs(s.Y - topEdge) > 16);
            if (outlierCount > 0)
            {
                sb.AppendFormat(CultureInfo.InvariantCulture, " Ignored {0} sample(s) with temporary overlays/banners inside black bars.", outlierCount);
            }
            box.Diagnostics = sb.ToString();
            return box;
        }

        private static int PickDominantEdge(List<int> values, int tolerance, bool preferTighter, bool isTopOrLeft = true)
        {
            if (values.Count == 0) return 0;
            values.Sort();

            var clusters = new List<List<int>>();
            foreach (int v in values)
            {
                List<int> matched = null;
                foreach (var c in clusters)
                {
                    if (Math.Abs(v - c[0]) <= tolerance)
                    {
                        matched = c;
                        break;
                    }
                }
                if (matched == null)
                {
                    clusters.Add(new List<int> { v });
                }
                else
                {
                    matched.Add(v);
                }
            }

            // Pick cluster with highest count; on close tie (difference <= 1 when preferTighter),
            // pick the tighter inner edge so occasional banners in bars don't win.
            int maxCount = clusters.Max(c => c.Count);
            var topClusters = clusters
                .Where(c => preferTighter ? (c.Count >= Math.Max(2, maxCount - 1)) : (c.Count == maxCount))
                .ToList();

            if (topClusters.Count == 0) topClusters = clusters;

            List<int> chosen;
            if (preferTighter)
            {
                // For top/left edge, tighter means LARGER coordinate; for bottom/right edge, tighter means SMALLER coordinate.
                chosen = isTopOrLeft
                    ? topClusters.OrderByDescending(c => c.Count).ThenByDescending(c => Median(c)).First()
                    : topClusters.OrderByDescending(c => c.Count).ThenBy(c => Median(c)).First();

                // Wait: if the dominant cluster clearly beats an outlier by >= 2 votes, strictly follow highest count!
                var strictlyBiggest = clusters.OrderByDescending(c => c.Count).First();
                if (strictlyBiggest.Count >= maxCount && topClusters.All(c => strictlyBiggest.Count - c.Count >= 2 || c == strictlyBiggest))
                {
                    chosen = strictlyBiggest;
                }
                else if (maxCount >= 3)
                {
                    // Check if any cluster has strictly maxCount and is reasonably close; if another cluster is within 1 vote AND tighter, only prefer tighter if maxCount is small
                    // Actually in real videos, promo banners appear in 2-3 frames while clean frames are 7-9 frames.
                    // So strictly picking maxCount, breaking exact ties by tighter edge, is even safer against dark frames!
                    chosen = clusters
                        .Where(c => c.Count == maxCount)
                        .OrderBy(c => isTopOrLeft ? -Median(c) : Median(c))
                        .First();
                }
            }
            else
            {
                chosen = clusters
                    .Where(c => c.Count == maxCount)
                    .OrderBy(c => isTopOrLeft ? Median(c) : -Median(c))
                    .First();
            }

            return Median(chosen);
        }

        private static int Median(List<int> sortedOrUnsorted)
        {
            var copy = new List<int>(sortedOrUnsorted);
            copy.Sort();
            return copy[copy.Count / 2];
        }

        /// <summary>
        /// Center-crops an active picture box (typically after black bar removal) to a target
        /// display aspect ratio (default 16:9) so the output fills 16:9 screens edge-to-edge
        /// without top/bottom or left/right black bars during playback.
        /// </summary>
        public static CropBox FitBoxToAspectRatio(CropBox activeBox, double targetAspect = 16.0 / 9.0, double horizontalBias = 0.5)
        {
            if (activeBox == null) return null;
            CropBox result = activeBox.Clone();
            if (result.Width < 64 || result.Height < 64 || targetAspect <= 0.1) return result;

            int srcW = result.SourceWidth > 0 ? result.SourceWidth : (result.X + result.Width);
            int srcH = result.SourceHeight > 0 ? result.SourceHeight : (result.Y + result.Height);
            int origX = result.X;
            int origY = result.Y;
            int origW = result.Width;
            int origH = result.Height;
            double currentAspect = (double)origW / origH;

            if (Math.Abs(currentAspect - targetAspect) <= 0.015)
            {
                result.Diagnostics = string.Format(
                    CultureInfo.InvariantCulture,
                    "{0} Already fits {1} full-screen ({2}×{3}, zero bars on 16:9 displays).",
                    string.IsNullOrEmpty(result.Diagnostics) ? "" : (result.Diagnostics + " "),
                    result.AspectRatioLabel, result.Width, result.Height).Trim();
                return result;
            }

            horizontalBias = Math.Max(0.0, Math.Min(1.0, horizontalBias));

            if (currentAspect > targetAspect)
            {
                // Wider than target (e.g. 2.39:1 -> 16:9): crop left & right sides
                int newW = 2 * (int)Math.Round((origH * targetAspect) / 2.0);
                newW = Math.Max(64, Math.Min(origW & ~1, newW));
                int trimTotal = origW - newW;
                int trimLeft = ((int)Math.Round(trimTotal * horizontalBias)) & ~1;
                trimLeft = Math.Max(0, Math.Min(trimTotal, trimLeft));

                result.X = (origX + trimLeft) & ~1;
                result.Width = newW;
                if (result.X + result.Width > srcW)
                    result.Width = (srcW - result.X) & ~1;

                int addedLeft = result.X - origX;
                int addedRight = (origX + origW) - (result.X + result.Width);
                result.Diagnostics = string.Format(
                    CultureInfo.InvariantCulture,
                    "Active {0}×{1} ({2:0.00}:1) → Full-Screen 16:9 crop: {3} (removed T:{4}px B:{5}px L:{6}px R:{7}px; side trim L:{8}px R:{9}px).",
                    origW, origH, currentAspect, result.FfmpegFilter,
                    result.TopBar, result.BottomBar, result.LeftBar, result.RightBar,
                    addedLeft, addedRight);
            }
            else
            {
                // Taller than target (e.g. 4:3 -> 16:9): crop top & bottom
                int newH = 2 * (int)Math.Round((origW / targetAspect) / 2.0);
                newH = Math.Max(64, Math.Min(origH & ~1, newH));
                int trimTotal = origH - newH;
                int trimTop = (trimTotal / 2) & ~1;
                trimTop = Math.Max(0, Math.Min(trimTotal, trimTop));

                result.Y = (origY + trimTop) & ~1;
                result.Height = newH;
                if (result.Y + result.Height > srcH)
                    result.Height = (srcH - result.Y) & ~1;

                int addedTop = result.Y - origY;
                int addedBottom = (origY + origH) - (result.Y + result.Height);
                result.Diagnostics = string.Format(
                    CultureInfo.InvariantCulture,
                    "Active {0}×{1} ({2:0.00}:1) → Full-Screen 16:9 crop: {3} (removed T:{4}px B:{5}px L:{6}px R:{7}px; vertical trim T:{8}px B:{9}px).",
                    origW, origH, currentAspect, result.FfmpegFilter,
                    result.TopBar, result.BottomBar, result.LeftBar, result.RightBar,
                    addedTop, addedBottom);
            }

            return result;
        }

        /// <summary>
        /// Scans inside a user-selected manual crop box and removes any remaining encoded
        /// black bars (top, bottom, left, or right) without changing the box into a fixed
        /// aspect ratio or expanding outside the user's selection.
        /// </summary>
        public static async Task<CropBox> TightenBarsInsideBoxAsync(
            FfmpegPaths ffmpeg,
            VideoInfo video,
            CropBox selection,
            IProgress<string> statusProgress,
            CancellationToken ct)
        {
            if (video == null || selection == null) return selection;
            CropBox baseSel = selection.Clone();
            if (baseSel.Width < 64 || baseSel.Height < 64) return baseSel;

            List<double> points = GetSampleTimestamps(video.DurationSeconds);
            var samples = new List<CropSample>();

            for (int i = 0; i < points.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                double t = points[i];
                if (statusProgress != null)
                {
                    statusProgress.Report(string.Format(
                        CultureInfo.InvariantCulture,
                        "Checking black bars inside selection ({0}/{1}) at {2}...",
                        i + 1, points.Count, VideoInfo.FormatTimestamp(t)));
                }

                string args = string.Format(
                    CultureInfo.InvariantCulture,
                    "-ss {0} -i \"{1}\" -frames:v 4 -vf \"crop={2}:{3}:{4}:{5},format=yuv420p,cropdetect=20:2:0\" -f null -",
                    t.ToString("0.###", CultureInfo.InvariantCulture),
                    video.FilePath,
                    baseSel.Width, baseSel.Height, baseSel.X, baseSel.Y);

                string stderr = await RunProcessCaptureStderrAsync(ffmpeg.FfmpegExe, args, ct).ConfigureAwait(false);
                CropSample sample = ParseLastCropLine(stderr, t);
                if (sample != null) samples.Add(sample);
            }

            CropBox inner = ComputeConsensusCropBox(samples, baseSel.Width, baseSel.Height);
            // Guard against ultra-dark scenes accidentally collapsing the user's selection
            if (inner.Width < Math.Max(64, baseSel.Width * 0.25) ||
                inner.Height < Math.Max(64, baseSel.Height * 0.25))
            {
                baseSel.Diagnostics = string.Format(
                    CultureInfo.InvariantCulture,
                    "Kept manual selection {0} ({1}); inner area appeared mostly dark.",
                    baseSel.FfmpegFilter, baseSel.AspectRatioLabel);
                return baseSel;
            }

            var result = new CropBox
            {
                SourceWidth = video.Width,
                SourceHeight = video.Height,
                X = (baseSel.X + inner.X) & ~1,
                Y = (baseSel.Y + inner.Y) & ~1,
                Width = Math.Max(64, inner.Width & ~1),
                Height = Math.Max(64, inner.Height & ~1),
                Samples = samples
            };

            // Clamp strictly inside the user's original selection
            int selRight = baseSel.X + baseSel.Width;
            int selBottom = baseSel.Y + baseSel.Height;
            if (result.X < baseSel.X) result.X = baseSel.X;
            if (result.Y < baseSel.Y) result.Y = baseSel.Y;
            if (result.X + result.Width > selRight) result.Width = (selRight - result.X) & ~1;
            if (result.Y + result.Height > selBottom) result.Height = (selBottom - result.Y) & ~1;

            int shavedT = result.Y - baseSel.Y;
            int shavedB = selBottom - (result.Y + result.Height);
            int shavedL = result.X - baseSel.X;
            int shavedR = selRight - (result.X + result.Width);

            if ((shavedT > 0 || shavedB > 0 || shavedL > 0 || shavedR > 0) && samples.Count > 0)
            {
                double verifyTime = video.DurationSeconds * 0.5;
                var matchingSample = samples.FirstOrDefault(s =>
                    s != null &&
                    Math.Abs(s.Y - inner.Y) <= 8 &&
                    Math.Abs((s.Y + s.Height) - (inner.Y + inner.Height)) <= 8);
                if (matchingSample != null) verifyTime = matchingSample.TimestampSeconds;

                if (statusProgress != null)
                {
                    statusProgress.Report("Verifying selection edge pixels with signalstats...");
                }
                await VerifyAndTightenEdgesAsync(ffmpeg, video, result, verifyTime, ct).ConfigureAwait(false);
            }

            result.Diagnostics = string.Format(
                CultureInfo.InvariantCulture,
                "Manual free crop: {0} ({1}) — auto-removed bars inside selection (T:{2}px B:{3}px L:{4}px R:{5}px).",
                result.FfmpegFilter, result.AspectRatioLabel,
                result.Y - baseSel.Y, selBottom - (result.Y + result.Height),
                result.X - baseSel.X, selRight - (result.X + result.Width));
            return result;
        }

        public static async Task<CropBox> DetectAsync(
            FfmpegPaths ffmpeg,
            VideoInfo video,
            IProgress<string> statusProgress,
            CancellationToken ct)
        {
            List<double> points = GetSampleTimestamps(video.DurationSeconds);
            var samples = new List<CropSample>();

            for (int i = 0; i < points.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                double t = points[i];
                if (statusProgress != null)
                {
                    statusProgress.Report(string.Format(
                        CultureInfo.InvariantCulture,
                        "Scanning black bars ({0}/{1}) at {2}...",
                        i + 1, points.Count, VideoInfo.FormatTimestamp(t)));
                }

                // Normalize pixel format to 8-bit before cropdetect so 10-bit/HDR sources
                // (where TV black is Y=64 instead of 16) do not bypass threshold=20.
                string args = string.Format(
                    CultureInfo.InvariantCulture,
                    "-ss {0} -i \"{1}\" -frames:v 4 -vf \"format=yuv420p,cropdetect=20:2:0\" -f null -",
                    t.ToString("0.###", CultureInfo.InvariantCulture),
                    video.FilePath);

                string stderr = await RunProcessCaptureStderrAsync(ffmpeg.FfmpegExe, args, ct).ConfigureAwait(false);
                CropSample sample = ParseLastCropLine(stderr, t);
                if (sample != null) samples.Add(sample);
            }

            CropBox box = ComputeConsensusCropBox(samples, video.Width, video.Height);

            // Pick a clean middle sample matching the consensus box for signalstats edge verification
            if (box.HasBarsToRemove && samples.Count > 0)
            {
                double verifyTime = video.DurationSeconds * 0.5;
                var matchingSample = samples.FirstOrDefault(s =>
                    s != null &&
                    Math.Abs(s.Y - box.Y) <= 8 &&
                    Math.Abs((s.Y + s.Height) - (box.Y + box.Height)) <= 8);
                if (matchingSample != null) verifyTime = matchingSample.TimestampSeconds;

                if (statusProgress != null)
                {
                    statusProgress.Report("Verifying top & bottom edge pixels with signalstats...");
                }
                await VerifyAndTightenEdgesAsync(ffmpeg, video, box, verifyTime, ct).ConfigureAwait(false);
            }

            return box;
        }

        private static async Task VerifyAndTightenEdgesAsync(
            FfmpegPaths ffmpeg,
            VideoInfo video,
            CropBox box,
            double atSeconds,
            CancellationToken ct)
        {
            // Verify top 2 rows (box.Y .. box.Y+1) and bottom 2 rows (box.Y+box.Height-2 .. box.Y+box.Height-1)
            const int maxNudgeSteps = 8; // up to 16 px
            if (box.TopBar > 0)
            {
                for (int step = 0; step < maxNudgeSteps && box.Height > 32; step++)
                {
                    bool hasContent = await CheckEdgeStripHasContentAsync(ffmpeg.FfmpegExe, video.FilePath, atSeconds, box.Width, box.X, box.Y, ct).ConfigureAwait(false);
                    if (hasContent)
                    {
                        box.TopEdgeVerified = true;
                        break;
                    }
                    box.Y += 2;
                    box.Height -= 2;
                }
            }
            else
            {
                box.TopEdgeVerified = true;
            }

            if (box.BottomBar > 0)
            {
                for (int step = 0; step < maxNudgeSteps && box.Height > 32; step++)
                {
                    int stripY = box.Y + box.Height - 2;
                    bool hasContent = await CheckEdgeStripHasContentAsync(ffmpeg.FfmpegExe, video.FilePath, atSeconds, box.Width, box.X, stripY, ct).ConfigureAwait(false);
                    if (hasContent)
                    {
                        box.BottomEdgeVerified = true;
                        break;
                    }
                    box.Height -= 2;
                }
            }
            else
            {
                box.BottomEdgeVerified = true;
            }

            if (box.LeftBar > 0)
            {
                for (int step = 0; step < maxNudgeSteps && box.Width > 32; step++)
                {
                    bool hasContent = await CheckEdgeStripHasContentAsync(ffmpeg.FfmpegExe, video.FilePath, atSeconds, 2, box.Height, box.X, box.Y, ct).ConfigureAwait(false);
                    if (hasContent) break;
                    box.X += 2;
                    box.Width -= 2;
                }
            }

            if (box.RightBar > 0)
            {
                for (int step = 0; step < maxNudgeSteps && box.Width > 32; step++)
                {
                    int stripX = box.X + box.Width - 2;
                    bool hasContent = await CheckEdgeStripHasContentAsync(ffmpeg.FfmpegExe, video.FilePath, atSeconds, 2, box.Height, stripX, box.Y, ct).ConfigureAwait(false);
                    if (hasContent) break;
                    box.Width -= 2;
                }
            }

            box.Diagnostics = string.Format(
                CultureInfo.InvariantCulture,
                "{0} Edge check: {1} (top {2}, bottom {3}).",
                box.Diagnostics,
                box.FfmpegFilter,
                box.TopEdgeVerified ? "clean" : "unverified",
                box.BottomEdgeVerified ? "clean" : "unverified");
        }

        private static Task<bool> CheckEdgeStripHasContentAsync(
            string ffmpegExe, string videoPath, double atSeconds, int w, int x, int y, CancellationToken ct)
        {
            return CheckEdgeStripHasContentAsync(ffmpegExe, videoPath, atSeconds, w, 2, x, y, ct);
        }

        private static async Task<bool> CheckEdgeStripHasContentAsync(
            string ffmpegExe, string videoPath, double atSeconds, int w, int h, int x, int y, CancellationToken ct)
        {
            string args = string.Format(
                CultureInfo.InvariantCulture,
                "-v info -ss {0} -i \"{1}\" -frames:v 1 -vf \"crop={2}:{3}:{4}:{5},format=yuv420p,signalstats,metadata=print:file=-\" -f null -",
                atSeconds.ToString("0.###", CultureInfo.InvariantCulture),
                videoPath, w, h, x, y);

            string output = await RunProcessCaptureBothAsync(ffmpegExe, args, ct).ConfigureAwait(false);
            double yAvg = -1, yMax = -1;
            foreach (Match m in SignalStatsRegex.Matches(output))
            {
                string key = m.Groups["key"].Value;
                double val;
                if (double.TryParse(m.Groups["val"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out val))
                {
                    if (key == "YAVG") yAvg = val;
                    else if (key == "YMAX") yMax = val;
                }
            }
            if (yAvg < 0 && yMax < 0) return true; // inconclusive -> keep detected edge
            return yMax >= 24.0 || yAvg >= 19.0;
        }

        internal static Task<string> RunProcessCaptureStderrAsync(string exe, string args, CancellationToken ct)
        {
            return RunProcessCaptureInternalAsync(exe, args, includeStdout: false, ct: ct);
        }

        internal static Task<string> RunProcessCaptureBothAsync(string exe, string args, CancellationToken ct)
        {
            return RunProcessCaptureInternalAsync(exe, args, includeStdout: true, ct: ct);
        }

        private static async Task<string> RunProcessCaptureInternalAsync(string exe, string args, bool includeStdout, CancellationToken ct)
        {
            return await Task.Run(async () =>
            {
                var psi = new ProcessStartInfo
                {
                    FileName = exe,
                    Arguments = args,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true,
                    StandardOutputEncoding = Encoding.UTF8,
                    StandardErrorEncoding = Encoding.UTF8
                };

                using (var proc = new Process { StartInfo = psi })
                {
                    proc.Start();
                    using (ct.Register(() => { try { if (!proc.HasExited) proc.Kill(); } catch { } }))
                    {
                        Task<string> outTask = proc.StandardOutput.ReadToEndAsync();
                        Task<string> errTask = proc.StandardError.ReadToEndAsync();
                        await Task.WhenAll(outTask, errTask).ConfigureAwait(false);
                        proc.WaitForExit();
                        return includeStdout ? (outTask.Result + "\n" + errTask.Result) : errTask.Result;
                    }
                }
            }).ConfigureAwait(false);
        }
    }
}
