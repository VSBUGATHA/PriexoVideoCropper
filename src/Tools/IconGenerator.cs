using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

namespace PriexoVideoCropper.Tools
{
    public static class IconGenerator
    {
        public static void Main(string[] args)
        {
            string outPath = args.Length > 0 ? args[0] : "PriexoVideoCropper.ico";
            string dir = Path.GetDirectoryName(outPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

            int[] sizes = new[] { 16, 32, 48, 64, 128, 256 };
            byte[][] pngBlobs = new byte[sizes.Length][];

            for (int i = 0; i < sizes.Length; i++)
            {
                using (Bitmap bmp = DrawIconBitmap(sizes[i]))
                using (MemoryStream ms = new MemoryStream())
                {
                    bmp.Save(ms, ImageFormat.Png);
                    pngBlobs[i] = ms.ToArray();
                }
            }

            using (FileStream fs = new FileStream(outPath, FileMode.Create, FileAccess.Write))
            using (BinaryWriter bw = new BinaryWriter(fs))
            {
                bw.Write((ushort)0); // reserved
                bw.Write((ushort)1); // icon type
                bw.Write((ushort)sizes.Length);

                int offset = 6 + sizes.Length * 16;
                for (int i = 0; i < sizes.Length; i++)
                {
                    int sz = sizes[i];
                    bw.Write((byte)(sz >= 256 ? 0 : sz));
                    bw.Write((byte)(sz >= 256 ? 0 : sz));
                    bw.Write((byte)0);
                    bw.Write((byte)0);
                    bw.Write((ushort)1);
                    bw.Write((ushort)32);
                    bw.Write((uint)pngBlobs[i].Length);
                    bw.Write((uint)offset);
                    offset += pngBlobs[i].Length;
                }

                for (int i = 0; i < sizes.Length; i++)
                {
                    bw.Write(pngBlobs[i]);
                }
            }
        }

        private static Bitmap DrawIconBitmap(int size)
        {
            var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);

                float pad = size * 0.06f;
                float radius = size * 0.22f;
                RectangleF rect = new RectangleF(pad, pad, size - 2 * pad, size - 2 * pad);

                using (GraphicsPath path = RoundedRect(rect, radius))
                using (LinearGradientBrush bg = new LinearGradientBrush(
                    rect,
                    Color.FromArgb(255, 114, 92, 255),
                    Color.FromArgb(255, 58, 39, 178),
                    LinearGradientMode.ForwardDiagonal))
                {
                    g.FillPath(bg, path);
                    using (Pen borderPen = new Pen(Color.FromArgb(90, 255, 255, 255), Math.Max(1f, size * 0.02f)))
                    {
                        g.DrawPath(borderPen, path);
                    }
                }

                // Draw cinema crop frame (letterbox bars removed -> wide center frame)
                float marginX = size * 0.22f;
                float marginY = size * 0.30f;
                float frameW = size - 2 * marginX;
                float frameH = size - 2 * marginY;
                float stroke = Math.Max(1.5f, size * 0.065f);

                using (Pen cropPen = new Pen(Color.White, stroke))
                {
                    cropPen.StartCap = LineCap.Round;
                    cropPen.EndCap = LineCap.Round;
                    cropPen.LineJoin = LineJoin.Round;

                    // Outer widescreen box
                    g.DrawRectangle(cropPen, marginX, marginY, frameW, frameH);
                }

                // Bright cyan accent corner ticks for crop
                float tick = size * 0.14f;
                using (Pen accentPen = new Pen(Color.FromArgb(255, 56, 232, 210), Math.Max(1.5f, size * 0.065f)))
                {
                    accentPen.StartCap = LineCap.Round;
                    accentPen.EndCap = LineCap.Round;
                    // Top-left L
                    g.DrawLine(accentPen, marginX - stroke * 0.2f, marginY + tick, marginX - stroke * 0.2f, marginY - stroke * 0.2f);
                    g.DrawLine(accentPen, marginX - stroke * 0.2f, marginY - stroke * 0.2f, marginX + tick, marginY - stroke * 0.2f);
                    // Bottom-right L
                    float bx = marginX + frameW + stroke * 0.2f;
                    float by = marginY + frameH + stroke * 0.2f;
                    g.DrawLine(accentPen, bx - tick, by, bx, by);
                    g.DrawLine(accentPen, bx, by, bx, by - tick);
                }

                // Play triangle in center
                float cx = size * 0.51f;
                float cy = size * 0.50f;
                float tri = size * 0.13f;
                PointF[] pts = new[]
                {
                    new PointF(cx - tri * 0.55f, cy - tri * 0.85f),
                    new PointF(cx + tri * 0.95f, cy),
                    new PointF(cx - tri * 0.55f, cy + tri * 0.85f)
                };
                using (SolidBrush playBrush = new SolidBrush(Color.White))
                {
                    g.FillPolygon(playBrush, pts);
                }
            }
            return bmp;
        }

        private static GraphicsPath RoundedRect(RectangleF bounds, float radius)
        {
            float d = radius * 2;
            var path = new GraphicsPath();
            path.AddArc(bounds.X, bounds.Y, d, d, 180, 90);
            path.AddArc(bounds.Right - d, bounds.Y, d, d, 270, 90);
            path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
            path.AddArc(bounds.X, bounds.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }
    }
}
