using System;
using System.Collections.Generic;
using System.Globalization;

namespace PriexoVideoCropper.Core
{
    public sealed class VideoInfo
    {
        public string FilePath { get; set; }
        public string FileName { get; set; }
        public long FileSizeBytes { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }
        public string FpsExpression { get; set; }
        public double Fps { get; set; }
        public double DurationSeconds { get; set; }
        public long EstimatedFrames { get; set; }
        public long BitrateBps { get; set; }
        public string VideoCodec { get; set; }
        public string PixelFormat { get; set; }
        public string ColorRange { get; set; }
        public string ColorSpace { get; set; }
        public string ColorTransfer { get; set; }
        public string ColorPrimaries { get; set; }
        public string SampleAspectRatio { get; set; }
        public string DisplayAspectRatio { get; set; }
        public bool HasAudio { get; set; }
        public string AudioCodec { get; set; }
        public int AudioChannels { get; set; }
        public int AudioSampleRate { get; set; }
        public bool HasSubtitles { get; set; }

        public bool IsTenBit
        {
            get
            {
                return !string.IsNullOrEmpty(PixelFormat) &&
                       PixelFormat.IndexOf("10", StringComparison.OrdinalIgnoreCase) >= 0;
            }
        }

        public string SummaryText
        {
            get
            {
                string sizeStr = FormatBytes(FileSizeBytes);
                string durStr = FormatTimestamp(DurationSeconds);
                string codecStr = string.IsNullOrEmpty(VideoCodec) ? "?" : VideoCodec.ToUpperInvariant();
                string fpsStr = Fps > 0 ? Fps.ToString("0.##", CultureInfo.InvariantCulture) + " fps" : "? fps";
                string mbpsStr = BitrateBps > 0 ? (BitrateBps / 1000000.0).ToString("0.##", CultureInfo.InvariantCulture) + " Mbps" : "";
                return string.IsNullOrEmpty(mbpsStr)
                    ? string.Format(CultureInfo.InvariantCulture, "{0}×{1}  •  {2}  •  {3}  •  {4}  •  {5}", Width, Height, fpsStr, codecStr, durStr, sizeStr)
                    : string.Format(CultureInfo.InvariantCulture, "{0}×{1}  •  {2}  •  {3}  •  {4}  •  {5} ({6})", Width, Height, fpsStr, codecStr, durStr, sizeStr, mbpsStr);
            }
        }

        public static string FormatBytes(long bytes)
        {
            if (bytes < 1024) return bytes + " B";
            double kb = bytes / 1024.0;
            if (kb < 1024) return kb.ToString("0.#", CultureInfo.InvariantCulture) + " KiB";
            double mb = kb / 1024.0;
            if (mb < 1024) return mb.ToString("0.##", CultureInfo.InvariantCulture) + " MiB";
            double gb = mb / 1024.0;
            return gb.ToString("0.##", CultureInfo.InvariantCulture) + " GiB";
        }

        public static string FormatTimestamp(double seconds)
        {
            if (seconds < 0) seconds = 0;
            TimeSpan ts = TimeSpan.FromSeconds(seconds);
            if (ts.TotalHours >= 1)
                return string.Format(CultureInfo.InvariantCulture, "{0:00}:{1:00}:{2:00}.{3:000}", (int)ts.TotalHours, ts.Minutes, ts.Seconds, ts.Milliseconds);
            return string.Format(CultureInfo.InvariantCulture, "{0:00}:{1:00}.{2:000}", ts.Minutes, ts.Seconds, ts.Milliseconds);
        }

        public static bool TryParseTimestamp(string text, out double seconds)
        {
            seconds = 0;
            if (string.IsNullOrWhiteSpace(text)) return false;
            text = text.Trim();

            double plain;
            if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out plain) && plain >= 0)
            {
                seconds = plain;
                return true;
            }

            string[] parts = text.Split(':');
            if (parts.Length == 2)
            {
                int m;
                double s;
                if (int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out m) &&
                    double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out s) &&
                    m >= 0 && s >= 0)
                {
                    seconds = m * 60.0 + s;
                    return true;
                }
            }
            else if (parts.Length == 3)
            {
                int h, m;
                double s;
                if (int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out h) &&
                    int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out m) &&
                    double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out s) &&
                    h >= 0 && m >= 0 && s >= 0)
                {
                    seconds = h * 3600.0 + m * 60.0 + s;
                    return true;
                }
            }

            return false;
        }
    }

    public sealed class CropSample
    {
        public double TimestampSeconds { get; set; }
        public int X1 { get; set; }
        public int X2 { get; set; }
        public int Y1 { get; set; }
        public int Y2 { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }
        public int X { get; set; }
        public int Y { get; set; }
        public string RawLine { get; set; }
    }

    public sealed class CropBox
    {
        public int X { get; set; }
        public int Y { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }
        public int SourceWidth { get; set; }
        public int SourceHeight { get; set; }
        public List<CropSample> Samples { get; set; }
        public string Diagnostics { get; set; }
        public bool TopEdgeVerified { get; set; }
        public bool BottomEdgeVerified { get; set; }

        public CropBox()
        {
            Samples = new List<CropSample>();
        }

        public int TopBar { get { return Y; } }
        public int BottomBar { get { return Math.Max(0, SourceHeight - (Y + Height)); } }
        public int LeftBar { get { return X; } }
        public int RightBar { get { return Math.Max(0, SourceWidth - (X + Width)); } }

        public bool HasBarsToRemove
        {
            get { return TopBar > 0 || BottomBar > 0 || LeftBar > 0 || RightBar > 0; }
        }

        public CropBox Clone()
        {
            var copy = new CropBox
            {
                X = X,
                Y = Y,
                Width = Width,
                Height = Height,
                SourceWidth = SourceWidth,
                SourceHeight = SourceHeight,
                Diagnostics = Diagnostics,
                TopEdgeVerified = TopEdgeVerified,
                BottomEdgeVerified = BottomEdgeVerified
            };
            if (Samples != null) copy.Samples.AddRange(Samples);
            return copy;
        }

        public double AspectRatio
        {
            get { return Height > 0 ? (double)Width / Height : 0.0; }
        }

        public bool IsApproximately16x9
        {
            get { return Height > 0 && Math.Abs(AspectRatio - (16.0 / 9.0)) <= 0.015; }
        }

        public string AspectRatioLabel
        {
            get
            {
                if (Height <= 0) return "?";
                double ar = AspectRatio;
                if (Math.Abs(ar - (16.0 / 9.0)) <= 0.015) return "16:9";
                if (Math.Abs(ar - (16.0 / 10.0)) <= 0.015) return "16:10";
                if (Math.Abs(ar - (4.0 / 3.0)) <= 0.015) return "4:3";
                if (Math.Abs(ar - (21.0 / 9.0)) <= 0.03) return "21:9";
                return string.Format(CultureInfo.InvariantCulture, "{0:0.00}:1", ar);
            }
        }

        public string FfmpegFilter
        {
            get { return string.Format(CultureInfo.InvariantCulture, "crop={0}:{1}:{2}:{3}", Width, Height, X, Y); }
        }
    }

    public enum CropAspectMode
    {
        FullScreen16x9 = 0,
        RemoveBarsOnly = 1
    }

    public sealed class TrimRange
    {
        public bool Enabled { get; set; }
        public double StartSeconds { get; set; }
        public double EndSeconds { get; set; }
        public bool StreamCopy { get; set; }

        public double ClampedDuration(double totalDuration)
        {
            double s = Math.Max(0, StartSeconds);
            double e = EndSeconds > 0 ? Math.Min(totalDuration, EndSeconds) : totalDuration;
            return Math.Max(0, e - s);
        }
    }

    public enum EncoderChoice
    {
        Auto,
        Av1Nvenc,
        HevcNvenc,
        H264Nvenc,
        SvtAv1Cpu,
        X265Cpu,
        X264Cpu,
        Ffv1Cpu
    }

    public enum OutputResolutionPreset
    {
        Auto,
        Uhd8K,
        Uhd4K,
        Qhd1440p,
        Fhd1080p,
        Hd720p
    }

    public sealed class EncoderCapabilities
    {
        public bool HasAv1Nvenc { get; set; }
        public bool HasHevcNvenc { get; set; }
        public bool HasH264Nvenc { get; set; }
        public bool HasSvtAv1 { get; set; }
        public bool HasX265 { get; set; }
        public bool HasX264 { get; set; }
        public bool HasFfv1 { get; set; }
        public bool HasCudaHwAccel { get; set; }

        public string DescribeBest()
        {
            if (HasHevcNvenc && HasAv1Nvenc) return "Lossless HEVC + AV1 NVENC (RTX GPU)";
            if (HasHevcNvenc) return "Lossless HEVC NVENC (GPU)";
            if (HasAv1Nvenc) return "AV1 NVENC (RTX GPU)";
            if (HasH264Nvenc) return "H.264 NVENC (GPU)";
            if (HasX265) return "x265 Lossless (CPU)";
            if (HasSvtAv1) return "SVT-AV1 (CPU)";
            return "x264 Lossless (CPU)";
        }
    }

    public sealed class CropJobOptions
    {
        public VideoInfo Source { get; set; }
        public CropBox Crop { get; set; }
        public TrimRange Trim { get; set; }
        public EncoderChoice Encoder { get; set; }
        public OutputResolutionPreset OutputResolution { get; set; }
        public bool ForceFullScreen16x9 { get; set; }
        public bool AllowUpscale { get; set; }
        public bool TrueLossless { get; set; }
        public int QualityCq { get; set; }
        public bool SinglePassCompress { get; set; }
        public double TargetBitrateMbps { get; set; }
        public bool VerifyQuality { get; set; }
        public string OutputPath { get; set; }
        public bool Overwrite { get; set; }
    }

    public sealed class CompressJobOptions
    {
        public VideoInfo Source { get; set; }
        public EncoderChoice Encoder { get; set; }
        public OutputResolutionPreset OutputResolution { get; set; }
        public bool TrueLossless { get; set; }
        public double TargetBitrateMbps { get; set; }
        public double MaxBitrateMbps { get; set; }
        public double BufferSizeMbps { get; set; }
        public bool MultipassFullres { get; set; }
        public bool SpatialAq { get; set; }
        public bool VerifySsim { get; set; }
        public string OutputPath { get; set; }
        public bool Overwrite { get; set; }
    }

    public sealed class TrimJobOptions
    {
        public VideoInfo Source { get; set; }
        public TrimRange Trim { get; set; }
        public EncoderChoice Encoder { get; set; }
        public OutputResolutionPreset OutputResolution { get; set; }
        public bool TrueLossless { get; set; }
        public int QualityCq { get; set; }
        public string OutputPath { get; set; }
        public bool Overwrite { get; set; }
    }

    public enum JoinMode
    {
        StreamCopy = 0,
        TrueLosslessReencode = 1
    }

    public sealed class JoinJobOptions
    {
        public List<VideoInfo> Clips { get; set; }
        public JoinMode Mode { get; set; }
        public OutputResolutionPreset OutputResolution { get; set; }
        public EncoderChoice Encoder { get; set; }
        public bool VerifyQuality { get; set; }
        public string OutputPath { get; set; }
        public bool Overwrite { get; set; }

        public JoinJobOptions()
        {
            Clips = new List<VideoInfo>();
        }
    }

    public sealed class JoinCompatibilityReport
    {
        public bool CanStreamCopy { get; set; }
        public int ReferenceWidth { get; set; }
        public int ReferenceHeight { get; set; }
        public double ReferenceFps { get; set; }
        public bool HasMixedResolutions { get; set; }
        public bool HasMixedCodecs { get; set; }
        public bool HasMixedFps { get; set; }
        public bool HasMixedPixelFormats { get; set; }
        public bool HasMixedAudio { get; set; }
        public bool AnyHasAudio { get; set; }
        public bool AllHaveAudio { get; set; }
        public string SummaryMessage { get; set; }
        public List<string> Differences { get; set; }

        public JoinCompatibilityReport()
        {
            Differences = new List<string>();
        }
    }

    public sealed class JobProgress
    {
        public double Fraction { get; set; }
        public long Frame { get; set; }
        public double Fps { get; set; }
        public double Speed { get; set; }
        public double OutTimeSeconds { get; set; }
        public string BitrateText { get; set; }
        public long OutputSizeBytes { get; set; }
        public string StatusText { get; set; }
    }

    public sealed class JobResult
    {
        public bool Success { get; set; }
        public bool Cancelled { get; set; }
        public string OutputPath { get; set; }
        public VideoInfo OutputInfo { get; set; }
        public string SsimSummary { get; set; }
        public TimeSpan Elapsed { get; set; }
        public string ErrorMessage { get; set; }
        public string CommandSummary { get; set; }
    }
}
