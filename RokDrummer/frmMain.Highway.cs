using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Un4seen.Bass;

namespace RokDrummer
{
    public partial class frmMain
    {
        private const float HighwayAngle = 0.45f;
        private const double HighwayWindow = 1.10;
        private const double HitWindow = 0.10;
        private const double NoteAfterHit = 0.060;
        private const float PadWidthRatio = 0.80f;
        private const float CymbalWidthRatio = 0.80f;
        private const float PadHeightRatio = 0.75f;
        private const float CymbalHeightRatio = 0.85f;
        private const double TextureUpdatesPerSecond = 75.0;
        private const int SpectrumBands = 28;
        private const int FftSize = 2048;

        private readonly float[] highwayFft = new float[FftSize / 2];
        private readonly float[] highwaySpectrum = new float[SpectrumBands];
        private readonly Stopwatch spectrumClock = Stopwatch.StartNew();
        private long lastSpectrumUpdate = -33;
        private HighwayRaster highwayNormalRaster;
        private HighwayRaster highwaySoloRaster;
        private HighwayNoteRaster highwayNoteRaster;
        private Size highwayCacheSize;
        private int highwayCacheTop;

        private struct HighwayGeometry
        {
            public readonly float Center, Width, Horizon, Hitbox, FadeHeight;

            public HighwayGeometry(Size size)
            {
                Center = size.Width / 2f;
                Width = Math.Max(1f, size.Width - 22f);
                Hitbox = size.Height * 0.91f;
                Horizon = size.Height * 0.45f;
                FadeHeight = Math.Max(1f, (Hitbox - Horizon) * 0.23f);
            }

            public float Y(double p) => Horizon + (Hitbox - Horizon) * (float)p;
            public float Span(double p) => Width * (HighwayAngle + (1f - HighwayAngle) * (float)p);
            public float Left(double p) => Center - Span(p) / 2f;

            public PointF[] Band(double far, double near) => new[]
            {
                new PointF(Left(far), Y(far)), new PointF(Left(far) + Span(far), Y(far)),
                new PointF(Left(near) + Span(near), Y(near)), new PointF(Left(near), Y(near))
            };
        }

        // The same non-linear perspective projection used in cPlayer.
        private static double ProjectHighwayDepth(double t)
        {
            t = Math.Max(0.0, Math.Min(1.0, t));
            return HighwayAngle * t / (1.0 - (1.0 - HighwayAngle) * t);
        }

        private static double DepthAtTime(double noteTime, double now)
        {
            return ProjectHighwayDepth(1.0 - (noteTime - now) / HighwayWindow);
        }

        private void UpdateTrackStyle()
        {
            var res = Path.Combine(Application.StartupPath, "res");
            picTrack.Image = null;
            RESOURCE_TRACK?.Dispose();
            RESOURCE_TRACK_SOLO?.Dispose();
            RESOURCE_TRACK = (Bitmap)Tools.NemoLoadImage(Path.Combine(res, "background_drums.jpg"));
            RESOURCE_TRACK_SOLO = (Bitmap)Tools.NemoLoadImage(Path.Combine(res, "background_drums_solo.jpg"));
            DisposeHighwayCache();
            picTrack.Invalidate();
        }

        private void DisposeHighwayCache()
        {
            highwayNoteRaster?.Dispose();
            highwayNoteRaster = null;
            highwayNormalRaster?.Dispose();
            highwaySoloRaster?.Dispose();
            highwayNormalRaster = null;
            highwaySoloRaster = null;
            highwayCacheSize = Size.Empty;
        }

        private void EnsureHighwayCache(Size size, HighwayGeometry geo)
        {
            if (highwayCacheSize == size && highwayNormalRaster != null && highwaySoloRaster != null && highwayNoteRaster != null) return;
            DisposeHighwayCache();
            highwayCacheTop = Math.Max(0, (int)Math.Floor(geo.Horizon) - 1);
            int bottom = Math.Min(size.Height, (int)Math.Ceiling(geo.Hitbox) + 2);
            var cacheSize = new Size(size.Width, Math.Max(1, bottom - highwayCacheTop));
            try
            {
                highwayNormalRaster = new HighwayRaster(cacheSize, geo, highwayCacheTop, RESOURCE_TRACK);
                highwaySoloRaster = new HighwayRaster(cacheSize, geo, highwayCacheTop, RESOURCE_TRACK_SOLO ?? RESOURCE_TRACK);
                highwayNoteRaster = new HighwayNoteRaster(geo.Width);
                highwayCacheSize = size;
            }
            catch
            {
                DisposeHighwayCache();
                throw;
            }
        }

        // A true inverse-perspective texture sampler: each destination pixel
        // maps back to its actual position on the highway. No strip seams,
        // overlapping rectangles or large collections of pre-rendered frames.
        private sealed class HighwayRaster : IDisposable
        {
            private struct Row
            {
                public int Left, Right, XStart, XStep, Level, LevelBlend;
                public double Depth;
            }

            private readonly Bitmap frame;
            private readonly int width, height, textureWidth;
            private readonly int[][] mipRows;
            private readonly int[] mipHeights;
            private readonly Row[] rows;
            private readonly int[] pixels, sampleLine;
            private double lastTime = double.NaN;

            public HighwayRaster(Size size, HighwayGeometry geo, int cacheTop, Image source)
            {
                width = size.Width;
                height = size.Height;
                textureWidth = source?.Width ?? 1;
                int sourceHeight = source?.Height ?? 1;

                // Mirror the original vertically, so the repeating scroll has no
                // discontinuity. Pre-filter only the longitudinal dimension:
                // steep perspective compresses that axis most at the horizon.
                int[] texture = new int[textureWidth * sourceHeight * 2];
                if (source != null)
                {
                    using (var bitmap = new Bitmap(textureWidth, sourceHeight, PixelFormat.Format32bppArgb))
                    {
                        using (var g = Graphics.FromImage(bitmap))
                        {
                            g.CompositingMode = CompositingMode.SourceCopy;
                            g.DrawImageUnscaled(source, 0, 0);
                        }
                        var data = bitmap.LockBits(new Rectangle(0, 0, textureWidth, sourceHeight),
                            ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                        try
                        {
                            for (int y = 0; y < sourceHeight; y++)
                                Marshal.Copy(IntPtr.Add(data.Scan0, y * data.Stride), texture, y * textureWidth, textureWidth);
                        }
                        finally { bitmap.UnlockBits(data); }
                    }
                }
                else texture[0] = Color.DarkSlateGray.ToArgb();

                for (int y = 0; y < sourceHeight; y++)
                    Array.Copy(texture, (sourceHeight - 1 - y) * textureWidth,
                        texture, (sourceHeight + y) * textureWidth, textureWidth);

                var levels = new List<int[]> { texture };
                var heights = new List<int> { sourceHeight * 2 };
                while (heights[heights.Count - 1] > 1)
                {
                    var previous = levels[levels.Count - 1];
                    int previousHeight = heights[heights.Count - 1];
                    int nextHeight = Math.Max(1, (previousHeight + 1) / 2);
                    var next = new int[textureWidth * nextHeight];
                    for (int y = 0; y < nextHeight; y++)
                    {
                        int a = (y * 2) * textureWidth;
                        int b = Math.Min(previousHeight - 1, y * 2 + 1) * textureWidth;
                        int dest = y * textureWidth;
                        for (int x = 0; x < textureWidth; x++)
                            next[dest + x] = Mix(previous[a + x], previous[b + x], 128);
                    }
                    levels.Add(next);
                    heights.Add(nextHeight);
                }
                mipRows = levels.ToArray();
                mipHeights = heights.ToArray();

                rows = new Row[height];
                double spanY = geo.Hitbox - geo.Horizon;
                for (int y = 0; y < height; y++)
                {
                    double p = (cacheTop + y + 0.5 - geo.Horizon) / spanY;
                    if (p < 0.0 || p > 1.0) continue;

                    // Inverse of ProjectHighwayDepth(t).
                    double denominator = HighwayAngle + (1.0 - HighwayAngle) * p;
                    double depth = p / denominator;
                    double left = geo.Left(p);
                    double span = geo.Span(p);
                    int first = Math.Max(0, (int)Math.Ceiling(left - 0.5));
                    int last = Math.Min(width, (int)Math.Ceiling(left + span - 0.5));
                    if (last <= first) continue;

                    // Source texel footprint of a single projected screen row.
                    double footprint = sourceHeight * HighwayAngle / (denominator * denominator * spanY);
                    double lod = Math.Max(0.0, Math.Min(mipRows.Length - 1.0, Math.Log(Math.Max(1.0, footprint), 2.0)));
                    int level = (int)lod;
                    double scale = textureWidth / span;
                    rows[y] = new Row
                    {
                        Left = first,
                        Right = last,
                        XStart = (int)Math.Round(((first + 0.5 - left) * scale - 0.5) * 65536.0),
                        XStep = (int)Math.Round(scale * 65536.0),
                        Depth = depth,
                        Level = level,
                        LevelBlend = level + 1 < mipRows.Length ? (int)((lod - level) * 256.0) : 0
                    };
                }

                pixels = new int[width * height];
                sampleLine = new int[textureWidth];
                frame = new Bitmap(width, height, PixelFormat.Format32bppPArgb);
            }

            public Bitmap Render(double time)
            {
                if (time == lastTime) return frame;
                double scroll = (-time / HighwayWindow) % 2.0;
                if (scroll < 0.0) scroll += 2.0;
                int maxX = (textureWidth - 1) << 16;

                for (int y = 0; y < height; y++)
                {
                    Row row = rows[y];
                    if (row.Right <= row.Left) continue;

                    // One vertically filtered texture scanline, shared by every
                    // horizontal sample on this projected screen row.
                    double v = (row.Depth + scroll) * 0.5;
                    GetRows(row.Level, v, out int a, out int b, out int weight);
                    int[] level = mipRows[row.Level];
                    if (row.LevelBlend > 0)
                    {
                        GetRows(row.Level + 1, v, out int c, out int d, out int blendWeight);
                        int[] coarser = mipRows[row.Level + 1];
                        for (int x = 0; x < textureWidth; x++)
                            sampleLine[x] = Mix(Mix(level[a + x], level[b + x], weight),
                                Mix(coarser[c + x], coarser[d + x], blendWeight), row.LevelBlend);
                    }
                    else
                    {
                        for (int x = 0; x < textureWidth; x++)
                            sampleLine[x] = Mix(level[a + x], level[b + x], weight);
                    }

                    int sx = row.XStart;
                    int dest = y * width + row.Left;
                    for (int x = row.Left; x < row.Right; x++, dest++, sx += row.XStep)
                    {
                        if (sx <= 0) pixels[dest] = sampleLine[0];
                        else if (sx >= maxX) pixels[dest] = sampleLine[textureWidth - 1];
                        else
                        {
                            int ix = sx >> 16;
                            pixels[dest] = Mix(sampleLine[ix], sampleLine[ix + 1], (sx >> 8) & 255);
                        }
                    }
                }

                var data = frame.LockBits(new Rectangle(0, 0, width, height),
                    ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
                try
                {
                    if (data.Stride == width * 4) Marshal.Copy(pixels, 0, data.Scan0, pixels.Length);
                    else for (int y = 0; y < height; y++)
                        Marshal.Copy(pixels, y * width, IntPtr.Add(data.Scan0, y * data.Stride), width);
                }
                finally { frame.UnlockBits(data); }
                lastTime = time;
                return frame;
            }

            private void GetRows(int level, double v, out int a, out int b, out int weight)
            {
                int h = mipHeights[level];
                double pos = v * h - 0.5;
                int floor = (int)Math.Floor(pos);
                weight = (int)((pos - floor) * 256.0);
                int first = ((floor % h) + h) % h;
                a = first * textureWidth;
                b = ((first + 1) % h) * textureWidth;
            }

            private static int Mix(int a, int b, int weight)
            {
                uint w = (uint)weight;
                uint inverse = 256u - w;
                uint ua = (uint)a, ub = (uint)b;
                uint rb = (((ua & 0x00FF00FFu) * inverse + (ub & 0x00FF00FFu) * w) >> 8) & 0x00FF00FFu;
                uint green = (((ua & 0x0000FF00u) * inverse + (ub & 0x0000FF00u) * w) >> 8) & 0x0000FF00u;
                return unchecked((int)(0xFF000000u | rb | green));
            }

            public void Dispose() => frame.Dispose();
        }
        private static bool GetVisibleMarker(SpecialMarker marker, double now, out double far, out double near)
        {
            far = near = 0;
            if (marker.MarkerEnd <= now || marker.MarkerBegin >= now + HighwayWindow) return false;
            far = DepthAtTime(marker.MarkerEnd, now);
            near = DepthAtTime(marker.MarkerBegin, now);
            return near > far;
        }

        private void DrawSoloBackground(Graphics g, HighwayGeometry geo, MIDITrack track, double now, double textureTime)
        {
            if (track?.Solos == null || highwaySoloRaster == null) return;
            Bitmap frame = null;
            foreach (var marker in track.Solos)
            {
                if (marker.MarkerBegin > now + HighwayWindow) break;
                if (!GetVisibleMarker(marker, now, out double far, out double near)) continue;
                if (frame == null) frame = highwaySoloRaster.Render(textureTime);
                var state = g.Save();
                using (var path = new GraphicsPath())
                {
                    path.AddPolygon(geo.Band(far, near));
                    g.SetClip(path, CombineMode.Intersect);
                    g.DrawImageUnscaled(frame, 0, highwayCacheTop);
                }
                g.Restore(state);
            }
        }

        private static void DrawMarkerBands(Graphics g, HighwayGeometry geo, List<SpecialMarker> markers,
            double now, Color color)
        {
            if (markers == null) return;
            using (var brush = new SolidBrush(color))
            {
                foreach (var marker in markers)
                {
                    if (marker.MarkerBegin > now + HighwayWindow) break;
                    if (GetVisibleMarker(marker, now, out double far, out double near))
                        g.FillPolygon(brush, geo.Band(far, near));
                }
            }
        }

        private static int FindFirstBeat(IReadOnlyList<HighwayBeat> beats, double time)
        {
            int low = 0, high = beats.Count;
            while (low < high)
            {
                int mid = low + (high - low) / 2;
                if (beats[mid].TimeSeconds < time) low = mid + 1;
                else high = mid;
            }
            return low;
        }

        private void DrawHighwayBeatLines(Graphics g, HighwayGeometry geo, double now)
        {
            var beats = MIDITools.HighwayBeats;
            if (beats == null || beats.Count == 0) return;
            int first = FindFirstBeat(beats, now);
            using (var beatPen = new Pen(Color.FromArgb(65, Color.White), 1f))
            using (var measurePen = new Pen(Color.FromArgb(135, Color.White), 2f))
            {
                for (int i = first; i < beats.Count; i++)
                {
                    var beat = beats[i];
                    if (beat.TimeSeconds > now + HighwayWindow) break;
                    double p = DepthAtTime(beat.TimeSeconds, now);
                    float y = geo.Y(p);
                    float left = geo.Left(p);
                    g.DrawLine(beat.IsMeasure ? measurePen : beatPen, left, y, left + geo.Span(p), y);
                }
            }
        }

        // cPlayer-style rails: taper the gray outer ribbon and bright inner edge with depth.
        private static void DrawHighwayBorders(Graphics g, HighwayGeometry geo)
        {
            const float inset = 3f;
            const float topOpen = 1.5f;
            const float outerTop = 4f;
            const float outerBottom = 8f;
            float topLeft = geo.Left(0) + inset - topOpen;
            float bottomLeft = geo.Left(1) + inset;
            float topRight = geo.Left(0) + geo.Span(0) - inset + topOpen;
            float bottomRight = geo.Left(1) + geo.Width - inset;
            float y0 = geo.Horizon;
            float y1 = geo.Hitbox;
            float hiTop = Math.Max(1f, outerTop * HighwayAngle);
            float hiBottom = Math.Max(1f, outerBottom * HighwayAngle);

            using (var border = new SolidBrush(Color.DarkGray))
            using (var highlight = new SolidBrush(Color.White))
            {
                g.FillPolygon(border, new[]
                {
                    new PointF(topLeft - outerTop, y0), new PointF(topLeft, y0),
                    new PointF(bottomLeft, y1), new PointF(bottomLeft - outerBottom, y1)
                });
                g.FillPolygon(border, new[]
                {
                    new PointF(topRight, y0), new PointF(topRight + outerTop, y0),
                    new PointF(bottomRight + outerBottom, y1), new PointF(bottomRight, y1)
                });
                g.FillPolygon(highlight, new[]
                {
                    new PointF(topLeft + 1, y0), new PointF(topLeft + 1 + hiTop, y0),
                    new PointF(bottomLeft + 1 + hiBottom, y1), new PointF(bottomLeft + 1, y1)
                });
                g.FillPolygon(highlight, new[]
                {
                    new PointF(topRight - 1 - hiTop, y0), new PointF(topRight - 1, y0),
                    new PointF(bottomRight - 1, y1), new PointF(bottomRight - 1 - hiBottom, y1)
                });
            }
        }

        private static int FindFirstNote(List<MIDINote> notes, double minimumTime)
        {
            int low = 0, high = notes.Count;
            while (low < high)
            {
                int mid = low + (high - low) / 2;
                if (notes[mid].NoteStart < minimumTime) low = mid + 1;
                else high = mid;
            }
            return low;
        }

        // Render each pad/cymbal into a tiny reusable 3x scratch surface.
        // Integer placement of the final rectangle preserves the fractional
        // location already encoded in its downsampled alpha coverage.
        private sealed class HighwayNoteRaster : IDisposable
        {
            private const int Scale = 3;
            private const int Padding = 2;
            private readonly Bitmap surface;
            private readonly Bitmap resolved;
            private readonly Graphics graphics;

            public HighwayNoteRaster(float highwayWidth)
            {
                float laneWidth = highwayWidth / 4f;
                int width = (int)Math.Ceiling(laneWidth * Math.Max(PadWidthRatio, CymbalWidthRatio)) + Padding * 2 + 2;
                int height = (int)Math.Ceiling(laneWidth * 0.32f) + Padding * 2 + 2;
                surface = new Bitmap(width * Scale, height * Scale, PixelFormat.Format32bppPArgb);
                try
                {
                    resolved = new Bitmap(width, height, PixelFormat.Format32bppPArgb);
                    graphics = Graphics.FromImage(surface);
                    // The 3x sample grid provides antialiasing; bilinear filtering
                    // avoids the expense of two GDI+ high-quality scaling passes.
                    graphics.InterpolationMode = InterpolationMode.Bilinear;
                    graphics.PixelOffsetMode = PixelOffsetMode.Half;
                    graphics.CompositingQuality = CompositingQuality.HighSpeed;
                    graphics.CompositingMode = CompositingMode.SourceCopy;
                    graphics.SmoothingMode = SmoothingMode.None;
                }
                catch
                {
                    graphics?.Dispose();
                    resolved?.Dispose();
                    surface.Dispose();
                    throw;
                }
            }

            public void Draw(Graphics target, Bitmap image, float x, float y, float width, float height)
            {
                if (width <= 0 || height <= 0) return;
                int left = (int)Math.Floor(x) - Padding;
                int top = (int)Math.Floor(y) - Padding;
                int right = (int)Math.Ceiling(x + width) + Padding;
                int bottom = (int)Math.Ceiling(y + height) + Padding;
                var destination = Rectangle.FromLTRB(left, top, right, bottom);
                int sourceWidth = destination.Width * Scale;
                int sourceHeight = destination.Height * Scale;
                if (sourceWidth > surface.Width || sourceHeight > surface.Height)
                {
                    target.DrawImage(image, x, y, width, height);
                    return;
                }

                graphics.Clear(Color.Transparent);
                graphics.DrawImage(image, (x - left) * Scale, (y - top) * Scale,
                    width * Scale, height * Scale);
                graphics.Flush(FlushIntention.Sync);
                Resolve(destination.Width, destination.Height);
                // The resolved image already contains the subpixel coverage.
                // Composite it at integer coordinates without another scaling pass.
                target.DrawImageUnscaledAndClipped(resolved, destination);
            }

            private unsafe void Resolve(int width, int height)
            {
                var sourceData = surface.LockBits(new Rectangle(0, 0, width * Scale, height * Scale),
                    ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
                try
                {
                    var destData = resolved.LockBits(new Rectangle(0, 0, width, height),
                        ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
                    try
                    {
                        const uint pairMask = 0x00FF00FF;
                        for (int y = 0; y < height; y++)
                        {
                            uint* a = (uint*)((byte*)sourceData.Scan0 + (y * 3) * sourceData.Stride);
                            uint* b = (uint*)((byte*)a + sourceData.Stride);
                            uint* c = (uint*)((byte*)b + sourceData.Stride);
                            uint* output = (uint*)((byte*)destData.Scan0 + y * destData.Stride);
                            for (int x = 0; x < width; x++)
                            {
                                int n = x * 3;
                                uint p0 = a[n], p1 = a[n + 1], p2 = a[n + 2];
                                uint p3 = b[n], p4 = b[n + 1], p5 = b[n + 2];
                                uint p6 = c[n], p7 = c[n + 1], p8 = c[n + 2];
                                uint rb = (p0 & pairMask) + (p1 & pairMask) + (p2 & pairMask)
                                    + (p3 & pairMask) + (p4 & pairMask) + (p5 & pairMask)
                                    + (p6 & pairMask) + (p7 & pairMask) + (p8 & pairMask);
                                uint ag = ((p0 >> 8) & pairMask) + ((p1 >> 8) & pairMask) + ((p2 >> 8) & pairMask)
                                    + ((p3 >> 8) & pairMask) + ((p4 >> 8) & pairMask) + ((p5 >> 8) & pairMask)
                                    + ((p6 >> 8) & pairMask) + ((p7 >> 8) & pairMask) + ((p8 >> 8) & pairMask);
                                // Average premultiplied BGRA, preserving the alpha edge.
                                output[x] = (((rb & 0xFFFF) + 4) / 9)
                                    | ((((ag & 0xFFFF) + 4) / 9) << 8)
                                    | ((((rb >> 16) + 4) / 9) << 16)
                                    | ((((ag >> 16) + 4) / 9) << 24);
                            }
                        }
                    }
                    finally { resolved.UnlockBits(destData); }
                }
                finally { surface.UnlockBits(sourceData); }
            }

            public void Dispose()
            {
                graphics.Dispose();
                resolved.Dispose();
                surface.Dispose();
            }
        }

        private void DrawHighwayNotes(Graphics g, HighwayGeometry geo, MIDITrack track, double now, bool kicks)
        {
            if (track?.ChartedNotes == null) return;
            var notes = track.ChartedNotes;
            int start = FindFirstNote(notes, now - NoteAfterHit);
            int end = FindFirstNote(notes, now + HighwayWindow);

            // Draw distant notes first, so closer notes can naturally overlap them.
            for (int i = end - 1; i >= start; i--)
            {
                var note = notes[i];
                Color color = GetNoteColor(note.NoteNumber);
                if ((color == ChartOrange) != kicks) continue;
                double p = DepthAtTime(note.NoteStart, now);
                float span = geo.Span(p);
                float left = geo.Left(p);
                float y = geo.Y(p);
                float laneWidth = span / 4f;
                // No early snap. Reaching the target means the actual chart time has arrived.
                bool atHit = now >= note.NoteStart;

                if (kicks)
                {
                    float h = laneWidth * 0.08f; //float h = (float)(4f + p * 3f) * (atHit ? 1.25f : 1f);
                    using (var brush = new SolidBrush(note.hasOD ? Color.WhiteSmoke : Color.FromArgb(255, 180, 28)))
                        g.FillRectangle(brush, left, y - h / 2f, span, h);
                    continue;
                }

                int lane;
                Bitmap image;
                bool cymbal = color != ChartRed && !note.isTom && !radioDrums.Checked;
                if (color == ChartRed)
                {
                    lane = 0;
                    image = note.hasOD ? RESOURCE_TOM_OD : RESOURCE_SNARE;
                }
                else if (color == ChartYellow)
                {
                    lane = 1;
                    image = cymbal ? (note.hasOD ? RESOURCE_CYMBAL_OD : RESOURCE_CYMBAL_Y)
                        : (note.hasOD ? RESOURCE_TOM_OD : RESOURCE_TOM_Y);
                }
                else if (color == ChartBlue)
                {
                    lane = 2;
                    image = cymbal ? (note.hasOD ? RESOURCE_CYMBAL_OD : RESOURCE_CYMBAL_B)
                        : (note.hasOD ? RESOURCE_TOM_OD : RESOURCE_TOM_B);
                }
                else if (color == ChartGreen)
                {
                    lane = 3;
                    image = cymbal ? (note.hasOD ? RESOURCE_CYMBAL_OD : RESOURCE_CYMBAL_G)
                        : (note.hasOD ? RESOURCE_TOM_OD : RESOURCE_TOM_G);
                }
                else continue;

                if (image == null) continue;
                float width = laneWidth * (cymbal ? CymbalWidthRatio : PadWidthRatio);

                float height = image.Height * width / image.Width
                    * (cymbal ? CymbalHeightRatio : PadHeightRatio);

                height = Math.Min(height, laneWidth * 0.32f);

                float x = left + lane * laneWidth + (laneWidth - width) / 2f;

                highwayNoteRaster.Draw(g, image, x, y - height / 2f, width, height);
            }
        }

        private void DrawHighwayReceptors(Graphics g, HighwayGeometry geo)
        {
            var colors = new[] { ChartRed, ChartYellow, ChartBlue, ChartGreen };
            float laneWidth = geo.Width / 4f;
            using (var baseBrush = new SolidBrush(Color.FromArgb(180, 22, 25, 29)))
            using (var line = new Pen(Color.FromArgb(125, 220, 220, 220), 1f))
            {
                g.FillRectangle(baseBrush, geo.Left(1), geo.Hitbox - 9f, geo.Width, 18f);
                g.DrawLine(line, geo.Left(1), geo.Hitbox, geo.Left(1) + geo.Width, geo.Hitbox);
                for (int i = 0; i < 4; i++)
                {
                    using (var pen = new Pen(colors[i], 2.5f))
                    {
                        float w = laneWidth * 0.75f;
                        float x = geo.Left(1) + i * laneWidth + (laneWidth - w) / 2f;
                        g.DrawRectangle(pen, x, geo.Hitbox - 6f, w, 12f);
                    }
                }
            }
        }

        private void UpdateHighwaySpectrum()
        {
            long elapsed = spectrumClock.ElapsedMilliseconds;
            if (elapsed - lastSpectrumUpdate < 33) return;
            lastSpectrumUpdate = elapsed;
            if (BassMixer == 0 || Bass.BASS_ChannelIsActive(BassMixer) != BASSActive.BASS_ACTIVE_PLAYING)
            {
                ResetHighwaySpectrum();
                return;
            }

            int result = Bass.BASS_ChannelGetData(BassMixer, highwayFft, (int)BASSData.BASS_DATA_FFT2048);
            if (result < 0) return;
            var info = Bass.BASS_ChannelGetInfo(BassMixer);
            if (info == null || info.freq <= 0) return;
            double binHz = info.freq / (double)FftSize;
            double topHz = Math.Min(16000, info.freq / 2.0);
            double ratio = topHz / 45.0;

            for (int i = 0; i < SpectrumBands; i++)
            {
                double lowHz = 45 * Math.Pow(ratio, i / (double)SpectrumBands);
                double highHz = 45 * Math.Pow(ratio, (i + 1.0) / SpectrumBands);
                int low = Math.Max(1, Math.Min(highwayFft.Length - 1, (int)(lowHz / binHz)));
                int high = Math.Min(highwayFft.Length, Math.Max(low + 1, (int)Math.Ceiling(highHz / binHz)));
                float peak = 0;
                for (int j = low; j < high; j++) peak = Math.Max(peak, highwayFft[j]);
                double db = 20 * Math.Log10(Math.Max(peak, 0.000001f));
                float target = (float)Math.Max(0, Math.Min(1, (db + 65) / 53));
                float speed = target > highwaySpectrum[i] ? 0.72f : 0.22f;
                highwaySpectrum[i] += (target - highwaySpectrum[i]) * speed;
            }
        }

        private void ResetHighwaySpectrum() => Array.Clear(highwaySpectrum, 0, highwaySpectrum.Length);

        private void DrawHighwaySpectrum(Graphics g, Size size)
        {
            const float margin = 12f;
            float top = 14f;
            float bottom = size.Height * 0.45f - 8f;
            float height = bottom - top;
            float available = size.Width - margin * 2;
            if (height <= 1 || available <= 1) return;
            float step = available / SpectrumBands;
            float barWidth = Math.Max(1, step * 0.73f);

            using (var gradient = new LinearGradientBrush(new RectangleF(margin, top, available, height),
                Color.FromArgb(85, 195, 255),
                Color.FromArgb(20, 55, 170),
                LinearGradientMode.Vertical))
            {
                for (int i = 0; i < SpectrumBands; i++)
                {
                    float h = highwaySpectrum[i] * height;
                    if (h < 1) continue;
                    float x = margin + i * step + (step - barWidth) / 2f;
                    g.FillRectangle(gradient, x, bottom - h, barWidth, h);
                }
            }
        }

        // Do not trigger sounds or controller lights from Paint. This runs on the playback timer.
        private void UpdateHighwayAutoPlay(double now)
        {
            if (!autoPlayWithChart.Checked || ActiveChart?.ChartedNotes == null) return;
            foreach (var note in ActiveChart.ChartedNotes)
            {
                if (note.NoteStart > now) break;
                if (note.Played)
                {
                    if (!note.Stopped && note.NoteEnd + 0.5 <= now)
                    {
                        UpdateNoteState(note.NoteNumber, note.isTom);
                        note.Stopped = true;
                    }
                }
                else if (note.NoteStart >= now - HitWindow || note.NoteEnd > now)
                {
                    PlayNoteStream(note.NoteNumber, note.isTom);
                    note.Played = true;
                }
            }
        }

        private void DrawVisuals()
        {
            UpdateHighwayAutoPlay(GetCorrectedTime());
            UpdateHighwaySpectrum();
            picTrack.Invalidate();
        }

        private const double DrumRestCountdownSeconds = 5.0;

        // Use the selected chart and the same corrected time as the highway.
        // No countdown after the final note, or for gaps of five seconds or less.
        private static int GetRestCountdown(List<MIDINote> notes, double now,
        double songStart, out double secondsRemaining)
        {
            secondsRemaining = 0.0;
            if (notes == null || notes.Count == 0) return 0;

            now = Math.Max(now, songStart);

            int next = FindFirstNote(notes, now);
            if (next >= notes.Count) return 0;

            double nextTime = notes[next].NoteStart;
            double previousTime = next == 0
                ? songStart
                : Math.Max(songStart, notes[next - 1].NoteStart);

            if (nextTime - previousTime <= DrumRestCountdownSeconds ||
                nextTime <= now + HighwayWindow) return 0;

            secondsRemaining = nextTime - now;
            return (int)Math.Ceiling(secondsRemaining);
        }

        private void DrawRestCountdown(Graphics g, HighwayGeometry geo, MIDITrack track, double now)
        {
            if (!PlaybackTimer.Enabled || track?.ChartedNotes == null) return;

            // Positive delay means the actual audio starts before chart time zero.
            double songStart = -(folderSong?.ChartDelaySeconds ?? 0.0);
            int number = GetRestCountdown(track.ChartedNotes, now, songStart, out double remaining);
            if (number == 0) return;

            // Briefly bright at each digit change, then gradually dim. Keep the
            // number above the highway so notes approaching the receptors stay visible.
            double phase = Math.Max(0.0, Math.Min(1.0, number - remaining));
            int alpha = (int)(255.0 - 140.0 * phase * phase);
            float emSize = Math.Min(geo.Width * 0.40f, geo.Horizon * 0.78f);
            if (emSize < 8f) return;
            var bounds = new RectangleF(0, 0, geo.Center * 2f, geo.Horizon);
            using (var path = new GraphicsPath())
            using (var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
            using (var outline = new Pen(Color.FromArgb(alpha, Color.Black), Math.Max(2f, emSize * 0.065f)) { LineJoin = LineJoin.Round })
            using (var fill = new SolidBrush(Color.FromArgb(alpha, Color.White)))
            {
                path.AddString(number.ToString(), FontFamily.GenericSansSerif,
                    (int)FontStyle.Bold, emSize, bounds, format);
                g.DrawPath(outline, path);
                g.FillPath(fill, path);
            }
        }

        private void picTrack_Paint(object sender, PaintEventArgs e)
        {
            var size = picTrack.ClientSize;
            if (size.Width < 32 || size.Height < 32) return;

            var g = e.Graphics;
            g.Clear(Color.Black);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.CompositingQuality = CompositingQuality.HighQuality;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var geo = new HighwayGeometry(size);
            EnsureHighwayCache(size, geo);

            var track = ActiveChart;
            double now = GetCorrectedTime();
            bool hasSong = track?.ChartedNotes != null && !string.IsNullOrEmpty(SongTitle);
            double textureTime = hasSong ? Math.Floor(now * TextureUpdatesPerSecond) / TextureUpdatesPerSecond : 0.0;
            var normalFrame = highwayNormalRaster.Render(textureTime);
            g.DrawImageUnscaled(normalFrame, 0, highwayCacheTop);

            if (hasSong)
            {
                DrawSoloBackground(g, geo, track, now, textureTime);
                DrawMarkerBands(g, geo, track.Fills, now, Color.FromArgb(95, 0, 210, 65));
                DrawMarkerBands(g, geo, track.Overdrive, now, Color.FromArgb(80, 255, 255, 255));
                DrawHighwayBeatLines(g, geo, now);
            }

            DrawHighwayBorders(g, geo);
            DrawHighwayReceptors(g, geo);
            if (hasSong)
            {
                DrawHighwayNotes(g, geo, track, now, true);
                DrawHighwayNotes(g, geo, track, now, false);
            }

            // Fade the highway and approaching notes into the black area below the spectrum.
            // Mask anything extending above the highway horizon.
            int fadeTop = (int)Math.Ceiling(geo.Horizon);
            g.FillRectangle(Brushes.Black, 0, 0, size.Width, fadeTop);

            // Gradually reveal the highway and approaching notes.
            var fade = new RectangleF(0, fadeTop, size.Width,
                Math.Max(1f, geo.Horizon + geo.FadeHeight - fadeTop));

            using (var brush = new LinearGradientBrush(fade,
                Color.Black, Color.FromArgb(0, Color.Black),
                LinearGradientMode.Vertical))
            {
                g.FillRectangle(brush, fade);
            }

            DrawHighwaySpectrum(g, size);
            if (hasSong) DrawRestCountdown(g, geo, track, now);
        }
    }
}