using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using PriexoVideoCropper.Core;

namespace PriexoVideoCropper.Tests
{
    internal static class PriexoTests
    {
        private static int _passed;
        private static int _failed;

        public static int Main(string[] args)
        {
            Console.WriteLine("=== Priexo Video Cropper Automated Test Suite ===");

            Run("BlackBarDetector_KissikRealDistribution", TestKissikDistribution);
            Run("BlackBarDetector_PeelingsRealDistribution", TestPeelingsDistribution);
            Run("BlackBarDetector_NoBlackBars", TestNoBlackBars);
            Run("BlackBarDetector_Pillarbox4x3", TestPillarbox4x3);
            Run("BlackBarDetector_FitBoxTo16x9", TestFitBoxTo16x9);
            Run("BlackBarDetector_ParseCropLines", TestParseCropLines);
            Run("VideoInfo_TimestampParseAndFormat", TestTimestamps);
            Run("VideoProcessor_CommandBuilders_VbrAndLossless", TestCommandBuilders);
            Run("VideoProcessor_AutoResolutionAndSmartBitrate", TestAutoResolutionAndSmartBitrate);
            Run("VideoProcessor_ParseFfprobe", TestParseFfprobe);
            Run("VideoProcessor_AttachedPicStreamSafety", TestAttachedPicStreamSafety);
            Run("VideoProcessor_IsTempWorkingFile", TestTempWorkingFileDetection);

            FfmpegPaths ffmpeg = FfmpegLocator.Locate();
            if (!ffmpeg.IsValid)
            {
                Console.WriteLine("[FAIL] FFmpeg not found for integration tests.");
                _failed++;
            }
            else
            {
                Console.WriteLine("Using FFmpeg: " + ffmpeg.FfmpegExe + " (" + ffmpeg.SourceLabel + ")");
                RunAsync("Integration_LosslessAndVbrCropCompressTrim", () => TestEndToEndFfmpegAsync(ffmpeg)).GetAwaiter().GetResult();
                RunAsync("Integration_TenBitBlackBarDetectionAndLosslessCrop", () => TestTenBitLosslessDetectionAndCropAsync(ffmpeg)).GetAwaiter().GetResult();
                RunAsync("Integration_AttachedPicCoverArtCrop", () => TestAttachedPicCoverArtCropAsync(ffmpeg)).GetAwaiter().GetResult();
                RunAsync("Integration_FullScreen16x9Crop", () => TestFullScreen16x9CropAsync(ffmpeg)).GetAwaiter().GetResult();
                RunAsync("Integration_ManualTightenBarsInsideSelection", () => TestManualTightenBarsInsideSelectionAsync(ffmpeg)).GetAwaiter().GetResult();
            }

            Console.WriteLine(string.Format(CultureInfo.InvariantCulture, "\nSummary: {0} passed, {1} failed.", _passed, _failed));
            return _failed == 0 ? 0 : 1;
        }

        private static void Run(string name, Action test)
        {
            try
            {
                test();
                Console.WriteLine("[PASS] " + name);
                _passed++;
            }
            catch (Exception ex)
            {
                Console.WriteLine("[FAIL] " + name + ": " + ex.Message);
                _failed++;
            }
        }

        private static async Task RunAsync(string name, Func<Task> test)
        {
            try
            {
                await test().ConfigureAwait(false);
                Console.WriteLine("[PASS] " + name);
                _passed++;
            }
            catch (Exception ex)
            {
                Console.WriteLine("[FAIL] " + name + ": " + ex);
                _failed++;
            }
        }

        private static void AssertEqual(int expected, int actual, string msg)
        {
            if (expected != actual)
                throw new Exception(string.Format(CultureInfo.InvariantCulture, "{0}: expected {1}, got {2}", msg, expected, actual));
        }

        private static void AssertTrue(bool cond, string msg)
        {
            if (!cond) throw new Exception("Assertion failed: " + msg);
        }

        private static CropSample MakeSample(double t, int x, int y, int w, int h)
        {
            return new CropSample { TimestampSeconds = t, X = x, Y = y, Width = w, Height = h, X1 = x, X2 = x + w - 1, Y1 = y, Y2 = y + h - 1 };
        }

        private static void TestKissikDistribution()
        {
            var samples = new List<CropSample>
            {
                MakeSample(1, 2118, 652, 5328, 2816),
                MakeSample(5, 0, 552, 7680, 3216),
                MakeSample(30, 0, 556, 7680, 3504),
                MakeSample(50, 0, 558, 7680, 3488),
                MakeSample(75, 0, 552, 7680, 3520),
                MakeSample(100, 0, 552, 7680, 3216),
                MakeSample(130, 0, 552, 7680, 3216),
                MakeSample(160, 0, 552, 7680, 3216),
                MakeSample(190, 0, 552, 7680, 3216),
                MakeSample(220, 0, 552, 7680, 3216),
                MakeSample(245, 0, 552, 7680, 3216)
            };

            CropBox box = BlackBarDetector.ComputeConsensusCropBox(samples, 7680, 4320);
            AssertEqual(0, box.X, "X");
            AssertEqual(552, box.Y, "Y");
            AssertEqual(7680, box.Width, "Width");
            AssertEqual(3216, box.Height, "Height");
        }

        private static void TestPeelingsDistribution()
        {
            var samples = new List<CropSample>
            {
                MakeSample(5, 0, 552, 7680, 3216),
                MakeSample(15, 0, 552, 7680, 3510),
                MakeSample(30, 0, 552, 7680, 3508),
                MakeSample(50, 0, 552, 7680, 3564),
                MakeSample(75, 108, 552, 7572, 3216),
                MakeSample(100, 0, 552, 7680, 3216),
                MakeSample(130, 0, 552, 7680, 3216),
                MakeSample(160, 0, 552, 7680, 3216),
                MakeSample(190, 0, 552, 7680, 3216),
                MakeSample(220, 0, 552, 7680, 3218),
                MakeSample(230, 0, 552, 7680, 3216),
                MakeSample(240, 0, 552, 7680, 3216)
            };

            CropBox box = BlackBarDetector.ComputeConsensusCropBox(samples, 7680, 4320);
            AssertEqual(0, box.X, "X");
            AssertEqual(552, box.Y, "Y");
            AssertEqual(7680, box.Width, "Width");
            AssertEqual(3216, box.Height, "Height");
        }

        private static void TestNoBlackBars()
        {
            var samples = new List<CropSample>
            {
                MakeSample(10, 0, 0, 7680, 3216),
                MakeSample(50, 0, 0, 7680, 3216),
                MakeSample(120, 0, 0, 7680, 3216)
            };
            CropBox box = BlackBarDetector.ComputeConsensusCropBox(samples, 7680, 3216);
            AssertTrue(!box.HasBarsToRemove, "Should detect no bars to remove");
        }

        private static void TestPillarbox4x3()
        {
            var samples = new List<CropSample>
            {
                MakeSample(5, 240, 0, 1440, 1080),
                MakeSample(15, 240, 0, 1440, 1080),
                MakeSample(30, 240, 0, 1440, 1080)
            };
            CropBox box = BlackBarDetector.ComputeConsensusCropBox(samples, 1920, 1080);
            AssertEqual(240, box.X, "X");
            AssertEqual(1440, box.Width, "Width");
        }

        private static void TestFitBoxTo16x9()
        {
            // 1. 4K letterboxed active picture (3840x1604, 2.39:1) -> center-crop sides to 2852x1604 (16:9)
            var active4k = new CropBox { SourceWidth = 3840, SourceHeight = 2160, X = 0, Y = 278, Width = 3840, Height = 1604 };
            CropBox fit4k = BlackBarDetector.FitBoxToAspectRatio(active4k, 16.0 / 9.0);
            AssertEqual(2852, fit4k.Width, "4K 16:9 width");
            AssertEqual(1604, fit4k.Height, "4K 16:9 height");
            AssertEqual(494, fit4k.X, "4K 16:9 left offset");
            AssertEqual(278, fit4k.Y, "4K 16:9 top offset preserved");
            AssertTrue(fit4k.IsApproximately16x9, "4K fit box is ~16:9");

            // 2. Already-cropped 3840x1604 cinemascope (like AK_47_NARAYANAMMA.mkv) -> 2852x1604 @ (494, 0)
            var croppedScope = new CropBox { SourceWidth = 3840, SourceHeight = 1604, X = 0, Y = 0, Width = 3840, Height = 1604 };
            CropBox fitScope = BlackBarDetector.FitBoxToAspectRatio(croppedScope, 16.0 / 9.0);
            AssertEqual(2852, fitScope.Width, "Scope 16:9 width");
            AssertEqual(1604, fitScope.Height, "Scope 16:9 height");
            AssertEqual(494, fitScope.X, "Scope 16:9 left offset");
            AssertEqual(0, fitScope.Y, "Scope 16:9 top offset");
            AssertTrue(fitScope.LeftBar == 494 && fitScope.RightBar == 494, "Symmetric left/right trim");

            // 3. 1080p letterbox (1920x804) -> 1430x804
            var active1080 = new CropBox { SourceWidth = 1920, SourceHeight = 1080, X = 0, Y = 138, Width = 1920, Height = 804 };
            CropBox fit1080 = BlackBarDetector.FitBoxToAspectRatio(active1080, 16.0 / 9.0);
            AssertEqual(1430, fit1080.Width, "1080p 16:9 width");
            AssertEqual(804, fit1080.Height, "1080p 16:9 height");
            AssertTrue(fit1080.IsApproximately16x9, "1080p fit box is ~16:9");

            // 4. 4:3 pillarbox active area (1440x1080) -> trims top & bottom to 1440x810
            var active4x3 = new CropBox { SourceWidth = 1920, SourceHeight = 1080, X = 240, Y = 0, Width = 1440, Height = 1080 };
            CropBox fit4x3 = BlackBarDetector.FitBoxToAspectRatio(active4x3, 16.0 / 9.0);
            AssertEqual(1440, fit4x3.Width, "4:3 -> 16:9 width");
            AssertEqual(810, fit4x3.Height, "4:3 -> 16:9 height");
            AssertTrue(fit4x3.IsApproximately16x9, "4:3 fit box is 16:9");

            // 5. Already 16:9 -> unchanged
            var already16x9 = new CropBox { SourceWidth = 1920, SourceHeight = 1080, X = 0, Y = 0, Width = 1920, Height = 1080 };
            CropBox fitSame = BlackBarDetector.FitBoxToAspectRatio(already16x9, 16.0 / 9.0);
            AssertEqual(1920, fitSame.Width, "Already 16:9 width unchanged");
            AssertEqual(1080, fitSame.Height, "Already 16:9 height unchanged");

            // 6. Explicit 4K UHD resolution with allowUpscale snaps 2852x1604 -> exact 3840x2160
            int upW, upH;
            bool upscaled = VideoProcessor.ResolveOutputDimensions(2852, 1604, OutputResolutionPreset.Uhd4K, out upW, out upH, allowUpscale: true);
            AssertTrue(upscaled && upW == 3840 && upH == 2160, "allowUpscale snaps 16:9 crop to exact 3840x2160");

            // 7. BuildCropArgs with ForceFullScreen16x9 includes setsar=1,setdar=16/9
            var srcScope = new VideoInfo { FilePath = @"D:\Videos\scope.mkv", Width = 3840, Height = 1604, PixelFormat = "yuv420p10le", DurationSeconds = 192 };
            var caps = new EncoderCapabilities { HasAv1Nvenc = true, HasHevcNvenc = true, HasX264 = true, HasCudaHwAccel = true };
            string args16x9 = VideoProcessor.BuildCropArgs(new CropJobOptions
            {
                Source = srcScope,
                Crop = fitScope,
                ForceFullScreen16x9 = true,
                SinglePassCompress = true,
                OutputResolution = OutputResolutionPreset.Auto,
                OutputPath = @"D:\Videos\scope_16x9.mkv"
            }, caps, @"D:\Videos\scope_16x9.priexo_tmp.mkv");
            AssertTrue(args16x9.Contains("-vf \"crop=2852:1604:494:0,setsar=1,setdar=16/9\""), "16:9 crop sets DAR 16:9");

            string args4kUp = VideoProcessor.BuildCropArgs(new CropJobOptions
            {
                Source = srcScope,
                Crop = fitScope,
                ForceFullScreen16x9 = true,
                AllowUpscale = true,
                SinglePassCompress = true,
                OutputResolution = OutputResolutionPreset.Uhd4K,
                OutputPath = @"D:\Videos\scope_4k.mkv"
            }, caps, @"D:\Videos\scope_4k.priexo_tmp.mkv");
            AssertTrue(args4kUp.Contains("-vf \"crop=2852:1604:494:0,scale=3840:2160:flags=lanczos,setsar=1,setdar=16/9\""), "4K upscale 16:9 crop sets 3840x2160 and DAR 16:9");

            // 8. Active-area fill-screen outputs true 16:9 pixels (SAR 1:1) for Windows Movies & TV compatibility
            int fw, fh;
            AssertTrue(VideoProcessor.ResolveFill16x9Dimensions(3840, 1604, OutputResolutionPreset.Auto, out fw, out fh) && fw == 3840 && fh == 2160, "Fill 3840x1604 -> exact 3840x2160");
            AssertTrue(VideoProcessor.ResolveFill16x9Dimensions(1920, 804, OutputResolutionPreset.Auto, out fw, out fh) && fw == 1920 && fh == 1080, "Fill 1920x804 -> exact 1920x1080");
            AssertTrue(VideoProcessor.ResolveFill16x9Dimensions(1440, 1080, OutputResolutionPreset.Auto, out fw, out fh) && fw == 1920 && fh == 1080, "Fill 1440x1080 -> exact 1920x1080");
            AssertTrue(!VideoProcessor.ResolveFill16x9Dimensions(2852, 1604, OutputResolutionPreset.Auto, out fw, out fh), "Fill leaves ~16:9 active box unscaled");
            string argsFill = VideoProcessor.BuildCropArgs(new CropJobOptions
            {
                Source = srcScope,
                Crop = croppedScope,
                ForceFullScreen16x9 = true,
                SinglePassCompress = true,
                OutputResolution = OutputResolutionPreset.Auto,
                OutputPath = @"D:\Videos\scope_fill.mkv"
            }, caps, @"D:\Videos\scope_fill.priexo_tmp.mkv");
            AssertTrue(argsFill.Contains("-vf \"crop=3840:1604:0:0,scale=3840:2160:flags=lanczos,setsar=1,setdar=16/9\""), "Fill 3840x1604 encodes real 3840x2160 pixels with SAR 1:1");
        }

        private static async Task TestFullScreen16x9CropAsync(FfmpegPaths ffmpeg)
        {
            string work = Path.Combine(Path.GetTempPath(), "Priexo16x9Test_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(work);
            try
            {
                string srcPath = Path.Combine(work, "cinemascope_239.mkv");
                string genArgs = string.Format(
                    CultureInfo.InvariantCulture,
                    "-y -f lavfi -i \"smptebars=s=640x268:r=24:d=3\" " +
                    "-f lavfi -i \"sine=frequency=440:sample_rate=48000:duration=3\" " +
                    "-c:v libx264 -preset ultrafast -pix_fmt yuv420p -c:a aac \"{0}\"",
                    srcPath);
                await RunCheckedFfmpegAsync(ffmpeg.FfmpegExe, genArgs);

                VideoInfo info = await VideoProcessor.ProbeVideoAsync(ffmpeg, srcPath, CancellationToken.None);
                CropBox detected = await BlackBarDetector.DetectAsync(ffmpeg, info, null, CancellationToken.None);
                CropBox fit16x9 = BlackBarDetector.FitBoxToAspectRatio(detected, 16.0 / 9.0);
                Console.WriteLine("  16:9 Fit: " + fit16x9.Diagnostics);
                AssertTrue(fit16x9.IsApproximately16x9, "Fitted box is ~16:9");

                EncoderCapabilities caps = await VideoProcessor.DetectEncodersAsync(ffmpeg, CancellationToken.None);
                string outPath = Path.Combine(work, "out_16x9.mkv");
                string tmpPath = VideoProcessor.BuildTempPath(outPath);
                string args = VideoProcessor.BuildCropArgs(new CropJobOptions
                {
                    Source = info,
                    Crop = fit16x9,
                    ForceFullScreen16x9 = true,
                    SinglePassCompress = true,
                    OutputResolution = OutputResolutionPreset.Auto,
                    OutputPath = outPath
                }, caps, tmpPath);

                JobResult res = await VideoProcessor.RunFfmpegJobAsync(ffmpeg, args, tmpPath, outPath, info.DurationSeconds, null, CancellationToken.None);
                AssertTrue(res.Success, "16:9 crop failed: " + res.ErrorMessage);
                double outAr = (double)res.OutputInfo.Width / res.OutputInfo.Height;
                AssertTrue(Math.Abs(outAr - (16.0 / 9.0)) <= 0.015, "Output pixel aspect ratio ~16:9 (got " + outAr + ")");

                // Also verify explicit 720p 16:9 upscale produces literal 1280x720 with exact DAR 16:9
                string out720 = Path.Combine(work, "out_16x9_720p.mkv");
                string tmp720 = VideoProcessor.BuildTempPath(out720);
                string args720 = VideoProcessor.BuildCropArgs(new CropJobOptions
                {
                    Source = info,
                    Crop = fit16x9,
                    ForceFullScreen16x9 = true,
                    AllowUpscale = true,
                    SinglePassCompress = true,
                    OutputResolution = OutputResolutionPreset.Hd720p,
                    OutputPath = out720
                }, caps, tmp720);
                JobResult res720 = await VideoProcessor.RunFfmpegJobAsync(ffmpeg, args720, tmp720, out720, info.DurationSeconds, null, CancellationToken.None);
                AssertTrue(res720.Success, "720p 16:9 crop failed: " + res720.ErrorMessage);
                AssertEqual(1280, res720.OutputInfo.Width, "720p 16:9 exact width");
                AssertEqual(720, res720.OutputInfo.Height, "720p 16:9 exact height");
                AssertTrue(res720.OutputInfo.DisplayAspectRatio == "16:9", "720p output DAR is exact 16:9 (got " + res720.OutputInfo.DisplayAspectRatio + ")");
            }
            finally
            {
                try { Directory.Delete(work, true); } catch { }
            }
        }

        private static async Task TestManualTightenBarsInsideSelectionAsync(FfmpegPaths ffmpeg)
        {
            string work = Path.Combine(Path.GetTempPath(), "PriexoTightenTest_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(work);
            try
            {
                // 640x360 video with 54px black bars top & bottom (active 640x252 @ y=54)
                string srcPath = Path.Combine(work, "letterbox_manual.mkv");
                string genArgs = string.Format(
                    CultureInfo.InvariantCulture,
                    "-y -f lavfi -i \"smptebars=s=640x252:r=24:d=4,pad=640:360:0:54:black\" " +
                    "-f lavfi -i \"sine=frequency=440:sample_rate=48000:duration=4\" " +
                    "-c:v libx264 -preset ultrafast -pix_fmt yuv420p -c:a aac \"{0}\"",
                    srcPath);
                await RunCheckedFfmpegAsync(ffmpeg.FfmpegExe, genArgs);

                VideoInfo info = await VideoProcessor.ProbeVideoAsync(ffmpeg, srcPath, CancellationToken.None);
                // User manually selects x=40..600 (w=560) and y=20..340 (h=320), leaving 34px black bars top & bottom
                var manualSel = new CropBox
                {
                    SourceWidth = 640,
                    SourceHeight = 360,
                    X = 40,
                    Y = 20,
                    Width = 560,
                    Height = 320
                };

                CropBox tightened = await BlackBarDetector.TightenBarsInsideBoxAsync(ffmpeg, info, manualSel, null, CancellationToken.None);
                Console.WriteLine("  Tightened: " + tightened.Diagnostics);

                // Must keep user's custom left/right crop (X=40, W=560) and strip remaining top/bottom black bars (Y~54, H~252)
                AssertEqual(40, tightened.X, "Manual X preserved");
                AssertEqual(560, tightened.Width, "Manual Width preserved (no forced 16:9 side crop)");
                AssertTrue(Math.Abs(tightened.Y - 54) <= 4, "Remaining top black bar removed (got Y=" + tightened.Y + ")");
                AssertTrue(Math.Abs(tightened.Height - 252) <= 6, "Remaining bottom black bar removed (got H=" + tightened.Height + ")");
            }
            finally
            {
                try { Directory.Delete(work, true); } catch { }
            }
        }

        private static void TestParseCropLines()
        {
            string log = "[Parsed_cropdetect_0 @ 001] x1:0 x2:7679 y1:551 y2:3768 w:7680 h:3216 x:0 y:552 pts:83 t:0.083000 limit:24.000000 crop=7680:3216:0:552";
            CropSample s = BlackBarDetector.ParseLastCropLine(log, 120.0);
            AssertTrue(s != null, "Sample should parse");
            AssertEqual(7680, s.Width, "Width");
            AssertEqual(3216, s.Height, "Height");
            AssertEqual(552, s.Y, "Y");
        }

        private static void TestTimestamps()
        {
            double s1, s2, s3;
            AssertTrue(VideoInfo.TryParseTimestamp("04:11.982", out s1), "MM:SS.mmm");
            AssertTrue(Math.Abs(s1 - 251.982) < 0.001, "MM:SS value");
            AssertTrue(VideoInfo.TryParseTimestamp("1:02:03.5", out s2), "HH:MM:SS.s");
            AssertTrue(Math.Abs(s2 - 3723.5) < 0.001, "HH:MM:SS value");
            AssertTrue(VideoInfo.TryParseTimestamp("90.25", out s3), "Seconds");
            AssertTrue(Math.Abs(s3 - 90.25) < 0.001, "Seconds value");
            AssertTrue(VideoInfo.FormatTimestamp(251.982) == "04:11.982", "Format MM:SS.mmm");
        }

        private static void TestCommandBuilders()
        {
            var src8k = new VideoInfo
            {
                FilePath = @"D:\Videos\test.mkv",
                Width = 7680,
                Height = 4320,
                PixelFormat = "yuv420p",
                DurationSeconds = 250,
                ColorRange = "tv",
                ColorSpace = "bt709",
                ColorTransfer = "bt709",
                ColorPrimaries = "bt709"
            };
            var src10bit = new VideoInfo
            {
                FilePath = @"D:\Videos\hdr.mkv",
                Width = 7680,
                Height = 4320,
                PixelFormat = "yuv420p10le",
                DurationSeconds = 250
            };

            var capsFull = new EncoderCapabilities { HasAv1Nvenc = true, HasHevcNvenc = true, HasH264Nvenc = true, HasX265 = true, HasX264 = true, HasFfv1 = true, HasCudaHwAccel = true };
            var capsOnlyH264NvAndX265 = new EncoderCapabilities { HasH264Nvenc = true, HasX265 = true, HasX264 = true };
            var crop = new CropBox { SourceWidth = 7680, SourceHeight = 4320, X = 0, Y = 552, Width = 7680, Height = 3216 };

            // 1. True Lossless 8K Crop -> resolves to hevc_nvenc -tune lossless
            string llCropArgs = VideoProcessor.BuildCropArgs(new CropJobOptions
            {
                Source = src8k,
                Crop = crop,
                TrueLossless = true,
                Encoder = EncoderChoice.Auto,
                OutputPath = @"D:\Videos\test_cropped.mkv"
            }, capsFull, @"D:\Videos\test_cropped.priexo_tmp.mkv");

            AssertTrue(llCropArgs.Contains("crop=7680:3216:0:552"), "llCropArgs has crop filter");
            AssertTrue(llCropArgs.Contains("-c:v hevc_nvenc -preset p5 -tune lossless -rc constqp -qp 0 -pix_fmt yuv420p"), "llCropArgs uses hevc_nvenc lossless");
            AssertTrue(llCropArgs.Contains("-c:a copy"), "llCropArgs copies audio");

            // 2. 8K without HEVC NVENC must skip H264 NVENC (4K max) and pick x265 lossless=1
            AssertTrue(VideoProcessor.ResolveLosslessEncoder(EncoderChoice.Auto, capsOnlyH264NvAndX265, 7680, 3216) == EncoderChoice.X265Cpu,
                "8K lossless skips h264_nvenc");

            // 3. 10-bit lossless uses p010le on HEVC NVENC
            string ll10Args = VideoProcessor.BuildCompressArgs(new CompressJobOptions
            {
                Source = src10bit,
                TrueLossless = true,
                Encoder = EncoderChoice.Auto,
                OutputPath = @"D:\Videos\hdr_compressed.mkv"
            }, capsFull, @"D:\Videos\hdr_compressed.priexo_tmp.mkv");
            AssertTrue(ll10Args.Contains("-c:v hevc_nvenc -preset p5 -tune lossless -rc constqp -qp 0 -pix_fmt p010le"), "10-bit lossless uses p010le");

            // 4. VBR 24M Compress -> av1_nvenc multipass
            string vbrCompArgs = VideoProcessor.BuildCompressArgs(new CompressJobOptions
            {
                Source = src8k,
                TrueLossless = false,
                Encoder = EncoderChoice.Auto,
                TargetBitrateMbps = 24,
                MaxBitrateMbps = 36,
                BufferSizeMbps = 48,
                MultipassFullres = true,
                SpatialAq = true,
                OutputPath = @"D:\Videos\test_compressed.mkv"
            }, capsFull, @"D:\Videos\test_compressed.priexo_tmp.mkv");
            AssertTrue(vbrCompArgs.Contains("-c:v av1_nvenc -preset p6 -rc vbr -b:v 24M -maxrate 36M -bufsize 48M"), "vbrCompArgs 24M");
            AssertTrue(vbrCompArgs.Contains("-multipass fullres"), "vbrCompArgs multipass");

            // 5. Frame-Exact Lossless Trim (uses post-input -ss 10 -t 55)
            string llTrimArgs = VideoProcessor.BuildTrimArgs(new TrimJobOptions
            {
                Source = src8k,
                TrueLossless = true,
                Trim = new TrimRange { Enabled = true, StartSeconds = 10, EndSeconds = 65, StreamCopy = false },
                OutputPath = @"D:\Videos\test_trimmed.mkv"
            }, capsFull, @"D:\Videos\test_trimmed.priexo_tmp.mkv");
            AssertTrue(llTrimArgs.Contains("-ss 10 -t 55"), "llTrimArgs exact range (-ss 10 -t 55)");
            AssertTrue(llTrimArgs.Contains("-tune lossless -rc constqp -qp 0"), "llTrimArgs lossless");

            // 6. Frame-Exact Lossless Trim with pre-seek (>10s)
            string llTrimFarArgs = VideoProcessor.BuildTrimArgs(new TrimJobOptions
            {
                Source = src8k,
                TrueLossless = true,
                Trim = new TrimRange { Enabled = true, StartSeconds = 50, EndSeconds = 80, StreamCopy = false },
                OutputPath = @"D:\Videos\test_trimmed_far.mkv"
            }, capsFull, @"D:\Videos\test_trimmed_far.priexo_tmp.mkv");
            AssertTrue(llTrimFarArgs.Contains("-ss 40 -i ") && llTrimFarArgs.Contains("-ss 10 -t 30"), "llTrimFarArgs 2-step seek");
        }

        private static void TestAutoResolutionAndSmartBitrate()
        {
            int outW, outH;
            bool scaledAuto = VideoProcessor.ResolveOutputDimensions(3840, 1604, OutputResolutionPreset.Auto, out outW, out outH);
            AssertTrue(!scaledAuto && outW == 3840 && outH == 1604, "Auto preserves exact cropped resolution");

            bool scaled1080 = VideoProcessor.ResolveOutputDimensions(3840, 1604, OutputResolutionPreset.Fhd1080p, out outW, out outH);
            AssertTrue(scaled1080 && outW == 1920 && outH == 802, "1080p scales cinemascope cleanly to 1920x802");

            var src515Mb4k = new VideoInfo
            {
                FilePath = @"D:\DOWNLOADS\03 - Tere Pyaar.mkv",
                Width = 3840,
                Height = 2160,
                PixelFormat = "yuv420p10le",
                DurationSeconds = 332.882,
                FileSizeBytes = 539810591,
                BitrateBps = 12973022,
                HasAudio = true
            };
            double smartCropMbps = VideoProcessor.ComputeSmartTargetBitrateMbps(src515Mb4k, 3840, 1604, compressSmaller: false);
            AssertTrue(smartCropMbps >= 6.0 && smartCropMbps <= 12.0, "Smart 4K crop bitrate stays compact (got " + smartCropMbps + " Mbps)");
            double smartCompMbps = VideoProcessor.ComputeSmartTargetBitrateMbps(src515Mb4k, 3840, 2160, compressSmaller: true);
            AssertTrue(smartCompMbps >= 5.0 && smartCompMbps <= 10.5, "Smart 4K compress bitrate stays compact (got " + smartCompMbps + " Mbps)");

            var src8kHigh = new VideoInfo
            {
                Width = 7680,
                Height = 4320,
                DurationSeconds = 250,
                BitrateBps = 80000000,
                HasAudio = true
            };
            double smart8k = VideoProcessor.ComputeSmartTargetBitrateMbps(src8kHigh, 7680, 3216, compressSmaller: false);
            AssertTrue(Math.Abs(smart8k - 24.0) < 0.01, "8K smart bitrate caps at 24M (got " + smart8k + ")");

            var capsFull = new EncoderCapabilities { HasAv1Nvenc = true, HasHevcNvenc = true, HasH264Nvenc = true, HasX265 = true, HasX264 = true, HasCudaHwAccel = true };
            var crop = new CropBox { SourceWidth = 3840, SourceHeight = 2160, X = 0, Y = 278, Width = 3840, Height = 1604 };
            string smartCropArgs = VideoProcessor.BuildCropArgs(new CropJobOptions
            {
                Source = src515Mb4k,
                Crop = crop,
                TrueLossless = false,
                SinglePassCompress = true,
                TargetBitrateMbps = 0,
                OutputResolution = OutputResolutionPreset.Auto,
                Encoder = EncoderChoice.Auto,
                OutputPath = @"D:\DOWNLOADS\03 - Tere Pyaar_cropped.mkv"
            }, capsFull, @"D:\DOWNLOADS\03 - Tere Pyaar_cropped.priexo_tmp.mkv");

            AssertTrue(smartCropArgs.Contains("-vf \"crop=3840:1604:0:278\""), "Smart Auto crop matches cropped resolution without scale");
            AssertTrue(!smartCropArgs.Contains("scale="), "Auto resolution adds no scale filter");
            AssertTrue(smartCropArgs.Contains("-c:v av1_nvenc") && smartCropArgs.Contains("-pix_fmt p010le"), "10-bit smart VBR uses AV1 p010le");
            AssertTrue(!smartCropArgs.Contains("-qp 0"), "Smart Auto crop does not bloat with qp 0");

            string scaledCompArgs = VideoProcessor.BuildCompressArgs(new CompressJobOptions
            {
                Source = src515Mb4k,
                OutputResolution = OutputResolutionPreset.Fhd1080p,
                Encoder = EncoderChoice.Auto,
                OutputPath = @"D:\DOWNLOADS\out_1080.mkv"
            }, capsFull, @"D:\DOWNLOADS\out_1080.priexo_tmp.mkv");
            AssertTrue(scaledCompArgs.Contains("-vf \"scale=1920:1080:flags=lanczos\""), "Explicit non-Auto compress scales accurately");
        }

        private static void TestParseFfprobe()
        {
            string sample = @"[STREAM]
codec_type=video
codec_name=av1
width=7680
height=4320
pix_fmt=yuv420p
color_range=tv
color_space=bt709
color_transfer=bt709
color_primaries=bt709
avg_frame_rate=60/1
TAG:NUMBER_OF_FRAMES=15115
[/STREAM]
[STREAM]
codec_type=audio
codec_name=aac
channels=2
sample_rate=44100
[/STREAM]
[FORMAT]
filename=test.mkv
duration=251.982000
size=840391388
bit_rate=26680997
[/FORMAT]";
            VideoInfo info = VideoProcessor.ParseFfprobeOutput(sample, "test.mkv");
            AssertEqual(7680, info.Width, "Width");
            AssertEqual(4320, info.Height, "Height");
            AssertTrue(Math.Abs(info.Fps - 60.0) < 0.01, "Fps");
            AssertTrue(info.HasAudio && info.AudioCodec == "aac", "Audio");
        }

        private static async Task TestEndToEndFfmpegAsync(FfmpegPaths ffmpeg)
        {
            string work = Path.Combine(Path.GetTempPath(), "PriexoTest_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(work);
            try
            {
                string srcVideo = Path.Combine(work, "synthetic_letterbox.mkv");
                string genArgs = string.Format(
                    CultureInfo.InvariantCulture,
                    "-y -f lavfi -i \"smptebars=s=1920x804:r=15:d=13,pad=1920:1080:0:138:black,drawbox=x=700:y=960:w=520:h=70:color=white:t=fill:enable='between(t,3.0,6.0)'\" -f lavfi -i \"sine=frequency=440:duration=13\" -c:v libx264 -preset ultrafast -pix_fmt yuv420p -c:a aac \"{0}\"",
                    srcVideo);

                await RunCheckedFfmpegAsync(ffmpeg.FfmpegExe, genArgs);

                VideoInfo probed = await VideoProcessor.ProbeVideoAsync(ffmpeg, srcVideo, CancellationToken.None);
                EncoderCapabilities caps = await VideoProcessor.DetectEncodersAsync(ffmpeg, CancellationToken.None);
                CropBox detected = await BlackBarDetector.DetectAsync(ffmpeg, probed, null, CancellationToken.None);
                Console.WriteLine("  Detected: " + detected.Diagnostics);

                AssertEqual(0, detected.X, "Detected X");
                AssertTrue(Math.Abs(detected.Y - 138) <= 4, "Detected Y near 138");
                AssertEqual(1920, detected.Width, "Detected Width");
                AssertTrue(Math.Abs(detected.Height - 804) <= 6, "Detected Height near 804");
                AssertTrue(detected.Diagnostics.Contains("Ignored"), "Should log ignored overlay samples");

                // 1. True Mathematical Lossless Crop
                string croppedPath = Path.Combine(work, "cropped_lossless.mkv");
                string cropTmp = VideoProcessor.BuildTempPath(croppedPath);
                string cropArgs = VideoProcessor.BuildCropArgs(new CropJobOptions
                {
                    Source = probed,
                    Crop = detected,
                    TrueLossless = true,
                    Encoder = EncoderChoice.Auto,
                    OutputPath = croppedPath
                }, caps, cropTmp);

                JobResult cropRes = await VideoProcessor.RunFfmpegJobAsync(ffmpeg, cropArgs, cropTmp, croppedPath, probed.DurationSeconds, null, CancellationToken.None);
                AssertTrue(cropRes.Success, "Lossless crop failed: " + cropRes.ErrorMessage);
                AssertEqual(detected.Width, cropRes.OutputInfo.Width, "Cropped Width");
                AssertEqual(detected.Height, cropRes.OutputInfo.Height, "Cropped Height");

                string cropQual = await VideoProcessor.VerifyQualityAsync(ffmpeg, croppedPath, srcVideo, detected, 0, CancellationToken.None);
                Console.WriteLine("  Lossless Crop Quality: " + cropQual);
                AssertTrue(cropQual != null && cropQual.Contains("Bit-Exact Lossless"), "Crop must verify PSNR: inf / Bit-Exact Lossless");

                // 2. True Mathematical Lossless Compress
                string llCompPath = Path.Combine(work, "compressed_lossless.mkv");
                string llCompTmp = VideoProcessor.BuildTempPath(llCompPath);
                string llCompArgs = VideoProcessor.BuildCompressArgs(new CompressJobOptions
                {
                    Source = cropRes.OutputInfo,
                    TrueLossless = true,
                    Encoder = EncoderChoice.Auto,
                    OutputPath = llCompPath
                }, caps, llCompTmp);

                JobResult llCompRes = await VideoProcessor.RunFfmpegJobAsync(ffmpeg, llCompArgs, llCompTmp, llCompPath, cropRes.OutputInfo.DurationSeconds, null, CancellationToken.None);
                AssertTrue(llCompRes.Success, "Lossless compress failed: " + llCompRes.ErrorMessage);
                string llCompQual = await VideoProcessor.VerifyQualityAsync(ffmpeg, llCompPath, croppedPath, null, 0, CancellationToken.None);
                Console.WriteLine("  Lossless Compress Quality: " + llCompQual);
                AssertTrue(llCompQual != null && llCompQual.Contains("Bit-Exact Lossless"), "Compress must verify PSNR: inf / Bit-Exact Lossless");

                // 3. Visually Lossless 24M VBR Compress
                string vbrCompPath = Path.Combine(work, "compressed_vbr.mkv");
                string vbrCompTmp = VideoProcessor.BuildTempPath(vbrCompPath);
                string vbrCompArgs = VideoProcessor.BuildCompressArgs(new CompressJobOptions
                {
                    Source = cropRes.OutputInfo,
                    TrueLossless = false,
                    Encoder = EncoderChoice.Auto,
                    TargetBitrateMbps = 6,
                    MaxBitrateMbps = 9,
                    BufferSizeMbps = 12,
                    MultipassFullres = true,
                    SpatialAq = true,
                    OutputPath = vbrCompPath
                }, caps, vbrCompTmp);

                JobResult vbrRes = await VideoProcessor.RunFfmpegJobAsync(ffmpeg, vbrCompArgs, vbrCompTmp, vbrCompPath, cropRes.OutputInfo.DurationSeconds, null, CancellationToken.None);
                AssertTrue(vbrRes.Success, "VBR compress failed: " + vbrRes.ErrorMessage);
                string vbrQual = await VideoProcessor.VerifyQualityAsync(ffmpeg, vbrCompPath, croppedPath, null, 0, CancellationToken.None);
                Console.WriteLine("  VBR Compress Quality: " + vbrQual);
                AssertTrue(vbrQual != null && vbrQual.Contains("SSIM All:"), "VBR SSIM verified");

                // 4. Lossless Stream-Copy Trim + Frame-Exact Lossless Trim
                string trimCopyPath = Path.Combine(work, "trimmed_copy.mkv");
                string trimCopyTmp = VideoProcessor.BuildTempPath(trimCopyPath);
                string trimCopyArgs = VideoProcessor.BuildTrimArgs(new TrimJobOptions
                {
                    Source = llCompRes.OutputInfo,
                    Trim = new TrimRange { Enabled = true, StartSeconds = 2.0, EndSeconds = 6.0, StreamCopy = true },
                    OutputPath = trimCopyPath
                }, caps, trimCopyTmp);
                JobResult trimCopyRes = await VideoProcessor.RunFfmpegJobAsync(ffmpeg, trimCopyArgs, trimCopyTmp, trimCopyPath, 4.0, null, CancellationToken.None);
                AssertTrue(trimCopyRes.Success, "Trim stream-copy failed: " + trimCopyRes.ErrorMessage);

                string trimExactPath = Path.Combine(work, "trimmed_exact_lossless.mkv");
                string trimExactTmp = VideoProcessor.BuildTempPath(trimExactPath);
                string trimExactArgs = VideoProcessor.BuildTrimArgs(new TrimJobOptions
                {
                    Source = llCompRes.OutputInfo,
                    TrueLossless = true,
                    Trim = new TrimRange { Enabled = true, StartSeconds = 2.0, EndSeconds = 5.0, StreamCopy = false },
                    OutputPath = trimExactPath
                }, caps, trimExactTmp);
                JobResult trimExactRes = await VideoProcessor.RunFfmpegJobAsync(ffmpeg, trimExactArgs, trimExactTmp, trimExactPath, 3.0, null, CancellationToken.None);
                AssertTrue(trimExactRes.Success, "Frame-exact lossless trim failed: " + trimExactRes.ErrorMessage);
                AssertTrue(Math.Abs(trimExactRes.OutputInfo.DurationSeconds - 3.0) < 0.25, "Exact trim duration ~3.0s (got " + trimExactRes.OutputInfo.DurationSeconds + ")");
                string trimQual = await VideoProcessor.VerifyQualityAsync(ffmpeg, trimExactPath, llCompPath, null, 2.0, CancellationToken.None);
                Console.WriteLine("  Frame-Exact Lossless Trim Quality: " + trimQual);
                AssertTrue(trimQual != null && trimQual.Contains("Bit-Exact Lossless"), "Frame-exact trim must verify PSNR: inf / Bit-Exact Lossless");
            }
            finally
            {
                try { Directory.Delete(work, true); } catch { }
            }
        }

        private static void TestTempWorkingFileDetection()
        {
            AssertTrue(VideoProcessor.IsTempWorkingFile(@"D:\DOWNLOADS\03 - Tere Pyaar_cropped.priexo_tmp.mkv"), "Detects .priexo_tmp working file");
            AssertTrue(!VideoProcessor.IsTempWorkingFile(@"D:\DOWNLOADS\03 - Tere Pyaar.mkv"), "Allows normal source video file");
            AssertTrue(!VideoProcessor.IsTempWorkingFile(""), "Handles empty path");
        }

        private static async Task TestTenBitLosslessDetectionAndCropAsync(FfmpegPaths ffmpeg)
        {
            string work = Path.Combine(Path.GetTempPath(), "PriexoTest10Bit_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(work);
            try
            {
                string srcPath = Path.Combine(work, "sample_10bit_bars.mkv");
                string genArgs = string.Format(
                    CultureInfo.InvariantCulture,
                    "-y -f lavfi -i \"testsrc2=size=640x252:rate=24:duration=4\" " +
                    "-f lavfi -i \"sine=frequency=440:sample_rate=48000:duration=4\" " +
                    "-vf \"pad=640:360:0:54:black,format=yuv420p10le\" " +
                    "-c:v libx265 -pix_fmt yuv420p10le -crf 18 -c:a aac \"{0}\"",
                    srcPath);
                await RunCheckedFfmpegAsync(ffmpeg.FfmpegExe, genArgs);

                VideoInfo info = await VideoProcessor.ProbeVideoAsync(ffmpeg, srcPath, CancellationToken.None);
                AssertEqual(640, info.Width, "10-bit input width");
                AssertEqual(360, info.Height, "10-bit input height");
                AssertTrue(info.IsTenBit, "10-bit pixel format detected: " + info.PixelFormat);

                CropBox crop = await BlackBarDetector.DetectAsync(ffmpeg, info, null, CancellationToken.None);
                Console.WriteLine("  10-bit Detected Crop: " + crop.FfmpegFilter + " (" + crop.Diagnostics + ")");
                AssertTrue(crop.HasBarsToRemove, "Must detect 10-bit black bars instead of returning full frame");
                AssertTrue(crop.Y >= 50 && crop.Y <= 58, "10-bit top bar ~54px (got " + crop.Y + ")");
                AssertTrue(crop.Height >= 248 && crop.Height <= 256, "10-bit active height ~252px (got " + crop.Height + ")");

                EncoderCapabilities caps = await VideoProcessor.DetectEncodersAsync(ffmpeg, CancellationToken.None);
                string outPath = Path.Combine(work, "cropped_10bit_lossless.mkv");
                string tmpPath = VideoProcessor.BuildTempPath(outPath);
                string cropArgs = VideoProcessor.BuildCropArgs(new CropJobOptions
                {
                    Source = info,
                    Crop = crop,
                    TrueLossless = true,
                    Encoder = EncoderChoice.Auto,
                    VerifyQuality = true,
                    OutputPath = outPath
                }, caps, tmpPath);

                JobResult res = await VideoProcessor.RunFfmpegJobAsync(ffmpeg, cropArgs, tmpPath, outPath, info.DurationSeconds, null, CancellationToken.None);
                AssertTrue(res.Success, "10-bit lossless crop failed: " + res.ErrorMessage);
                AssertEqual(crop.Height, res.OutputInfo.Height, "10-bit cropped height matches detected box");

                string qual = await VideoProcessor.VerifyQualityAsync(ffmpeg, outPath, srcPath, crop, 0, CancellationToken.None);
                Console.WriteLine("  10-bit Lossless Crop Quality: " + qual);
                AssertTrue(qual != null && qual.Contains("Bit-Exact Lossless"), "10-bit crop must verify PSNR: inf / Bit-Exact Lossless");
            }
            finally
            {
                try { Directory.Delete(work, true); } catch { }
            }
        }

        private static void TestAttachedPicStreamSafety()
        {
            string ffprobeSample = @"[STREAM]
index=0
codec_type=video
codec_name=mjpeg
width=1280
height=720
DISPOSITION:attached_pic=1
[/STREAM]
[STREAM]
index=1
codec_type=video
codec_name=av1
width=7680
height=4320
pix_fmt=yuv420p
avg_frame_rate=60/1
DISPOSITION:attached_pic=0
[/STREAM]
[FORMAT]
duration=285.652
size=893650000
bit_rate=25042000
[/FORMAT]";
            VideoInfo info = VideoProcessor.ParseFfprobeOutput(ffprobeSample, @"D:\DOWNLOADS\viral_8k.mp4");
            AssertEqual(7680, info.Width, "AttachedPic stream must be skipped so real 8K width is probed");
            AssertEqual(4320, info.Height, "AttachedPic stream must be skipped so real 8K height is probed");

            var caps = new EncoderCapabilities { HasAv1Nvenc = true, HasHevcNvenc = true, HasX264 = true, HasCudaHwAccel = true };
            var crop = new CropBox { SourceWidth = 7680, SourceHeight = 4320, X = 0, Y = 552, Width = 7680, Height = 3216 };
            string cropArgs = VideoProcessor.BuildCropArgs(new CropJobOptions
            {
                Source = info,
                Crop = crop,
                SinglePassCompress = true,
                OutputResolution = OutputResolutionPreset.Auto,
                OutputPath = @"D:\DOWNLOADS\out.mkv"
            }, caps, @"D:\DOWNLOADS\out.priexo_tmp.mkv");

            AssertTrue(cropArgs.Contains("-map 0:V -map 0:a? -map 0:s?"), "Crop must use -map 0:V to exclude attached_pic cover art");
            AssertTrue(!cropArgs.Contains(" -map 0 "), "Crop must not use raw -map 0");
        }

        private static async Task TestAttachedPicCoverArtCropAsync(FfmpegPaths ffmpeg)
        {
            string work = Path.Combine(Path.GetTempPath(), "PriexoCoverArtTest_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(work);
            try
            {
                string srcMp4 = Path.Combine(work, "mp4_with_cover.mp4");
                string genArgs = string.Format(
                    CultureInfo.InvariantCulture,
                    "-y -f lavfi -i \"smptebars=s=640x252:r=24:d=3,pad=640:360:0:54:black\" " +
                    "-f lavfi -i \"sine=frequency=440:sample_rate=48000:duration=3\" " +
                    "-f lavfi -i \"color=c=red:s=160x120:r=1:d=1\" " +
                    "-map 0:v -map 1:a -map 2:v " +
                    "-c:v:0 libx264 -preset ultrafast -pix_fmt yuv420p " +
                    "-c:a aac " +
                    "-c:v:1 mjpeg -disposition:v:1 attached_pic \"{0}\"",
                    srcMp4);
                await RunCheckedFfmpegAsync(ffmpeg.FfmpegExe, genArgs);

                VideoInfo info = await VideoProcessor.ProbeVideoAsync(ffmpeg, srcMp4, CancellationToken.None);
                AssertEqual(640, info.Width, "Cover-art MP4 width");
                AssertEqual(360, info.Height, "Cover-art MP4 height");

                CropBox crop = await BlackBarDetector.DetectAsync(ffmpeg, info, null, CancellationToken.None);
                AssertTrue(crop.HasBarsToRemove, "Detects bars cleanly despite cover art");

                EncoderCapabilities caps = await VideoProcessor.DetectEncodersAsync(ffmpeg, CancellationToken.None);
                string outPath = Path.Combine(work, "cropped_cover.mkv");
                string tmpPath = VideoProcessor.BuildTempPath(outPath);
                string cropArgs = VideoProcessor.BuildCropArgs(new CropJobOptions
                {
                    Source = info,
                    Crop = crop,
                    SinglePassCompress = true,
                    OutputResolution = OutputResolutionPreset.Auto,
                    OutputPath = outPath
                }, caps, tmpPath);

                JobResult res = await VideoProcessor.RunFfmpegJobAsync(ffmpeg, cropArgs, tmpPath, outPath, info.DurationSeconds, null, CancellationToken.None);
                AssertTrue(res.Success, "Cropping MP4 with attached_pic must succeed cleanly: " + res.ErrorMessage);
                AssertEqual(crop.Width, res.OutputInfo.Width, "Output cropped width matches");
                AssertEqual(crop.Height, res.OutputInfo.Height, "Output cropped height matches");
            }
            finally
            {
                try { Directory.Delete(work, true); } catch { }
            }
        }

        private static async Task RunCheckedFfmpegAsync(string exe, string args)
        {
            var psi = new ProcessStartInfo
            {
                FileName = exe,
                Arguments = args,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            using (var p = Process.Start(psi))
            {
                string err = await p.StandardError.ReadToEndAsync().ConfigureAwait(false);
                p.WaitForExit();
                if (p.ExitCode != 0) throw new Exception("FFmpeg helper failed: " + err);
            }
        }
    }
}
