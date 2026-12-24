using System.ComponentModel;
using System.Buffers;
using System.Runtime.InteropServices;

namespace EasyDock;

/// <summary>A pooled BGRA8 (premultiplied) frame handed from the render worker to the UI thread.</summary>
internal sealed class BlurFrame
{
    public BlurFrame(byte[] pixels, int width, int height, int length)
    {
        Pixels = pixels;
        Width = width;
        Height = height;
        Length = length;
    }

    public byte[] Pixels { get; }
    public int Width { get; }
    public int Height { get; }
    public int Length { get; }

    public void Return() => ArrayPool<byte>.Shared.Return(Pixels);
}

/// <summary>
/// Captures the desktop pixels immediately behind the Dock capsule and renders
/// a continuously updated, variable-radius frosted-glass backdrop.
///
/// The capture excludes our window only for the duration of BitBlt, so the Dock
/// does not capture itself (which would create a feedback tunnel). All pixels
/// stay in memory and are replaced by the next frame.
/// </summary>
internal sealed class BackdropBlurRenderer : IDisposable
{
    public const double MaxBlurDip = 40.0;
    public const double DefaultBlurDip = 20.0;
    // The backdrop is intentionally low-frequency after blurring. Rendering at
    // 60% of DIP resolution keeps the animated blur smooth while allowing a
    // higher frame rate and less memory bandwidth than a physical-pixel texture.
    private const double TextureScale = 0.6;

    private const uint SrcCopy = 0x00CC0020;
    private const uint CaptureBlt = 0x40000000;
    private const uint DibRgbColors = 0;
    private const uint WdaExcludeFromCapture = 0x00000011;
    private const int SmXVirtualScreen = 76;
    private const int SmYVirtualScreen = 77;
    private const int SmCxVirtualScreen = 78;
    private const int SmCyVirtualScreen = 79;

    private readonly IntPtr _hwnd;
    private IntPtr _memoryDc;
    private IntPtr _bitmap;
    private IntPtr _originalBitmap;
    private int _captureWidth;
    private int _captureHeight;
    private byte[] _capture = Array.Empty<byte>();
    private byte[] _blocked = Array.Empty<byte>();
    private byte[] _rowHasVisible = Array.Empty<byte>();
    private byte[] _work = Array.Empty<byte>();
    private byte[] _scratch = Array.Empty<byte>();
    private byte[] _output = Array.Empty<byte>();
    private int _outputWidth;
    private int _outputHeight;
    private bool _hasBlurredFrame;
    private double _lastSurfaceWidthDip;
    private double _lastSurfaceHeightDip;
    private double _lastBlurDip;
    private ulong _lastCaptureHash;
    private double _lastMaskLeftDip;
    private double _lastMaskWidthDip;
    private double _lastCornerRadiusDip;
    private bool _disposed;

    public BackdropBlurRenderer(IntPtr hwnd)
    {
        _hwnd = hwnd;
    }

    /// <summary>True when the last Render found no unobstructed capture pixels.</summary>
    public bool LastFrameFullyOccluded { get; private set; }

    /// <summary>
    /// Render one frame. Returns null when the requested rectangle is outside
    /// the virtual screen (for example during the off-screen slide-in frame).
    /// </summary>
    public BlurFrame? Render(RectI screenRect, double surfaceWidthDip, double surfaceHeightDip,
        double maskLeftDip, double maskWidthDip, double cornerRadiusDip, double blurDip,
        RectI[] occluders)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        LastFrameFullyOccluded = false;
        if (screenRect.Width < 2 || screenRect.Height < 2 || surfaceWidthDip < 2 || surfaceHeightDip < 2)
            return null;

        int virtualX = GetSystemMetrics(SmXVirtualScreen);
        int virtualY = GetSystemMetrics(SmYVirtualScreen);
        int virtualWidth = GetSystemMetrics(SmCxVirtualScreen);
        int virtualHeight = GetSystemMetrics(SmCyVirtualScreen);
        if (virtualWidth <= 0 || virtualHeight <= 0 ||
            screenRect.Left < virtualX || screenRect.Top < virtualY ||
            screenRect.Right > virtualX + virtualWidth || screenRect.Bottom > virtualY + virtualHeight)
            return null;

        if (!Capture(screenRect)) return null;
        if (!ApplyOccluders(screenRect, occluders))
        {
            LastFrameFullyOccluded = true;
            _hasBlurredFrame = false;
            return null;
        }
        ulong captureHash = CaptureHash(screenRect.Width, screenRect.Height);
        bool sameBlurredFrame = _hasBlurredFrame &&
            surfaceWidthDip == _lastSurfaceWidthDip &&
            surfaceHeightDip == _lastSurfaceHeightDip &&
            blurDip == _lastBlurDip &&
            captureHash == _lastCaptureHash;
        if (sameBlurredFrame &&
            maskLeftDip == _lastMaskLeftDip &&
            maskWidthDip == _lastMaskWidthDip &&
            cornerRadiusDip == _lastCornerRadiusDip)
        {
            // No pixel behind the Dock, blur radius or capsule-mask geometry
            // changed. Keep the frame already on screen.
            return null;
        }

        if (!sameBlurredFrame)
        {
            int wantWidth = Math.Max(16, (int)Math.Ceiling(surfaceWidthDip * TextureScale));
            int wantHeight = Math.Max(16, (int)Math.Ceiling(surfaceHeightDip * TextureScale));
            // Quantise the width so small DPI/window rounding changes do not
            // allocate a new texture. Height follows the icon-size setting.
            int newOutputWidth = (wantWidth + 15) / 16 * 16;
            int newOutputHeight = wantHeight;
            if (newOutputWidth != _outputWidth || newOutputHeight != _outputHeight)
            {
                _outputWidth = newOutputWidth;
                _outputHeight = newOutputHeight;
                _work = new byte[_outputWidth * _outputHeight * 3];
                _scratch = new byte[_work.Length];
                _output = new byte[_outputWidth * _outputHeight * 4];
            }

            Resample(screenRect.Width, screenRect.Height, _outputWidth, _outputHeight);

            double aspectScale = Math.Sqrt(
                (_outputWidth / surfaceWidthDip) * (_outputHeight / surfaceHeightDip));
            double sigma = Math.Max(0.0, blurDip * aspectScale);
            int radius = BoxRadius(sigma);
            radius = Math.Min(radius, (Math.Min(_outputWidth, _outputHeight) - 1) / 2);
            if (radius > 0)
            {
                for (int pass = 0; pass < 3; ++pass)
                {
                    BoxBlurHorizontal(_work, _scratch, _outputWidth, _outputHeight, radius);
                    BoxBlurVertical(_scratch, _work, _outputWidth, _outputHeight, radius);
                }
            }
            _hasBlurredFrame = true;
            _lastSurfaceWidthDip = surfaceWidthDip;
            _lastSurfaceHeightDip = surfaceHeightDip;
            _lastBlurDip = blurDip;
            _lastCaptureHash = captureHash;
        }

        // Hovering only changes the capsule-shaped alpha mask. The blurred
        // background stays at fixed window coordinates and is revealed by it;
        // it is never stretched to a new capsule width.
        ComposePremultiplied(surfaceWidthDip, surfaceHeightDip, maskLeftDip, maskWidthDip, cornerRadiusDip);
        // The worker keeps its scratch buffers and hands only a pooled copy to
        // the UI thread, so the next capture can start without racing the display.
        byte[] pixels = ArrayPool<byte>.Shared.Rent(_output.Length);
        Buffer.BlockCopy(_output, 0, pixels, 0, _output.Length);
        _lastMaskLeftDip = maskLeftDip;
        _lastMaskWidthDip = maskWidthDip;
        _lastCornerRadiusDip = cornerRadiusDip;
        return new BlurFrame(pixels, _outputWidth, _outputHeight, _output.Length);
    }

    /// <summary>Drop cached pixels and textures when blur is switched off.</summary>
    public void Reset()
    {
        _hasBlurredFrame = false;
        _outputWidth = 0;
        _outputHeight = 0;
        _work = Array.Empty<byte>();
        _scratch = Array.Empty<byte>();
        _output = Array.Empty<byte>();
        ReleaseCaptureSurface();
        if (_capture.Length > 0)
        {
            Array.Clear(_capture);
            _capture = Array.Empty<byte>();
        }
        _blocked = Array.Empty<byte>();
        _rowHasVisible = Array.Empty<byte>();
    }

    /// <summary>
    /// Replace samples covered by windows above the Dock with the nearest
    /// unobstructed desktop pixels. Occluded regions are not visible anyway,
    /// but without this fill their colors would bleed into the visible capsule
    /// through the blur kernel. Returns false when nothing is unobstructed.
    /// </summary>
    private bool ApplyOccluders(RectI surface, RectI[] occluders)
    {
        if (occluders.Length == 0) return true;
        int width = _captureWidth;
        int height = _captureHeight;
        int pixelCount = width * height;
        _blocked.AsSpan(0, pixelCount).Clear();
        foreach (RectI clip in occluders)
        {
            int x0 = Math.Clamp(clip.Left - surface.Left, 0, width);
            int x1 = Math.Clamp(clip.Right - surface.Left, 0, width);
            int y0 = Math.Clamp(clip.Top - surface.Top, 0, height);
            int y1 = Math.Clamp(clip.Bottom - surface.Top, 0, height);
            if (x1 <= x0 || y1 <= y0) continue;
            for (int y = y0; y < y1; ++y)
                _blocked.AsSpan(y * width + x0, x1 - x0).Fill(1);
        }

        int firstGoodRow = -1;
        for (int y = 0; y < height; ++y)
        {
            int row = y * width;
            ReadOnlySpan<byte> blockedRow = _blocked.AsSpan(row, width);
            int firstClear = -1;
            for (int x = 0; x < width; ++x)
            {
                if (blockedRow[x] == 0)
                {
                    firstClear = x;
                    break;
                }
            }
            if (firstClear < 0)
            {
                _rowHasVisible[y] = 0;
                continue;
            }
            _rowHasVisible[y] = 1;
            if (firstGoodRow < 0) firstGoodRow = y;
            for (int x = 0; x < firstClear; ++x) CopyCapturePixel(row, firstClear, x);
            int lastClear = firstClear;
            for (int x = firstClear + 1; x < width; ++x)
            {
                if (blockedRow[x] == 0) lastClear = x;
                else CopyCapturePixel(row, lastClear, x);
            }
        }

        if (firstGoodRow < 0)
        {
            Array.Clear(_capture, 0, _capture.Length);
            return false;
        }
        int stride = width * 4;
        int lastGoodRow = firstGoodRow;
        for (int y = firstGoodRow + 1; y < height; ++y)
        {
            if (_rowHasVisible[y] != 0)
            {
                lastGoodRow = y;
                continue;
            }
            Buffer.BlockCopy(_capture, lastGoodRow * stride, _capture, y * stride, stride);
        }
        for (int y = firstGoodRow - 1; y >= 0; --y)
            Buffer.BlockCopy(_capture, firstGoodRow * stride, _capture, y * stride, stride);
        return true;
    }

    private void CopyCapturePixel(int row, int sourceX, int targetX)
    {
        int source = (row + sourceX) * 4;
        int target = (row + targetX) * 4;
        _capture[target] = _capture[source];
        _capture[target + 1] = _capture[source + 1];
        _capture[target + 2] = _capture[source + 2];
        _capture[target + 3] = _capture[source + 3];
    }

    private ulong CaptureHash(int width, int height)
    {
        ReadOnlySpan<uint> words = MemoryMarshal.Cast<byte, uint>(
            _capture.AsSpan(0, width * height * 4));
        ulong hash = 14695981039346656037UL;
        foreach (uint word in words)
        {
            hash ^= word;
            hash *= 1099511628211UL;
        }
        return hash;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Reset();
        if (_memoryDc != IntPtr.Zero)
        {
            DeleteDC(_memoryDc);
            _memoryDc = IntPtr.Zero;
        }
    }

    private void ReleaseCaptureSurface()
    {
        if (_bitmap != IntPtr.Zero)
        {
            DeleteObject(_bitmap);
            _bitmap = IntPtr.Zero;
        }
        _originalBitmap = IntPtr.Zero;
        _captureWidth = 0;
        _captureHeight = 0;
    }

    private bool Capture(RectI rect)
    {
        int width = rect.Width;
        int height = rect.Height;
        if (width != _captureWidth || height != _captureHeight)
        {
            ReleaseCaptureSurface();
            _captureWidth = width;
            _captureHeight = height;
            _capture = new byte[width * height * 4];
            _blocked = new byte[width * height];
            _rowHasVisible = new byte[height];
        }

        IntPtr screenDc = GetDC(IntPtr.Zero);
        if (screenDc == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error(), "GetDC(screen) failed");
        bool excluded = false;
        try
        {
            if (_memoryDc == IntPtr.Zero)
            {
                _memoryDc = CreateCompatibleDC(screenDc);
                if (_memoryDc == IntPtr.Zero)
                    throw new Win32Exception(Marshal.GetLastWin32Error(), "CreateCompatibleDC failed");
            }
            if (_bitmap == IntPtr.Zero)
            {
                _bitmap = CreateCompatibleBitmap(screenDc, width, height);
                if (_bitmap == IntPtr.Zero)
                    throw new Win32Exception(Marshal.GetLastWin32Error(), "CreateCompatibleBitmap failed");
                _originalBitmap = SelectObject(_memoryDc, _bitmap);
                SelectObject(_memoryDc, _originalBitmap);
            }

            // WDA_EXCLUDEFROMCAPTURE is supported from Windows 10 2004. Windows
            // honors it immediately for BitBlt. Reset it in finally so the Dock
            // remains visible to normal screenshots and screen recordings.
            if (!SetWindowDisplayAffinity(_hwnd, WdaExcludeFromCapture))
                throw new Win32Exception(Marshal.GetLastWin32Error(), "SetWindowDisplayAffinity failed");
            excluded = true;

            IntPtr previous = SelectObject(_memoryDc, _bitmap);
            try
            {
                bool copied = BitBlt(_memoryDc, 0, 0, width, height, screenDc, rect.Left, rect.Top, SrcCopy | CaptureBlt);
                int error = copied ? 0 : Marshal.GetLastWin32Error();
                if (!copied) throw new Win32Exception(error, "BitBlt(screen) failed");
            }
            finally
            {
                SelectObject(_memoryDc, previous);
                // Keep the exclusion window as short as possible: only BitBlt
                // needs to see the desktop without the Dock. Screenshots and
                // recordings stay normal while GetDIBits and the blur run.
                if (excluded)
                {
                    _ = SetWindowDisplayAffinity(_hwnd, 0);
                    excluded = false;
                }
            }

            var info = new BitmapInfo
            {
                Header = new BitmapInfoHeader
                {
                    Size = (uint)Marshal.SizeOf<BitmapInfoHeader>(),
                    Width = width,
                    Height = -height, // top-down rows
                    Planes = 1,
                    BitCount = 32,
                    Compression = 0, // BI_RGB
                },
            };
            int rows = GetDIBits(_memoryDc, _bitmap, 0, (uint)height, _capture, ref info, DibRgbColors);
            if (rows != height)
                throw new Win32Exception(Marshal.GetLastWin32Error(), "GetDIBits failed");
            return true;
        }
        finally
        {
            if (excluded) _ = SetWindowDisplayAffinity(_hwnd, 0);
            _ = ReleaseDC(IntPtr.Zero, screenDc);
        }
    }

    /// <summary>
    /// Area-average the physical-pixel screen capture down to DIP-ish texture
    /// pixels. Averaging first avoids shimmering thin text/high-contrast edges
    /// as the screen behind the Dock changes.
    /// </summary>
    private void Resample(int sourceWidth, int sourceHeight, int width, int height)
    {
        double scaleX = (double)sourceWidth / width;
        double scaleY = (double)sourceHeight / height;
        for (int y = 0; y < height; ++y)
        {
            double sourceTop = y * scaleY;
            double sourceBottom = (y + 1) * scaleY;
            int firstY = (int)Math.Floor(sourceTop);
            int lastY = Math.Min(sourceHeight, (int)Math.Ceiling(sourceBottom));
            for (int x = 0; x < width; ++x)
            {
                double sourceLeft = x * scaleX;
                double sourceRight = (x + 1) * scaleX;
                int firstX = (int)Math.Floor(sourceLeft);
                int lastX = Math.Min(sourceWidth, (int)Math.Ceiling(sourceRight));
                double blue = 0, green = 0, red = 0, total = 0;
                for (int sy = firstY; sy < lastY; ++sy)
                {
                    double wy = Math.Min(sy + 1, sourceBottom) - Math.Max(sy, sourceTop);
                    if (wy <= 0) continue;
                    int row = sy * sourceWidth;
                    for (int sx = firstX; sx < lastX; ++sx)
                    {
                        double wx = Math.Min(sx + 1, sourceRight) - Math.Max(sx, sourceLeft);
                        if (wx <= 0) continue;
                        double weight = wx * wy;
                        int pixel = (row + sx) * 4;
                        blue += _capture[pixel] * weight;
                        green += _capture[pixel + 1] * weight;
                        red += _capture[pixel + 2] * weight;
                        total += weight;
                    }
                }
                int output = (y * width + x) * 3;
                if (total > 0)
                {
                    _work[output] = (byte)Math.Clamp((int)Math.Round(blue / total), 0, 255);
                    _work[output + 1] = (byte)Math.Clamp((int)Math.Round(green / total), 0, 255);
                    _work[output + 2] = (byte)Math.Clamp((int)Math.Round(red / total), 0, 255);
                }
                else
                {
                    _work[output] = 0;
                    _work[output + 1] = 0;
                    _work[output + 2] = 0;
                }
            }
        }
    }

    private static int BoxRadius(double sigma)
    {
        if (sigma < 0.35) return 0;
        // Three box passes have variance r(r+1), a close Gaussian approximation.
        double r = Math.Sqrt(sigma * sigma + 0.25) - 0.5;
        return Math.Max(1, (int)Math.Round(r));
    }

    private static void BoxBlurHorizontal(byte[] source, byte[] destination, int width, int height, int radius)
    {
        int window = radius * 2 + 1;
        double divide = 1.0 / window;
        for (int y = 0; y < height; ++y)
        {
            int row = y * width * 3;
            int sumB = 0, sumG = 0, sumR = 0;
            for (int k = -radius; k <= radius; ++k)
            {
                int sx = Math.Clamp(k, 0, width - 1) * 3;
                sumB += source[row + sx];
                sumG += source[row + sx + 1];
                sumR += source[row + sx + 2];
            }
            for (int x = 0; x < width; ++x)
            {
                int target = row + x * 3;
                destination[target] = (byte)(sumB * divide + 0.5);
                destination[target + 1] = (byte)(sumG * divide + 0.5);
                destination[target + 2] = (byte)(sumR * divide + 0.5);
                int remove = Math.Clamp(x - radius, 0, width - 1) * 3;
                int add = Math.Clamp(x + radius + 1, 0, width - 1) * 3;
                sumB += source[row + add] - source[row + remove];
                sumG += source[row + add + 1] - source[row + remove + 1];
                sumR += source[row + add + 2] - source[row + remove + 2];
            }
        }
    }

    private static void BoxBlurVertical(byte[] source, byte[] destination, int width, int height, int radius)
    {
        int window = radius * 2 + 1;
        double divide = 1.0 / window;
        int stride = width * 3;
        for (int x = 0; x < width; ++x)
        {
            int column = x * 3;
            int sumB = 0, sumG = 0, sumR = 0;
            for (int k = -radius; k <= radius; ++k)
            {
                int sy = Math.Clamp(k, 0, height - 1) * stride + column;
                sumB += source[sy];
                sumG += source[sy + 1];
                sumR += source[sy + 2];
            }
            for (int y = 0; y < height; ++y)
            {
                int target = y * stride + column;
                destination[target] = (byte)(sumB * divide + 0.5);
                destination[target + 1] = (byte)(sumG * divide + 0.5);
                destination[target + 2] = (byte)(sumR * divide + 0.5);
                int remove = (Math.Clamp(y - radius, 0, height - 1)) * stride + column;
                int add = (Math.Clamp(y + radius + 1, 0, height - 1)) * stride + column;
                sumB += source[add] - source[remove];
                sumG += source[add + 1] - source[remove + 1];
                sumR += source[add + 2] - source[remove + 2];
            }
        }
    }

    private void ComposePremultiplied(double surfaceWidthDip, double surfaceHeightDip,
        double maskLeftDip, double maskWidthDip, double cornerRadiusDip)
    {
        int width = _outputWidth;
        int height = _outputHeight;
        double pixelWidthDip = surfaceWidthDip / width;
        double pixelHeightDip = surfaceHeightDip / height;
        double maskLeft = Math.Clamp(maskLeftDip, 0, surfaceWidthDip);
        double maskWidth = Math.Clamp(maskWidthDip, 0, surfaceWidthDip - maskLeft);
        double radius = Math.Clamp(cornerRadiusDip, 0, Math.Min(maskWidth, surfaceHeightDip) / 2.0);
        double centerX = maskLeft + maskWidth / 2.0;
        double halfWidth = maskWidth / 2.0;
        double halfHeight = surfaceHeightDip / 2.0;
        double innerHalfWidth = Math.Max(0, halfWidth - radius);
        double innerHalfHeight = Math.Max(0, halfHeight - radius);

        for (int y = 0; y < height; ++y)
        {
            double centerY = (y + 0.5) * pixelHeightDip;
            double dy = Math.Abs(centerY - halfHeight) - innerHalfHeight;
            for (int x = 0; x < width; ++x)
            {
                double pixelCenterX = (x + 0.5) * pixelWidthDip;
                double dx = Math.Abs(pixelCenterX - centerX) - innerHalfWidth;
                double outsideX = Math.Max(dx, 0);
                double outsideY = Math.Max(dy, 0);
                double distance = Math.Sqrt(outsideX * outsideX + outsideY * outsideY)
                    + Math.Min(Math.Max(dx, dy), 0) - radius;
                double edgeScale = Math.Min(pixelWidthDip, pixelHeightDip);
                int alpha = (int)Math.Round(Math.Clamp(0.5 - distance / Math.Max(0.01, edgeScale), 0, 1) * 255);
                int source = (y * width + x) * 3;
                int target = (y * width + x) * 4;
                // WriteableBitmap uses premultiplied BGRA8.
                _output[target] = (byte)((_work[source] * alpha + 127) / 255);
                _output[target + 1] = (byte)((_work[source + 1] * alpha + 127) / 255);
                _output[target + 2] = (byte)((_work[source + 2] * alpha + 127) / 255);
                _output[target + 3] = (byte)alpha;
            }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfoHeader
    {
        public uint Size;
        public int Width;
        public int Height;
        public ushort Planes;
        public ushort BitCount;
        public uint Compression;
        public uint SizeImage;
        public int XPelsPerMeter;
        public int YPelsPerMeter;
        public uint ColorsUsed;
        public uint ColorsImportant;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfo
    {
        public BitmapInfoHeader Header;
        public uint Colors;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetDC(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr hwnd, IntPtr hdc);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowDisplayAffinity(IntPtr hwnd, uint affinity);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern IntPtr CreateCompatibleDC(IntPtr hdc);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern IntPtr CreateCompatibleBitmap(IntPtr hdc, int width, int height);

    [DllImport("gdi32.dll")]
    private static extern IntPtr SelectObject(IntPtr hdc, IntPtr obj);

    [DllImport("gdi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool BitBlt(IntPtr destination, int x, int y, int width, int height,
        IntPtr source, int sourceX, int sourceY, uint rasterOperation);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern int GetDIBits(IntPtr hdc, IntPtr bitmap, uint startLine, uint lines,
        [Out] byte[] bits, ref BitmapInfo info, uint usage);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteObject(IntPtr obj);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteDC(IntPtr hdc);
}
