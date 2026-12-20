using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace PriexoVideoCropper.Core
{
    public static class VideoProcessor
    {
        private static readonly Regex KvLineRegex = new Regex(@"^(?<k>[a-zA-Z0-9_:\-]+)=(?<v>.*)$", RegexOptions.Compiled);
        private static readonly Regex SsimLineRegex = new Regex(@"SSIM\s+Y:(?<y>[0-9.]+)\s+\([^)]+\)\s+U:(?<u>[0-9.]+)\s+\([^)]+\)\s+V:(?<v>[0-9.]+)\s+\([^)]+\)\s+All:(?<all>[0-9.]+)\s+\((?<db>[^)]+)\)", RegexOptions.Compiled);
        private static readonly Regex PsnrLineRegex = new Regex(@"PSNR\s+y:(?<y>[^\s]+)\s+u:(?<u>[^\s]+)\s+v:(?<v>[^\s]+)\s+average:(?<avg>[^\s]+)", RegexOptions.Compiled);

        public static async Task<VideoInfo> ProbeVideoAsync(FfmpegPaths ffmpeg, string filePath, CancellationToken ct)
        {
            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
                throw new FileNotFoundException("Video file not found.", filePath);

            string args = string.Format(
                CultureInfo.InvariantCulture,
                "-v error -show_entries format=filename,duration,size,bit_rate -show_entries stream=index,codec_type,codec_name,width,height,sample_aspect_ratio,display_aspect_ratio,r_frame_rate,avg_frame_rate,pix_fmt,color_range,color_space,color_transfer,color_primaries,channels,sample_rate,nb_frames:stream_disposition=attached_pic:stream_tags=DURATION,NUMBER_OF_FRAMES,BPS \"{0}\"",
                filePath);

            string stdout = await RunStdoutAsync(ffmpeg.FfprobeExe, args, ct).ConfigureAwait(false);
            return ParseFfprobeOutput(stdout, filePath);
        }

        public static VideoInfo ParseFfprobeOutput(string stdout, string filePath)
        {
            var info = new VideoInfo
            {
                FilePath = filePath,
                FileName = Path.GetFileName(filePath),
                FileSizeBytes = File.Exists(filePath) ? new FileInfo(filePath).Length : 0
            };

            string currentCodecType = "";
            bool capturedVideo = false;
            bool capturedAudio = false;
            double videoTagDuration = 0;

            string[] blocks = stdout.Split(new[] { "[STREAM]", "[/STREAM]", "[FORMAT]", "[/FORMAT]" }, StringSplitOptions.RemoveEmptyEntries);
            foreach (string rawBlock in blocks)
            {
                var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (string line in rawBlock.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    Match m = KvLineRegex.Match(line);
                    if (m.Success)
                    {
                        dict[m.Groups["k"].Value] = m.Groups["v"].Value.Trim();
                    }
                }
                if (dict.Count == 0) continue;

                if (dict.TryGetValue("codec_type", out currentCodecType))
                {
                    bool isAttachedPic = GetVal(dict, "DISPOSITION:attached_pic") == "1";
                    if (currentCodecType == "video" && !capturedVideo && !isAttachedPic)
                    {
                        capturedVideo = true;
                        info.VideoCodec = GetVal(dict, "codec_name");
                        info.Width = ParseInt(GetVal(dict, "width"));
                        info.Height = ParseInt(GetVal(dict, "height"));
                        info.PixelFormat = GetVal(dict, "pix_fmt");
                        info.ColorRange = NormalizeColorTag(GetVal(dict, "color_range"));
                        info.ColorSpace = NormalizeColorTag(GetVal(dict, "color_space"));
                        info.ColorTransfer = NormalizeColorTag(GetVal(dict, "color_transfer"));
                        info.ColorPrimaries = NormalizeColorTag(GetVal(dict, "color_primaries"));
                        info.SampleAspectRatio = NormalizeColorTag(GetVal(dict, "sample_aspect_ratio"));
                        info.DisplayAspectRatio = NormalizeColorTag(GetVal(dict, "display_aspect_ratio"));

                        string fpsRaw = GetVal(dict, "avg_frame_rate");
                        if (string.IsNullOrEmpty(fpsRaw) || fpsRaw == "0/0")
                            fpsRaw = GetVal(dict, "r_frame_rate");
                        info.FpsExpression = fpsRaw;
                        info.Fps = ParseFraction(fpsRaw);

                        long nb = ParseLong(GetVal(dict, "nb_frames"));
                        if (nb <= 0) nb = ParseLong(GetVal(dict, "TAG:NUMBER_OF_FRAMES"));
                        info.EstimatedFrames = nb;

                        TimeSpan tagTs;
                        if (TimeSpan.TryParse(GetVal(dict, "TAG:DURATION"), CultureInfo.InvariantCulture, out tagTs))
                            videoTagDuration = tagTs.TotalSeconds;
                    }
                    else if (currentCodecType == "audio" && !capturedAudio)
                    {
                        capturedAudio = true;
                        info.HasAudio = true;
                        info.AudioCodec = GetVal(dict, "codec_name");
                        info.AudioChannels = ParseInt(GetVal(dict, "channels"));
                        info.AudioSampleRate = ParseInt(GetVal(dict, "sample_rate"));
                    }
                    else if (currentCodecType == "subtitle")
                    {
                        info.HasSubtitles = true;
                    }
                }
                else if (dict.ContainsKey("filename") || dict.ContainsKey("duration"))
                {
                    double dur = ParseDouble(GetVal(dict, "duration"));
                    if (dur > 0) info.DurationSeconds = dur;
                    long sz = ParseLong(GetVal(dict, "size"));
                    if (sz > 0) info.FileSizeBytes = sz;
                    long br = ParseLong(GetVal(dict, "bit_rate"));
                    if (br > 0) info.BitrateBps = br;
                }
            }

            if (info.DurationSeconds <= 0 && videoTagDuration > 0)
                info.DurationSeconds = videoTagDuration;
            if (info.EstimatedFrames <= 0 && info.DurationSeconds > 0 && info.Fps > 0)
                info.EstimatedFrames = (long)Math.Round(info.DurationSeconds * info.Fps);
            if (info.BitrateBps <= 0 && info.FileSizeBytes > 0 && info.DurationSeconds > 0)
                info.BitrateBps = (long)(info.FileSizeBytes * 8.0 / info.DurationSeconds);

            if (info.Width <= 0 || info.Height <= 0)
                throw new InvalidOperationException("No valid video stream found in: " + filePath);

            return info;
        }

        public static async Task<EncoderCapabilities> DetectEncodersAsync(FfmpegPaths ffmpeg, CancellationToken ct)
        {
            var caps = new EncoderCapabilities();
            string encOut = await RunStdoutAsync(ffmpeg.FfmpegExe, "-hide_banner -encoders", ct).ConfigureAwait(false);
            string hwOut = await RunStdoutAsync(ffmpeg.FfmpegExe, "-hide_banner -hwaccels", ct).ConfigureAwait(false);

            caps.HasCudaHwAccel = hwOut.IndexOf("cuda", StringComparison.OrdinalIgnoreCase) >= 0;
            caps.HasSvtAv1 = encOut.IndexOf("libsvtav1", StringComparison.OrdinalIgnoreCase) >= 0;
            caps.HasX265 = encOut.IndexOf("libx265", StringComparison.OrdinalIgnoreCase) >= 0;
            caps.HasX264 = encOut.IndexOf("libx264", StringComparison.OrdinalIgnoreCase) >= 0;
            caps.HasFfv1 = encOut.IndexOf("ffv1", StringComparison.OrdinalIgnoreCase) >= 0;

            bool listedAv1Nvenc = encOut.IndexOf("av1_nvenc", StringComparison.OrdinalIgnoreCase) >= 0;
            bool listedHevcNvenc = encOut.IndexOf("hevc_nvenc", StringComparison.OrdinalIgnoreCase) >= 0;
            bool listedH264Nvenc = encOut.IndexOf("h264_nvenc", StringComparison.OrdinalIgnoreCase) >= 0;

            if (listedAv1Nvenc) caps.HasAv1Nvenc = await ProbeEncoderAsync(ffmpeg.FfmpegExe, "av1_nvenc", ct).ConfigureAwait(false);
            if (listedHevcNvenc) caps.HasHevcNvenc = await ProbeEncoderAsync(ffmpeg.FfmpegExe, "hevc_nvenc", ct).ConfigureAwait(false);
            if (listedH264Nvenc) caps.HasH264Nvenc = await ProbeEncoderAsync(ffmpeg.FfmpegExe, "h264_nvenc", ct).ConfigureAwait(false);

            return caps;
        }

        private static async Task<bool> ProbeEncoderAsync(string ffmpegExe, string encoderName, CancellationToken ct)
        {
            try
            {
                string args = string.Format(
                    CultureInfo.InvariantCulture,
                    "-v error -f lavfi -i color=c=black:s=256x256:d=0.1 -frames:v 2 -c:v {0} -f null -",
                    encoderName);
                var psi = new ProcessStartInfo
                {
                    FileName = ffmpegExe,
                    Arguments = args,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                };
                using (var p = Process.Start(psi))
                {
                    await Task.Run(() => p.WaitForExit(5000), ct).ConfigureAwait(false);
                    return p.HasExited && p.ExitCode == 0;
                }
            }
            catch
            {
                return false;
            }
        }

        public static EncoderChoice ResolveEncoder(EncoderChoice requested, EncoderCapabilities caps, int width = 0, int height = 0)
        {
            if (requested != EncoderChoice.Auto) return requested;
            bool exceeds4K = width > 4096 || height > 4096;
            if (caps != null)
            {
                if (caps.HasAv1Nvenc) return EncoderChoice.Av1Nvenc;
                if (caps.HasHevcNvenc) return EncoderChoice.HevcNvenc;
                if (!exceeds4K && caps.HasH264Nvenc) return EncoderChoice.H264Nvenc;
                if (caps.HasSvtAv1) return EncoderChoice.SvtAv1Cpu;
                if (caps.HasX265) return EncoderChoice.X265Cpu;
            }
            return EncoderChoice.X264Cpu;
        }

        /// <summary>
        /// Resolves a true mathematically lossless video encoder (PSNR = inf) for 8K or any resolution.
        /// Note: AV1 NVENC and SVT-AV1 do not support bit-exact lossless; HEVC NVENC (up to 8K),
        /// x265 lossless=1, x264 -qp 0, and FFV1 are bit-exact lossless.
        /// </summary>
        public static EncoderChoice ResolveLosslessEncoder(EncoderChoice requested, EncoderCapabilities caps, int width = 0, int height = 0)
        {
            bool exceeds4K = width > 4096 || height > 4096;

            if (requested == EncoderChoice.HevcNvenc ||
                requested == EncoderChoice.X265Cpu ||
                requested == EncoderChoice.X264Cpu ||
                requested == EncoderChoice.Ffv1Cpu)
            {
                return requested;
            }
            if (requested == EncoderChoice.H264Nvenc && !exceeds4K)
            {
                return EncoderChoice.H264Nvenc;
            }

            if (caps != null)
            {
                if (caps.HasHevcNvenc) return EncoderChoice.HevcNvenc;
                if (!exceeds4K && caps.HasH264Nvenc) return EncoderChoice.H264Nvenc;
                if (caps.HasX265) return EncoderChoice.X265Cpu;
                if (caps.HasX264) return EncoderChoice.X264Cpu;
                if (caps.HasFfv1) return EncoderChoice.Ffv1Cpu;
            }
            return EncoderChoice.X264Cpu;
        }

        public static bool ResolveOutputDimensions(int baseW, int baseH, OutputResolutionPreset preset, out int outW, out int outH, bool allowUpscale = false)
        {
            baseW = Math.Max(2, baseW & ~1);
            baseH = Math.Max(2, baseH & ~1);
            if (preset == OutputResolutionPreset.Auto)
            {
                outW = baseW;
                outH = baseH;
                return false;
            }

            int boxW, boxH;
            switch (preset)
            {
                case OutputResolutionPreset.Uhd8K: boxW = 7680; boxH = 4320; break;
                case OutputResolutionPreset.Uhd4K: boxW = 3840; boxH = 2160; break;
                case OutputResolutionPreset.Qhd1440p: boxW = 2560; boxH = 1440; break;
                case OutputResolutionPreset.Fhd1080p: boxW = 1920; boxH = 1080; break;
                case OutputResolutionPreset.Hd720p: boxW = 1280; boxH = 720; break;
                default:
                    outW = baseW;
                    outH = baseH;
                    return false;
            }

            // When the cropped picture is already ~16:9 and the user selects an explicit 16:9 preset
            // with allowUpscale enabled, snap cleanly to exact boxW x boxH (e.g. 3840x2160 or 1920x1080).
            double ratio = (double)baseW / baseH;
            if (allowUpscale && Math.Abs(ratio - (16.0 / 9.0)) <= 0.015)
            {
                outW = boxW;
                outH = boxH;
                return outW != baseW || outH != baseH;
            }

            double rawScale = Math.Min((double)boxW / baseW, (double)boxH / baseH);
            double scale = allowUpscale ? rawScale : Math.Min(1.0, rawScale);
            if (Math.Abs(scale - 1.0) <= 0.001)
            {
                outW = baseW;
                outH = baseH;
                return false;
            }

            outW = Math.Max(2, ((int)Math.Round(baseW * scale)) & ~1);
            outH = Math.Max(2, ((int)Math.Round(baseH * scale)) & ~1);
            return outW != baseW || outH != baseH;
        }

        public static double ComputeSmartTargetBitrateMbps(VideoInfo src, int targetW, int targetH, bool compressSmaller)
        {
            if (src == null) return 12.0;

            double totalBps = src.BitrateBps > 0
                ? src.BitrateBps
                : (src.DurationSeconds > 0 && src.FileSizeBytes > 0 ? (src.FileSizeBytes * 8.0 / src.DurationSeconds) : 0);
            double audioMbps = src.HasAudio ? 0.5 : 0.0;
            double srcVideoMbps = totalBps > 0 ? Math.Max(0.8, (totalBps / 1000000.0) - audioMbps) : 0;

            int w = targetW > 0 ? targetW : src.Width;
            int h = targetH > 0 ? targetH : src.Height;
            long pixels = (long)Math.Max(1, w) * Math.Max(1, h);

            double resCapMbps;
            if (pixels >= 7680L * 2800L) resCapMbps = 24.0;
            else if (pixels >= 3840L * 1400L) resCapMbps = 16.0;
            else if (pixels >= 2560L * 1000L) resCapMbps = 10.0;
            else if (pixels >= 1920L * 800L) resCapMbps = 6.5;
            else resCapMbps = 3.5;

            if (srcVideoMbps <= 0)
                return compressSmaller ? Math.Round(resCapMbps * 0.8, 1) : resCapMbps;

            long srcPixels = (long)Math.Max(1, src.Width) * Math.Max(1, src.Height);
            double areaRatio = Math.Max(0.30, Math.Min(1.0, (double)pixels / srcPixels));
            double factor = compressSmaller ? 0.72 : 0.85;
            double target = srcVideoMbps * Math.Sqrt(areaRatio) * factor;
            return Math.Round(Math.Max(1.0, Math.Min(resCapMbps, target)), 1);
        }

        /// <summary>
        /// Computes true 16:9 pixel dimensions (SAR 1:1) that hold the entire active box
        /// without dropping or side-cropping pixels (used when Fill Screen on Playback is enabled
        /// so players like Windows Movies & TV that ignore non-square SAR still show zero black bars).
        /// </summary>
        public static bool ResolveFill16x9Dimensions(int baseW, int baseH, OutputResolutionPreset preset, out int outW, out int outH)
        {
            baseW = Math.Max(2, baseW & ~1);
            baseH = Math.Max(2, baseH & ~1);

            if (preset != OutputResolutionPreset.Auto)
            {
                switch (preset)
                {
                    case OutputResolutionPreset.Uhd8K: outW = 7680; outH = 4320; break;
                    case OutputResolutionPreset.Uhd4K: outW = 3840; outH = 2160; break;
                    case OutputResolutionPreset.Qhd1440p: outW = 2560; outH = 1440; break;
                    case OutputResolutionPreset.Fhd1080p: outW = 1920; outH = 1080; break;
                    case OutputResolutionPreset.Hd720p: outW = 1280; outH = 720; break;
                    default: outW = baseW; outH = baseH; break;
                }
                return outW != baseW || outH != baseH;
            }

            // Already ~16:9 (e.g. 2852x1604, 1920x1080, 3840x2160): keep exact pixels without scaling
            if (Math.Abs(((double)baseW / baseH) - (16.0 / 9.0)) <= 0.015)
            {
                outW = baseW;
                outH = baseH;
                return false;
            }

            // Wider than 16:9 (e.g. 3840x1604 -> 3840x2160): keep full width, scale height up to exact 16:9
            int fitH = 2 * (int)Math.Round((baseW * 9.0 / 16.0) / 2.0);
            if (fitH >= baseH)
            {
                outW = baseW;
                outH = fitH;
                return outW != baseW || outH != baseH;
            }

            // Taller than 16:9 (e.g. 1440x1080 -> 1920x1080): keep full height, scale width up to exact 16:9
            int fitW = 2 * (int)Math.Round((baseH * 16.0 / 9.0) / 2.0);
            outW = fitW;
            outH = baseH;
            return outW != baseW || outH != baseH;
        }

        public static string BuildCropArgs(CropJobOptions opts, EncoderCapabilities caps, string tempOutputPath)
        {
            int baseW = opts.Crop != null ? opts.Crop.Width : (opts.Source != null ? opts.Source.Width : 0);
            int baseH = opts.Crop != null ? opts.Crop.Height : (opts.Source != null ? opts.Source.Height : 0);
            int targetW, targetH;
            bool scaled;
            if (opts.ForceFullScreen16x9)
            {
                scaled = ResolveFill16x9Dimensions(baseW, baseH, opts.OutputResolution, out targetW, out targetH);
            }
            else
            {
                bool allowUpscale = opts.AllowUpscale;
                scaled = ResolveOutputDimensions(baseW, baseH, opts.OutputResolution, out targetW, out targetH, allowUpscale);
            }

            EncoderChoice enc = opts.TrueLossless
                ? ResolveLosslessEncoder(opts.Encoder, caps, targetW, targetH)
                : ResolveEncoder(opts.Encoder, caps, targetW, targetH);

            bool useCuda = IsNvenc(enc) && (caps == null || caps.HasCudaHwAccel);

            var sb = new StringBuilder();
            var postInputTrim = new StringBuilder();
            sb.Append("-y ");
            if (useCuda) sb.Append("-hwaccel cuda ");

            AppendExactTrimArgs(sb, postInputTrim, opts.Trim, opts.Source.DurationSeconds);

            sb.AppendFormat(CultureInfo.InvariantCulture, "-i \"{0}\" ", opts.Source.FilePath);
            sb.Append(postInputTrim.ToString());
            // Exclude attached cover-art thumbnails (attached_pic) so video filters only target real video streams.
            sb.Append("-map 0:V -map 0:a? -map 0:s? ");

            string srcSar = opts.Source != null ? (opts.Source.SampleAspectRatio ?? "") : "";
            bool hasNonSquareSar = !string.IsNullOrEmpty(srcSar) && srcSar != "1:1" && srcSar != "0:1";
            string vf = scaled
                ? string.Format(CultureInfo.InvariantCulture, "{0},scale={1}:{2}:flags=lanczos", opts.Crop.FfmpegFilter, targetW, targetH)
                : opts.Crop.FfmpegFilter;
            if (opts.ForceFullScreen16x9 || hasNonSquareSar)
            {
                if (opts.ForceFullScreen16x9)
                    vf += ",setsar=1,setdar=16/9";
                else
                    vf += ",setsar=1";
            }
            sb.AppendFormat(CultureInfo.InvariantCulture, "-vf \"{0}\" ", vf);
            if (opts.ForceFullScreen16x9)
                sb.Append("-aspect 16:9 ");

            if (opts.TrueLossless)
            {
                AppendTrueLosslessVideoEncoderArgs(sb, enc, opts.Source);
            }
            else if (opts.SinglePassCompress)
            {
                double target = opts.TargetBitrateMbps > 0
                    ? opts.TargetBitrateMbps
                    : ComputeSmartTargetBitrateMbps(opts.Source, targetW, targetH, compressSmaller: false);
                double maxRate = Math.Round(target * 1.5, 1);
                double buf = Math.Round(target * 2.0, 1);
                AppendCompressVideoEncoderArgs(sb, enc, opts.Source, target, maxRate, buf, multipassFullres: true, spatialAq: true);
            }
            else
            {
                AppendCropQualityVideoEncoderArgs(sb, enc, opts.Source, opts.QualityCq);
            }

            AppendColorArgs(sb, opts.Source);
            AppendAudioAndSubtitleCopyArgs(sb, tempOutputPath);
            sb.Append("-progress pipe:1 -nostats ");
            sb.AppendFormat(CultureInfo.InvariantCulture, "\"{0}\"", tempOutputPath);
            return sb.ToString();
        }

        public static string BuildCompressArgs(CompressJobOptions opts, EncoderCapabilities caps, string tempOutputPath)
        {
            int w = opts.Source != null ? opts.Source.Width : 0;
            int h = opts.Source != null ? opts.Source.Height : 0;
            int targetW, targetH;
            bool scaled = ResolveOutputDimensions(w, h, opts.OutputResolution, out targetW, out targetH);

            EncoderChoice enc = opts.TrueLossless
                ? ResolveLosslessEncoder(opts.Encoder, caps, targetW, targetH)
                : ResolveEncoder(opts.Encoder, caps, targetW, targetH);

            bool useCuda = IsNvenc(enc) && (caps == null || caps.HasCudaHwAccel);

            var sb = new StringBuilder();
            sb.Append("-y ");
            if (useCuda) sb.Append("-hwaccel cuda ");

            sb.AppendFormat(CultureInfo.InvariantCulture, "-i \"{0}\" ", opts.Source.FilePath);
            sb.Append("-map 0:V -map 0:a? -map 0:s? ");
            if (scaled)
                sb.AppendFormat(CultureInfo.InvariantCulture, "-vf \"scale={0}:{1}:flags=lanczos\" ", targetW, targetH);

            if (opts.TrueLossless)
            {
                AppendTrueLosslessVideoEncoderArgs(sb, enc, opts.Source);
            }
            else
            {
                double target = opts.TargetBitrateMbps > 0
                    ? opts.TargetBitrateMbps
                    : ComputeSmartTargetBitrateMbps(opts.Source, targetW, targetH, compressSmaller: true);
                double maxRate = opts.MaxBitrateMbps > 0 ? opts.MaxBitrateMbps : Math.Round(target * 1.5, 1);
                double buf = opts.BufferSizeMbps > 0 ? opts.BufferSizeMbps : Math.Round(target * 2.0, 1);
                AppendCompressVideoEncoderArgs(sb, enc, opts.Source, target, maxRate, buf, opts.MultipassFullres, opts.SpatialAq);
            }

            AppendColorArgs(sb, opts.Source);
            AppendAudioAndSubtitleCopyArgs(sb, tempOutputPath);
            sb.Append("-progress pipe:1 -nostats ");
            sb.AppendFormat(CultureInfo.InvariantCulture, "\"{0}\"", tempOutputPath);
            return sb.ToString();
        }

        public static string BuildTrimArgs(TrimJobOptions opts, EncoderCapabilities caps, string tempOutputPath)
        {
            var sb = new StringBuilder();
            sb.Append("-y ");

            int w = opts.Source != null ? opts.Source.Width : 0;
            int h = opts.Source != null ? opts.Source.Height : 0;
            int targetW, targetH;
            bool scaled = ResolveOutputDimensions(w, h, opts.OutputResolution, out targetW, out targetH);

            if (opts.Trim.StreamCopy && !scaled)
            {
                AppendStreamCopyTrimInputArgs(sb, opts.Trim, opts.Source.DurationSeconds);
                sb.AppendFormat(CultureInfo.InvariantCulture, "-i \"{0}\" ", opts.Source.FilePath);
                sb.Append("-map 0:V -map 0:a? -map 0:s? -c copy -avoid_negative_ts make_zero ");
            }
            else
            {
                EncoderChoice enc = opts.TrueLossless
                    ? ResolveLosslessEncoder(opts.Encoder, caps, targetW, targetH)
                    : ResolveEncoder(opts.Encoder, caps, targetW, targetH);

                bool useCuda = IsNvenc(enc) && (caps == null || caps.HasCudaHwAccel);
                if (useCuda) sb.Append("-hwaccel cuda ");

                var postInputTrim = new StringBuilder();
                AppendExactTrimArgs(sb, postInputTrim, opts.Trim, opts.Source.DurationSeconds);
                sb.AppendFormat(CultureInfo.InvariantCulture, "-i \"{0}\" ", opts.Source.FilePath);
                sb.Append(postInputTrim.ToString());
                sb.Append("-map 0:V -map 0:a? -map 0:s? ");
                if (scaled)
                    sb.AppendFormat(CultureInfo.InvariantCulture, "-vf \"scale={0}:{1}:flags=lanczos\" ", targetW, targetH);
                if (opts.TrueLossless)
                    AppendTrueLosslessVideoEncoderArgs(sb, enc, opts.Source);
                else
                    AppendCropQualityVideoEncoderArgs(sb, enc, opts.Source, opts.QualityCq);
                AppendColorArgs(sb, opts.Source);
                AppendAudioAndSubtitleCopyArgs(sb, tempOutputPath);
            }

            sb.Append("-progress pipe:1 -nostats ");
            sb.AppendFormat(CultureInfo.InvariantCulture, "\"{0}\"", tempOutputPath);
            return sb.ToString();
        }

        // =========================================================================
        // VIDEO JOINER (Exact Original Resolution + Lossless Quality)
        // =========================================================================

        public static JoinCompatibilityReport AnalyzeJoinCompatibility(IList<VideoInfo> clips)
        {
            var report = new JoinCompatibilityReport();
            if (clips == null || clips.Count == 0)
            {
                report.CanStreamCopy = false;
                report.SummaryMessage = "Add at least 2 videos to join.";
                return report;
            }

            VideoInfo refClip = clips[0];
            report.ReferenceWidth = refClip.Width;
            report.ReferenceHeight = refClip.Height;
            report.ReferenceFps = refClip.Fps;

            int audioCount = 0;
            for (int i = 0; i < clips.Count; i++)
            {
                if (clips[i].HasAudio) audioCount++;
            }
            report.AnyHasAudio = audioCount > 0;
            report.AllHaveAudio = audioCount == clips.Count;

            if (clips.Count < 2)
            {
                report.CanStreamCopy = false;
                report.SummaryMessage = "Add 1 more video to start joining.";
                return report;
            }

            VideoInfo audioRef = clips.FirstOrDefault(c => c.HasAudio);

            for (int i = 1; i < clips.Count; i++)
            {
                VideoInfo c = clips[i];
                if (c.Width != refClip.Width || c.Height != refClip.Height)
                    report.HasMixedResolutions = true;

                if (!string.Equals(c.VideoCodec ?? "", refClip.VideoCodec ?? "", StringComparison.OrdinalIgnoreCase))
                    report.HasMixedCodecs = true;

                if (Math.Abs(c.Fps - refClip.Fps) > 0.05)
                    report.HasMixedFps = true;

                if (!string.Equals(c.PixelFormat ?? "", refClip.PixelFormat ?? "", StringComparison.OrdinalIgnoreCase))
                    report.HasMixedPixelFormats = true;

                if (report.AnyHasAudio)
                {
                    if (c.HasAudio != refClip.HasAudio)
                    {
                        report.HasMixedAudio = true;
                    }
                    else if (c.HasAudio && audioRef != null)
                    {
                        if (!string.Equals(c.AudioCodec ?? "", audioRef.AudioCodec ?? "", StringComparison.OrdinalIgnoreCase) ||
                            c.AudioChannels != audioRef.AudioChannels ||
                            c.AudioSampleRate != audioRef.AudioSampleRate)
                        {
                            report.HasMixedAudio = true;
                        }
                    }
                }
            }

            if (report.HasMixedResolutions) report.Differences.Add("Resolution");
            if (report.HasMixedCodecs) report.Differences.Add("Video codec");
            if (report.HasMixedFps) report.Differences.Add("Frame rate (FPS)");
            if (report.HasMixedPixelFormats) report.Differences.Add("Pixel format");
            if (report.HasMixedAudio) report.Differences.Add("Audio stream/rate/channels");

            report.CanStreamCopy = report.Differences.Count == 0;
            if (report.CanStreamCopy)
            {
                report.SummaryMessage = string.Format(CultureInfo.InvariantCulture,
                    "All {0} clips match ({1}×{2} • {3:0.##} fps • {4}). Ready for instant bit-exact Stream Copy join!",
                    clips.Count, refClip.Width, refClip.Height, refClip.Fps,
                    string.IsNullOrEmpty(refClip.VideoCodec) ? "video" : refClip.VideoCodec);
            }
            else
            {
                report.SummaryMessage = string.Format(CultureInfo.InvariantCulture,
                    "Mismatch detected: {0}. Use True Mathematical Lossless Re-encode (PSNR: ∞) at {1}×{2} exact resolution for a seamless join.",
                    string.Join(", ", report.Differences.ToArray()), refClip.Width, refClip.Height);
            }

            return report;
        }

        public static string WriteConcatListFile(IEnumerable<string> filePaths)
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "PriexoVideoCropper");
            Directory.CreateDirectory(tempDir);
            string listPath = Path.Combine(tempDir, "concat_" + Guid.NewGuid().ToString("N") + ".txt");

            var sb = new StringBuilder();
            foreach (string path in filePaths)
            {
                string normalized = Path.GetFullPath(path).Replace('\\', '/').Replace("'", "'\\''");
                sb.Append("file '");
                sb.Append(normalized);
                sb.Append("'\n");
            }

            File.WriteAllText(listPath, sb.ToString(), new UTF8Encoding(false));
            return listPath;
        }

        public static string BuildJoinStreamCopyArgs(JoinJobOptions opts, string concatListPath, string tempOutputPath)
        {
            bool anySubs = opts.Clips.Any(c => c.HasSubtitles);
            string ext = Path.GetExtension(opts.OutputPath ?? tempOutputPath).ToLowerInvariant();
            bool isMp4Family = (ext == ".mp4" || ext == ".m4v" || ext == ".mov");

            var sb = new StringBuilder();
            sb.Append("-y -fflags +genpts -f concat -safe 0 ");
            sb.AppendFormat(CultureInfo.InvariantCulture, "-i \"{0}\" ", concatListPath);
            sb.Append("-map 0:V -map 0:a? ");
            if (anySubs) sb.Append("-map 0:s? ");
            sb.Append("-c copy ");
            if (isMp4Family)
            {
                if (anySubs) sb.Append("-c:s mov_text ");
                sb.Append("-movflags +faststart ");
            }
            sb.Append("-progress pipe:1 -nostats ");
            sb.AppendFormat(CultureInfo.InvariantCulture, "\"{0}\"", tempOutputPath);
            return sb.ToString();
        }

        public static string BuildJoinLosslessReencodeArgs(
            JoinJobOptions opts,
            EncoderCapabilities caps,
            JoinCompatibilityReport compat,
            string tempOutputPath)
        {
            if (opts == null || opts.Clips == null || opts.Clips.Count < 2)
                throw new InvalidOperationException("At least 2 videos are required to join.");

            VideoInfo refClip = opts.Clips[0];
            int outW, outH;
            ResolveOutputDimensions(refClip.Width, refClip.Height, opts.OutputResolution, out outW, out outH);
            outW = Math.Max(2, outW & ~1);
            outH = Math.Max(2, outH & ~1);

            EncoderChoice enc = ResolveLosslessEncoder(opts.Encoder, caps, outW, outH);
            bool targetTenBit = refClip.IsTenBit && enc != EncoderChoice.H264Nvenc;
            string targetPixFmt = targetTenBit ? "yuv420p10le" : "yuv420p";

            string fpsExpr = (!string.IsNullOrEmpty(refClip.FpsExpression) && refClip.FpsExpression != "0/0")
                ? refClip.FpsExpression
                : refClip.Fps.ToString("0.###", CultureInfo.InvariantCulture);

            bool includeAudio = compat != null && compat.AnyHasAudio;
            VideoInfo audioRef = includeAudio ? opts.Clips.FirstOrDefault(c => c.HasAudio) : null;
            int targetSampleRate = (audioRef != null && audioRef.AudioSampleRate > 0) ? audioRef.AudioSampleRate : 48000;
            string targetLayout = GetJoinChannelLayout(audioRef != null ? audioRef.AudioChannels : 2);

            var sb = new StringBuilder();
            sb.Append("-y ");
            for (int i = 0; i < opts.Clips.Count; i++)
            {
                sb.AppendFormat(CultureInfo.InvariantCulture, "-i \"{0}\" ", opts.Clips[i].FilePath);
            }

            var fc = new StringBuilder();
            for (int i = 0; i < opts.Clips.Count; i++)
            {
                VideoInfo c = opts.Clips[i];
                fc.AppendFormat(CultureInfo.InvariantCulture, "[{0}:v:0]", i);
                if (c.Width != outW || c.Height != outH)
                {
                    fc.AppendFormat(CultureInfo.InvariantCulture,
                        "scale={0}:{1}:force_original_aspect_ratio=decrease:flags=lanczos,pad={0}:{1}:(ow-iw)/2:(oh-ih)/2:black,",
                        outW, outH);
                }
                fc.AppendFormat(CultureInfo.InvariantCulture,
                    "setsar=1,fps={0},format={1},setpts=PTS-STARTPTS[v{2}];",
                    fpsExpr, targetPixFmt, i);

                if (includeAudio)
                {
                    if (c.HasAudio)
                    {
                        fc.AppendFormat(CultureInfo.InvariantCulture,
                            "[{0}:a:0]aresample={1},aformat=sample_fmts=fltp:sample_rates={1}:channel_layouts={2},asetpts=PTS-STARTPTS[a{0}];",
                            i, targetSampleRate, targetLayout);
                    }
                    else
                    {
                        double clipDur = Math.Max(0.05, c.DurationSeconds);
                        fc.AppendFormat(CultureInfo.InvariantCulture,
                            "anullsrc=channel_layout={0}:sample_rate={1},atrim=0:{2:0.###},asetpts=PTS-STARTPTS[a{3}];",
                            targetLayout, targetSampleRate, clipDur, i);
                    }
                }
            }

            for (int i = 0; i < opts.Clips.Count; i++)
            {
                fc.AppendFormat(CultureInfo.InvariantCulture, "[v{0}]", i);
                if (includeAudio) fc.AppendFormat(CultureInfo.InvariantCulture, "[a{0}]", i);
            }

            fc.AppendFormat(CultureInfo.InvariantCulture,
                "concat=n={0}:v=1:a={1}[vout]{2}",
                opts.Clips.Count,
                includeAudio ? 1 : 0,
                includeAudio ? "[aout]" : "");

            sb.AppendFormat(CultureInfo.InvariantCulture, "-filter_complex \"{0}\" ", fc.ToString());
            sb.Append("-map \"[vout]\" ");
            if (includeAudio) sb.Append("-map \"[aout]\" ");

            AppendTrueLosslessVideoEncoderArgs(sb, enc, refClip);
            AppendColorArgs(sb, refClip);

            string ext = Path.GetExtension(opts.OutputPath ?? tempOutputPath).ToLowerInvariant();
            bool isMp4Family = (ext == ".mp4" || ext == ".m4v" || ext == ".mov");
            if (includeAudio)
            {
                if (isMp4Family) sb.Append("-c:a aac -b:a 320k ");
                else sb.Append("-c:a flac ");
            }
            if (isMp4Family) sb.Append("-movflags +faststart ");

            sb.Append("-progress pipe:1 -nostats ");
            sb.AppendFormat(CultureInfo.InvariantCulture, "\"{0}\"", tempOutputPath);
            return sb.ToString();
        }

        public static async Task<JobResult> RunJoinJobAsync(
            FfmpegPaths ffmpeg,
            JoinJobOptions opts,
            EncoderCapabilities caps,
            JoinCompatibilityReport compat,
            IProgress<JobProgress> progress,
            CancellationToken ct)
        {
            string finalPath = EnsureOutputPath(opts.OutputPath, opts.Overwrite);
            string tempPath = BuildTempPath(finalPath);
            double totalDuration = opts.Clips.Sum(c => Math.Max(0.0, c.DurationSeconds));
            string concatListPath = null;

            try
            {
                string args;
                if (opts.Mode == JoinMode.StreamCopy)
                {
                    concatListPath = WriteConcatListFile(opts.Clips.Select(c => c.FilePath));
                    args = BuildJoinStreamCopyArgs(opts, concatListPath, tempPath);
                }
                else
                {
                    args = BuildJoinLosslessReencodeArgs(opts, caps, compat, tempPath);
                }

                JobResult res = await RunFfmpegJobAsync(ffmpeg, args, tempPath, finalPath, totalDuration, progress, ct);
                if (res.Success && opts.VerifyQuality && opts.Clips.Count > 0 && File.Exists(res.OutputPath))
                {
                    double sampleLen = Math.Min(3.0, opts.Clips[0].DurationSeconds);
                    if (sampleLen >= 0.3)
                    {
                        res.SsimSummary = await VerifyQualityAsync(ffmpeg, res.OutputPath, opts.Clips[0].FilePath, null, 0.0, ct);
                    }
                }
                return res;
            }
            finally
            {
                if (!string.IsNullOrEmpty(concatListPath)) TryDelete(concatListPath);
            }
        }

        private static string GetJoinChannelLayout(int channels)
        {
            switch (channels)
            {
                case 1: return "mono";
                case 2: return "stereo";
                case 6: return "5.1";
                case 8: return "7.1";
                default: return "stereo";
            }
        }

        private static void AppendStreamCopyTrimInputArgs(StringBuilder sb, TrimRange trim, double totalDuration)
        {
            if (trim == null || !trim.Enabled) return;
            if (trim.StartSeconds > 0.01)
                sb.AppendFormat(CultureInfo.InvariantCulture, "-ss {0} ", trim.StartSeconds.ToString("0.###", CultureInfo.InvariantCulture));
            if (trim.EndSeconds > 0 && trim.EndSeconds < totalDuration - 0.05)
                sb.AppendFormat(CultureInfo.InvariantCulture, "-to {0} ", trim.EndSeconds.ToString("0.###", CultureInfo.InvariantCulture));
        }

        private static void AppendExactTrimArgs(StringBuilder preInputSb, StringBuilder postInputSb, TrimRange trim, double totalDuration)
        {
            if (trim == null || !trim.Enabled) return;
            double start = Math.Max(0.0, trim.StartSeconds);
            double end = trim.EndSeconds > 0 ? Math.Min(totalDuration, trim.EndSeconds) : totalDuration;
            if (end <= start) return;

            double preSeek = start > 10.0 ? Math.Round(start - 10.0, 3) : 0.0;
            double fineStart = Math.Max(0.0, start - preSeek);
            double duration = end - start;

            if (preSeek > 0.01)
                preInputSb.AppendFormat(CultureInfo.InvariantCulture, "-ss {0} ", preSeek.ToString("0.###", CultureInfo.InvariantCulture));
            if (fineStart > 0.01)
                postInputSb.AppendFormat(CultureInfo.InvariantCulture, "-ss {0} ", fineStart.ToString("0.###", CultureInfo.InvariantCulture));
            if (end < totalDuration - 0.05)
                postInputSb.AppendFormat(CultureInfo.InvariantCulture, "-t {0} ", duration.ToString("0.###", CultureInfo.InvariantCulture));
        }

        private static void AppendTrueLosslessVideoEncoderArgs(StringBuilder sb, EncoderChoice enc, VideoInfo src)
        {
            bool tenBit = src != null && src.IsTenBit;
            switch (enc)
            {
                case EncoderChoice.HevcNvenc:
                    sb.AppendFormat(CultureInfo.InvariantCulture,
                        "-c:v hevc_nvenc -preset p5 -tune lossless -rc constqp -qp 0 -pix_fmt {0} ",
                        tenBit ? "p010le" : "yuv420p");
                    break;
                case EncoderChoice.H264Nvenc:
                    sb.Append("-c:v h264_nvenc -preset p5 -tune lossless -rc constqp -qp 0 -pix_fmt yuv420p ");
                    break;
                case EncoderChoice.X265Cpu:
                    sb.AppendFormat(CultureInfo.InvariantCulture,
                        "-c:v libx265 -preset medium -x265-params lossless=1 -pix_fmt {0} ",
                        tenBit ? "yuv420p10le" : "yuv420p");
                    break;
                case EncoderChoice.Ffv1Cpu:
                    sb.AppendFormat(CultureInfo.InvariantCulture,
                        "-c:v ffv1 -level 3 -threads 0 -pix_fmt {0} ",
                        tenBit ? "yuv420p10le" : "yuv420p");
                    break;
                default:
                    sb.AppendFormat(CultureInfo.InvariantCulture,
                        "-c:v libx264 -preset medium -qp 0 -pix_fmt {0} ",
                        tenBit ? "yuv420p10le" : "yuv420p");
                    break;
            }
        }

        private static void AppendPixelFormatArgIfNeeded(StringBuilder sb, EncoderChoice enc, VideoInfo src)
        {
            if (src == null || !src.IsTenBit) return;
            switch (enc)
            {
                case EncoderChoice.Av1Nvenc:
                case EncoderChoice.HevcNvenc:
                    sb.Append("-pix_fmt p010le ");
                    break;
                case EncoderChoice.X265Cpu:
                case EncoderChoice.SvtAv1Cpu:
                    sb.Append("-pix_fmt yuv420p10le ");
                    break;
                default:
                    sb.Append("-pix_fmt yuv420p ");
                    break;
            }
        }

        private static void AppendCropQualityVideoEncoderArgs(StringBuilder sb, EncoderChoice enc, VideoInfo src, int customCq)
        {
            switch (enc)
            {
                case EncoderChoice.Av1Nvenc:
                    int cqAv1 = customCq > 0 ? customCq : 28;
                    sb.AppendFormat(CultureInfo.InvariantCulture, "-c:v av1_nvenc -preset p6 -rc vbr -cq {0} -b:v 0 ", cqAv1);
                    break;
                case EncoderChoice.HevcNvenc:
                    int cqHevc = customCq > 0 ? customCq : 20;
                    sb.AppendFormat(CultureInfo.InvariantCulture, "-c:v hevc_nvenc -preset p6 -rc vbr -cq {0} -b:v 0 ", cqHevc);
                    break;
                case EncoderChoice.H264Nvenc:
                    int cqH264 = customCq > 0 ? customCq : 19;
                    sb.AppendFormat(CultureInfo.InvariantCulture, "-c:v h264_nvenc -preset p6 -cq {0} ", cqH264);
                    break;
                case EncoderChoice.SvtAv1Cpu:
                    int crfSvt = customCq > 0 ? customCq : 26;
                    sb.AppendFormat(CultureInfo.InvariantCulture, "-c:v libsvtav1 -preset 7 -crf {0} ", crfSvt);
                    break;
                case EncoderChoice.X265Cpu:
                    int crf265 = customCq > 0 ? customCq : 20;
                    sb.AppendFormat(CultureInfo.InvariantCulture, "-c:v libx265 -preset medium -crf {0} ", crf265);
                    break;
                default:
                    int crf264 = customCq > 0 ? customCq : 18;
                    sb.AppendFormat(CultureInfo.InvariantCulture, "-c:v libx264 -preset medium -crf {0} ", crf264);
                    break;
            }
            AppendPixelFormatArgIfNeeded(sb, enc, src);
        }

        private static void AppendCompressVideoEncoderArgs(
            StringBuilder sb, EncoderChoice enc, VideoInfo src, double targetMbps, double maxMbps, double bufMbps,
            bool multipassFullres, bool spatialAq)
        {
            string bStr = targetMbps.ToString("0.##", CultureInfo.InvariantCulture) + "M";
            string maxStr = maxMbps.ToString("0.##", CultureInfo.InvariantCulture) + "M";
            string bufStr = bufMbps.ToString("0.##", CultureInfo.InvariantCulture) + "M";

            switch (enc)
            {
                case EncoderChoice.Av1Nvenc:
                    sb.AppendFormat(CultureInfo.InvariantCulture, "-c:v av1_nvenc -preset p6 -rc vbr -b:v {0} -maxrate {1} -bufsize {2} ", bStr, maxStr, bufStr);
                    if (multipassFullres) sb.Append("-multipass fullres ");
                    if (spatialAq) sb.Append("-spatial-aq 1 ");
                    break;
                case EncoderChoice.HevcNvenc:
                    sb.AppendFormat(CultureInfo.InvariantCulture, "-c:v hevc_nvenc -preset p6 -rc vbr -b:v {0} -maxrate {1} -bufsize {2} ", bStr, maxStr, bufStr);
                    if (multipassFullres) sb.Append("-multipass fullres ");
                    if (spatialAq) sb.Append("-spatial-aq 1 ");
                    break;
                case EncoderChoice.H264Nvenc:
                    sb.AppendFormat(CultureInfo.InvariantCulture, "-c:v h264_nvenc -preset p6 -rc vbr -b:v {0} -maxrate {1} -bufsize {2} ", bStr, maxStr, bufStr);
                    if (multipassFullres) sb.Append("-multipass fullres ");
                    if (spatialAq) sb.Append("-spatial-aq 1 ");
                    break;
                case EncoderChoice.SvtAv1Cpu:
                    sb.AppendFormat(CultureInfo.InvariantCulture, "-c:v libsvtav1 -preset 7 -b:v {0} -maxrate {1} -bufsize {2} ", bStr, maxStr, bufStr);
                    break;
                case EncoderChoice.X265Cpu:
                    sb.AppendFormat(CultureInfo.InvariantCulture, "-c:v libx265 -preset medium -b:v {0} -maxrate {1} -bufsize {2} ", bStr, maxStr, bufStr);
                    break;
                default:
                    sb.AppendFormat(CultureInfo.InvariantCulture, "-c:v libx264 -preset medium -b:v {0} -maxrate {1} -bufsize {2} ", bStr, maxStr, bufStr);
                    break;
            }
            AppendPixelFormatArgIfNeeded(sb, enc, src);
        }

        private static void AppendColorArgs(StringBuilder sb, VideoInfo src)
        {
            if (src == null) return;
            if (!string.IsNullOrEmpty(src.ColorRange)) sb.AppendFormat(CultureInfo.InvariantCulture, "-color_range {0} ", src.ColorRange);
            if (!string.IsNullOrEmpty(src.ColorSpace)) sb.AppendFormat(CultureInfo.InvariantCulture, "-colorspace {0} ", src.ColorSpace);
            if (!string.IsNullOrEmpty(src.ColorTransfer)) sb.AppendFormat(CultureInfo.InvariantCulture, "-color_trc {0} ", src.ColorTransfer);
            if (!string.IsNullOrEmpty(src.ColorPrimaries)) sb.AppendFormat(CultureInfo.InvariantCulture, "-color_primaries {0} ", src.ColorPrimaries);
        }

        private static void AppendAudioAndSubtitleCopyArgs(StringBuilder sb, string outputPath)
        {
            sb.Append("-c:a copy ");
            string ext = Path.GetExtension(outputPath).ToLowerInvariant();
            if (ext == ".mp4" || ext == ".m4v" || ext == ".mov")
                sb.Append("-c:s mov_text -movflags +faststart ");
            else
                sb.Append("-c:s copy ");
        }

        private static bool IsNvenc(EncoderChoice enc)
        {
            return enc == EncoderChoice.Av1Nvenc || enc == EncoderChoice.HevcNvenc || enc == EncoderChoice.H264Nvenc;
        }

        public static string BuildTempPath(string finalPath)
        {
            string dir = Path.GetDirectoryName(finalPath) ?? ".";
            string name = Path.GetFileNameWithoutExtension(finalPath);
            string ext = Path.GetExtension(finalPath);
            return Path.Combine(dir, name + ".priexo_tmp" + ext);
        }

        public static bool IsTempWorkingFile(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return false;
            string name = Path.GetFileNameWithoutExtension(path);
            return name != null && name.IndexOf(".priexo_tmp", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        public static string EnsureOutputPath(string requestedPath, bool overwrite)
        {
            if (overwrite || !File.Exists(requestedPath)) return requestedPath;
            string dir = Path.GetDirectoryName(requestedPath) ?? ".";
            string name = Path.GetFileNameWithoutExtension(requestedPath);
            string ext = Path.GetExtension(requestedPath);
            for (int i = 2; i < 1000; i++)
            {
                string candidate = Path.Combine(dir, string.Format(CultureInfo.InvariantCulture, "{0} ({1}){2}", name, i, ext));
                if (!File.Exists(candidate)) return candidate;
            }
            return requestedPath;
        }

        public static async Task<string> ExtractPreviewFrameAsync(
            FfmpegPaths ffmpeg, string videoPath, double atSeconds, string destJpgPath, CropBox previewCrop, CancellationToken ct)
        {
            string dir = Path.GetDirectoryName(destJpgPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

            string vf = previewCrop != null
                ? string.Format(CultureInfo.InvariantCulture, "{0},scale=1280:-1", previewCrop.FfmpegFilter)
                : "scale=1280:-1";

            string args = string.Format(
                CultureInfo.InvariantCulture,
                "-y -ss {0} -i \"{1}\" -frames:v 1 -vf \"{2}\" -q:v 3 \"{3}\"",
                Math.Max(0, atSeconds).ToString("0.###", CultureInfo.InvariantCulture),
                videoPath, vf, destJpgPath);

            await BlackBarDetector.RunProcessCaptureStderrAsync(ffmpeg.FfmpegExe, args, ct).ConfigureAwait(false);
            return File.Exists(destJpgPath) ? destJpgPath : null;
        }

        public static async Task<JobResult> RunFfmpegJobAsync(
            FfmpegPaths ffmpeg,
            string ffmpegArgs,
            string tempPath,
            string finalPath,
            double expectedDurationSeconds,
            IProgress<JobProgress> progress,
            CancellationToken ct)
        {
            var sw = Stopwatch.StartNew();
            var errorTail = new List<string>();
            var procLock = new object();

            var psi = new ProcessStartInfo
            {
                FileName = ffmpeg.FfmpegExe,
                Arguments = ffmpegArgs,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                RedirectStandardInput = true,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };

            try
            {
                await Task.Run(async () =>
                {
                    ct.ThrowIfCancellationRequested();
                    using (var proc = new Process { StartInfo = psi })
                    {
                        proc.Start();
                        using (ct.Register(() =>
                        {
                            try
                            {
                                if (!proc.HasExited)
                                {
                                    try { proc.StandardInput.WriteLine("q"); proc.StandardInput.Flush(); } catch { }
                                    if (!proc.WaitForExit(1500))
                                        proc.Kill();
                                }
                            }
                            catch { }
                        }))
                        {
                            Task stderrTask = Task.Run(async () =>
                            {
                                string errLine;
                                while ((errLine = await proc.StandardError.ReadLineAsync().ConfigureAwait(false)) != null)
                                {
                                    lock (procLock)
                                    {
                                        if (errorTail.Count > 40) errorTail.RemoveAt(0);
                                        errorTail.Add(errLine);
                                    }
                                }
                            });

                            var current = new JobProgress();
                            long lastReportMs = -1000;
                            string line;
                            while ((line = await proc.StandardOutput.ReadLineAsync().ConfigureAwait(false)) != null)
                            {
                                int eq = line.IndexOf('=');
                                if (eq <= 0) continue;
                                string key = line.Substring(0, eq).Trim();
                                string val = line.Substring(eq + 1).Trim();

                                switch (key)
                                {
                                    case "frame":
                                        long fr;
                                        if (long.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out fr))
                                            current.Frame = fr;
                                        break;
                                    case "fps":
                                        double fpsVal;
                                        if (double.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out fpsVal))
                                            current.Fps = fpsVal;
                                        break;
                                    case "bitrate":
                                        current.BitrateText = val;
                                        break;
                                    case "total_size":
                                        long sz;
                                        if (long.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out sz))
                                            current.OutputSizeBytes = sz;
                                        break;
                                    case "out_time_us":
                                        long us;
                                        if (long.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out us) && us >= 0)
                                        {
                                            current.OutTimeSeconds = us / 1000000.0;
                                            if (expectedDurationSeconds > 0)
                                                current.Fraction = Math.Max(0.0, Math.Min(0.995, current.OutTimeSeconds / expectedDurationSeconds));
                                        }
                                        break;
                                    case "speed":
                                        double spd;
                                        if (val.EndsWith("x", StringComparison.OrdinalIgnoreCase) &&
                                            double.TryParse(val.TrimEnd('x', 'X'), NumberStyles.Float, CultureInfo.InvariantCulture, out spd))
                                        {
                                            current.Speed = spd;
                                        }
                                        break;
                                    case "progress":
                                        if (val == "end") current.Fraction = 1.0;
                                        long nowMs = sw.ElapsedMilliseconds;
                                        if (progress != null && (val == "end" || nowMs - lastReportMs >= 150))
                                        {
                                            lastReportMs = nowMs;
                                            progress.Report(new JobProgress
                                            {
                                                Fraction = current.Fraction,
                                                Frame = current.Frame,
                                                Fps = current.Fps,
                                                Speed = current.Speed,
                                                OutTimeSeconds = current.OutTimeSeconds,
                                                BitrateText = current.BitrateText,
                                                OutputSizeBytes = current.OutputSizeBytes,
                                                StatusText = string.Format(
                                                    CultureInfo.InvariantCulture,
                                                    "{0:0.0}%  •  Frame {1}  •  {2:0.#} fps  •  {3:0.00}x  •  {4}",
                                                    current.Fraction * 100.0,
                                                    current.Frame,
                                                    current.Fps,
                                                    current.Speed,
                                                    current.BitrateText ?? "")
                                            });
                                        }
                                        break;
                                }
                            }

                            await stderrTask.ConfigureAwait(false);
                            proc.WaitForExit();

                            if (ct.IsCancellationRequested)
                                throw new OperationCanceledException(ct);

                            if (proc.ExitCode != 0 || !File.Exists(tempPath))
                            {
                                string msg;
                                lock (procLock)
                                {
                                    msg = errorTail.Count > 0 ? string.Join("\n", errorTail) : ("FFmpeg exited with code " + proc.ExitCode);
                                }
                                throw new InvalidOperationException(msg);
                            }
                        }
                    }

                    if (File.Exists(finalPath)) File.Delete(finalPath);
                    File.Move(tempPath, finalPath);
                }).ConfigureAwait(false);

                sw.Stop();
                VideoInfo outInfo = await ProbeVideoAsync(ffmpeg, finalPath, CancellationToken.None).ConfigureAwait(false);
                return new JobResult
                {
                    Success = true,
                    OutputPath = finalPath,
                    OutputInfo = outInfo,
                    Elapsed = sw.Elapsed,
                    CommandSummary = ffmpegArgs
                };
            }
            catch (OperationCanceledException)
            {
                TryDelete(tempPath);
                sw.Stop();
                return new JobResult { Success = false, Cancelled = true, Elapsed = sw.Elapsed, ErrorMessage = "Operation cancelled by user." };
            }
            catch (Exception ex)
            {
                TryDelete(tempPath);
                sw.Stop();
                return new JobResult { Success = false, Elapsed = sw.Elapsed, ErrorMessage = ex.Message };
            }
        }

        public static Task<string> VerifySsimAsync(FfmpegPaths ffmpeg, string compressedPath, string referencePath, CancellationToken ct)
        {
            return VerifyQualityAsync(ffmpeg, compressedPath, referencePath, null, 0, ct);
        }

        public static async Task<string> VerifyQualityAsync(
            FfmpegPaths ffmpeg,
            string outputPath,
            string referencePath,
            CropBox referenceCrop,
            double referenceStartSeconds,
            CancellationToken ct)
        {
            double preSeek = referenceStartSeconds > 10.0 ? Math.Round(referenceStartSeconds - 10.0, 3) : 0.0;
            double fineStart = referenceStartSeconds > 0.01 ? Math.Max(0.0, referenceStartSeconds - preSeek) : 0.0;

            string refPrefix = preSeek > 0.01
                ? string.Format(CultureInfo.InvariantCulture, "-ss {0} -t {1} ",
                    preSeek.ToString("0.###", CultureInfo.InvariantCulture),
                    (fineStart + 3.1).ToString("0.###", CultureInfo.InvariantCulture))
                : string.Format(CultureInfo.InvariantCulture, "-t {0} ",
                    (fineStart + 3.1).ToString("0.###", CultureInfo.InvariantCulture));

            var refChain = new StringBuilder("[1:v]");
            if (fineStart > 0.01)
                refChain.AppendFormat(CultureInfo.InvariantCulture, "trim=start={0},", fineStart.ToString("0.###", CultureInfo.InvariantCulture));
            if (referenceCrop != null)
                refChain.AppendFormat(CultureInfo.InvariantCulture, "{0},", referenceCrop.FfmpegFilter);
            refChain.Append("settb=AVTB,setpts=N,split=2[b1][b2]");

            string args = string.Format(
                CultureInfo.InvariantCulture,
                "-t 3 -i \"{0}\" {1}-i \"{2}\" -lavfi \"[0:v]settb=AVTB,setpts=N,split=2[a1][a2];{3};[a1][b1]ssim=shortest=1:eof_action=endall;[a2][b2]psnr=shortest=1:eof_action=endall\" -f null -",
                outputPath, refPrefix, referencePath, refChain.ToString());

            string stderr = await BlackBarDetector.RunProcessCaptureStderrAsync(ffmpeg.FfmpegExe, args, ct).ConfigureAwait(false);
            string ssimVal = null, ssimDb = null, psnrAvg = null;

            foreach (string line in stderr.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                Match ms = SsimLineRegex.Match(line);
                if (ms.Success)
                {
                    ssimVal = ms.Groups["all"].Value;
                    ssimDb = ms.Groups["db"].Value;
                }
                Match mp = PsnrLineRegex.Match(line);
                if (mp.Success)
                {
                    psnrAvg = mp.Groups["avg"].Value;
                }
            }

            if (string.IsNullOrEmpty(ssimVal) && string.IsNullOrEmpty(psnrAvg)) return null;
            bool bitExact = string.Equals(psnrAvg, "inf", StringComparison.OrdinalIgnoreCase);
            return string.Format(
                CultureInfo.InvariantCulture,
                "PSNR: {0}  •  SSIM All: {1} ({2}){3}",
                psnrAvg ?? "?",
                ssimVal ?? "?",
                ssimDb ?? "?",
                bitExact ? "  [Bit-Exact Lossless]" : "");
        }

        private static async Task<string> RunStdoutAsync(string exe, string args, CancellationToken ct)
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
                        return outTask.Result;
                    }
                }
            }).ConfigureAwait(false);
        }

        private static void TryDelete(string path)
        {
            try { if (!string.IsNullOrEmpty(path) && File.Exists(path)) File.Delete(path); } catch { }
        }

        private static string GetVal(Dictionary<string, string> dict, string key)
        {
            string val;
            return dict.TryGetValue(key, out val) ? val : "";
        }

        private static string NormalizeColorTag(string val)
        {
            if (string.IsNullOrWhiteSpace(val)) return "";
            if (string.Equals(val, "unknown", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(val, "unspecified", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(val, "N/A", StringComparison.OrdinalIgnoreCase))
            {
                return "";
            }
            return val;
        }

        private static int ParseInt(string s)
        {
            int v;
            return int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out v) ? v : 0;
        }

        private static long ParseLong(string s)
        {
            long v;
            return long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out v) ? v : 0;
        }

        private static double ParseDouble(string s)
        {
            double v;
            return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v) ? v : 0;
        }

        private static double ParseFraction(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return 0;
            int slash = s.IndexOf('/');
            if (slash > 0)
            {
                double n = ParseDouble(s.Substring(0, slash));
                double d = ParseDouble(s.Substring(slash + 1));
                return d > 0 ? (n / d) : 0;
            }
            return ParseDouble(s);
        }
    }
}
