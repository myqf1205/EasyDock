using System.ComponentModel;
using System.Buffers;
using System.Runtime.InteropServices;

namespace EasyDock;

/// <summary>A pooled opaque BGRA8 frame handed from the render worker to the UI thread.</summary>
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
/// Captures and blurs the background of the screen-anchored Dock canvas.
/// - On the desktop layer a tiny off-screen helper shows a live DWM thumbnail of
///   the desktop shell. DWM crops and scales it to the Dock canvas; it contains
///   wallpaper and desktop icons, including animated wallpapers, but excludes
///   every ordinary application window above the Dock. The caller refreshes it
///   continuously. A full-shell PrintWindow snapshot is the fallback.
/// - In front, the source is a fast BitBlt of the composited screen. The caller
///   excludes the Dock from capture for the whole foreground session so the
///   window never samples itself and display affinity is not toggled per frame.
/// All pixels stay in memory.
/// </summary>
internal sealed class BackdropBlurRenderer : IDisposable
{
    public const double MinBlurDip = 1.0;
    public const double MaxBlurDip = 20.0;
    public const double MinBlurPercent = 20.0;
    public const double MaxBlurPercent = 100.0;
    public const double DefaultBlurPercent = 100.0;
    public const double PercentPerDip = 5.0;

    /// <summary>Convert the user-facing percentage (20–100%) to Gaussian blur sigma in DIP.</summary>
    public static double BlurDipFromPercent(double percent)
    {
        if (!double.IsFinite(percent)) percent = DefaultBlurPercent;
        return Math.Clamp(percent, MinBlurPercent, MaxBlurPercent) / PercentPerDip;
    }
    // The backdrop is intentionally low-frequency after blurring. Rendering at
    // 60% of DIP resolution keeps the animated blur smooth while allowing a
    // higher frame rate and less memory bandwidth than a physical-pixel texture.
    private const double TextureScale = 0.6;

    private const uint SrcCopy = 0x00CC0020;
    private const uint CaptureBlt = 0x40000000;
    private const uint DibRgbColors = 0;
    private const uint PwRenderFullContent = 2;
    private const int SmXVirtualScreen = 76;
    private const int SmYVirtualScreen = 77;
    private const int SmCxVirtualScreen = 78;
    private const int SmCyVirtualScreen = 79;

    private IntPtr _memoryDc;
    private IntPtr _bitmap;
    private IntPtr _originalBitmap;
    // PrintWindow renders the shell desktop from its own top-left corner and
    // ignores HDC origin offsets. Keep a full-desktop surface as the fallback
    // capture source, then copy the screen-aligned region into the target bitmap.
    private IntPtr _desktopDc;
    private IntPtr _desktopBitmap;
    private IntPtr _desktopOriginalBitmap;
    private int _desktopWidth;
    private int _desktopHeight;
    private int _captureWidth;
    private int _captureHeight;
    private byte[] _capture = Array.Empty<byte>();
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
    private DesktopThumbnailCapture? _desktopThumbnail;
    private bool _desktopThumbnailUnavailable;
    private bool _disposed;

    /// <summary>
    /// Render one frame. Returns null when the requested rectangle is outside
    /// the virtual screen (for example during the off-screen slide-in frame).
    /// </summary>
    public BlurFrame? Render(RectI screenRect, double surfaceWidthDip, double surfaceHeightDip,
        double blurDip, bool screenCapture)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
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

        int wantWidth = Math.Max(16, (int)Math.Ceiling(surfaceWidthDip * TextureScale));
        int wantHeight = Math.Max(16, (int)Math.Ceiling(surfaceHeightDip * TextureScale));
        int newOutputWidth = (wantWidth + 15) / 16 * 16;
        int newOutputHeight = wantHeight;
        int thumbnailWidth = 0;
        int thumbnailHeight = 0;
        if (!screenCapture)
        {
            // DWM scales the desktop thumbnail for us. Match the canvas aspect
            // ratio so the thumbnail is not squeezed, while retaining roughly
            // the same pixel count as the blurred output texture.
            thumbnailHeight = Math.Max(16, wantHeight);
            thumbnailWidth = Math.Max(16,
                (int)Math.Round(thumbnailHeight * (screenRect.Width / (double)screenRect.Height)));
        }
        if (!Capture(screenRect, screenCapture, thumbnailWidth, thumbnailHeight)) return null;
        int capturedWidth = _captureWidth;
        int capturedHeight = _captureHeight;
        ulong captureHash = CaptureHash(capturedWidth, capturedHeight);
        if (_hasBlurredFrame &&
            surfaceWidthDip == _lastSurfaceWidthDip &&
            surfaceHeightDip == _lastSurfaceHeightDip &&
            blurDip == _lastBlurDip &&
            captureHash == _lastCaptureHash)
        {
            // No background pixel and no blur parameter changed. The UI keeps
            // the frame already on screen; its clip still animates at full rate.
            return null;
        }

        if (newOutputWidth != _outputWidth || newOutputHeight != _outputHeight)
        {
            _outputWidth = newOutputWidth;
            _outputHeight = newOutputHeight;
            _work = new byte[_outputWidth * _outputHeight * 3];
            _scratch = new byte[_work.Length];
            _output = new byte[_outputWidth * _outputHeight * 4];
        }

        Resample(capturedWidth, capturedHeight, _outputWidth, _outputHeight);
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

        // Keep the blurred surface rectangular and opaque. The moving Dock
        // silhouette is a composition clip on the UI thread, so it follows
        // pointer/hover/animation without waiting for capture or blur.
        for (int source = 0, target = 0; source < _work.Length; source += 3, target += 4)
        {
            _output[target] = _work[source];
            _output[target + 1] = _work[source + 1];
            _output[target + 2] = _work[source + 2];
            _output[target + 3] = 255;
        }
        byte[] pixels = ArrayPool<byte>.Shared.Rent(_output.Length);
        Buffer.BlockCopy(_output, 0, pixels, 0, _output.Length);
        _hasBlurredFrame = true;
        _lastSurfaceWidthDip = surfaceWidthDip;
        _lastSurfaceHeightDip = surfaceHeightDip;
        _lastBlurDip = blurDip;
        _lastCaptureHash = captureHash;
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
        ReleaseDesktopSurface();
        if (_capture.Length > 0)
        {
            Array.Clear(_capture);
            _capture = Array.Empty<byte>();
        }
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
        _desktopThumbnail?.Dispose();
        _desktopThumbnail = null;
        Reset();
        if (_memoryDc != IntPtr.Zero)
        {
            DeleteDC(_memoryDc);
            _memoryDc = IntPtr.Zero;
        }
    }

    private void ReleaseCaptureSurface()
    {
        if (_memoryDc != IntPtr.Zero && _originalBitmap != IntPtr.Zero)
        {
            SelectObject(_memoryDc, _originalBitmap);
            _originalBitmap = IntPtr.Zero;
        }
        if (_bitmap != IntPtr.Zero)
        {
            DeleteObject(_bitmap);
            _bitmap = IntPtr.Zero;
        }
        _captureWidth = 0;
        _captureHeight = 0;
    }

    private void ReleaseDesktopSurface()
    {
        if (_desktopDc != IntPtr.Zero && _desktopOriginalBitmap != IntPtr.Zero)
        {
            SelectObject(_desktopDc, _desktopOriginalBitmap);
            _desktopOriginalBitmap = IntPtr.Zero;
        }
        if (_desktopBitmap != IntPtr.Zero)
        {
            DeleteObject(_desktopBitmap);
            _desktopBitmap = IntPtr.Zero;
        }
        if (_desktopDc != IntPtr.Zero)
        {
            DeleteDC(_desktopDc);
            _desktopDc = IntPtr.Zero;
        }
        _desktopWidth = 0;
        _desktopHeight = 0;
    }

    private void EnsureDesktopSurface(IntPtr screenDc, int width, int height)
    {
        if (_desktopDc != IntPtr.Zero && _desktopWidth == width && _desktopHeight == height)
            return;
        ReleaseDesktopSurface();
        IntPtr dc = CreateCompatibleDC(screenDc);
        if (dc == IntPtr.Zero)
            throw new Win32Exception(Marshal.GetLastWin32Error(), "CreateCompatibleDC(desktop) failed");
        IntPtr bitmap = CreateCompatibleBitmap(screenDc, width, height);
        if (bitmap == IntPtr.Zero)
        {
            int error = Marshal.GetLastWin32Error();
            DeleteDC(dc);
            throw new Win32Exception(error, "CreateCompatibleBitmap(desktop) failed");
        }
        _desktopDc = dc;
        _desktopBitmap = bitmap;
        _desktopOriginalBitmap = SelectObject(dc, bitmap);
        _desktopWidth = width;
        _desktopHeight = height;
    }

    private bool Capture(RectI rect, bool screenCapture, int thumbnailWidth, int thumbnailHeight)
    {
        IntPtr desktop = IntPtr.Zero;
        int desktopWidth = 0;
        int desktopHeight = 0;
        int sourceX = 0;
        int sourceY = 0;
        int width = rect.Width;
        int height = rect.Height;
        bool useThumbnail = false;
        if (!screenCapture && !_desktopThumbnailUnavailable)
        {
            try
            {
                _desktopThumbnail ??= new DesktopThumbnailCapture();
                useThumbnail = true;
            }
            catch
            {
                _desktopThumbnailUnavailable = true;
                _desktopThumbnail?.Dispose();
                _desktopThumbnail = null;
            }
        }
        if (!screenCapture && useThumbnail)
        {
            width = thumbnailWidth;
            height = thumbnailHeight;
        }
        else if (!screenCapture)
        {
            // Fallback for systems where DWM thumbnail composition is not
            // available: read the complete desktop shell, then crop the exact
            // screen rectangle. It is still layer-correct; it updates animated
            // wallpapers too, but costs a full-desktop GDI render per frame.
            desktop = GetShellWindow();
            if (desktop == IntPtr.Zero)
                throw new Win32Exception(Marshal.GetLastWin32Error(), "GetShellWindow failed");
            if (!GetWindowRect(desktop, out RawRect desktopRaw))
                throw new Win32Exception(Marshal.GetLastWin32Error(), "GetWindowRect(desktop) failed");
            desktopWidth = desktopRaw.Right - desktopRaw.Left;
            desktopHeight = desktopRaw.Bottom - desktopRaw.Top;
            if (desktopWidth <= 0 || desktopHeight <= 0)
                throw new InvalidOperationException("The desktop shell has no capturable area.");
            sourceX = rect.Left - desktopRaw.Left;
            sourceY = rect.Top - desktopRaw.Top;
            if (sourceX < 0 || sourceY < 0 || sourceX + rect.Width > desktopWidth ||
                sourceY + rect.Height > desktopHeight)
                throw new InvalidOperationException("The requested Dock area is outside the desktop shell surface.");
        }
        if (width != _captureWidth || height != _captureHeight)
        {
            ReleaseCaptureSurface();
            _captureWidth = width;
            _captureHeight = height;
            _capture = new byte[width * height * 4];
        }

        IntPtr screenDc = GetDC(IntPtr.Zero);
        if (screenDc == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error(), "GetDC(screen) failed");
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
            }

            if (screenCapture)
            {
                // Foreground: the Dock keeps WDA_EXCLUDEFROMCAPTURE for the
                // whole session. Toggling it around each BitBlt made DWM
                // re-evaluate the top-level window 30 times a second and stall
                // composition. Only this foreground path may include windows
                // that sit above the Dock's desktop layer.
                bool copied = BitBlt(_memoryDc, 0, 0, width, height, screenDc, rect.Left, rect.Top,
                    SrcCopy | CaptureBlt);
                int error = copied ? 0 : Marshal.GetLastWin32Error();
                if (!copied) throw new Win32Exception(error, "BitBlt(screen) failed");
            }
            else if (useThumbnail)
            {
                // Desktop layer: read the live DWM thumbnail from the tiny
                // off-screen helper. DWM supplies only the desktop shell
                // (animated wallpaper and icons), already cropped and scaled.
                IntPtr helper = _desktopThumbnail!.Configure(rect, width, height);
                if (!PrintWindow(helper, _memoryDc, PwRenderFullContent))
                    throw new Win32Exception(Marshal.GetLastWin32Error(), "PrintWindow(desktop thumbnail) failed");
            }
            else
            {
                EnsureDesktopSurface(screenDc, desktopWidth, desktopHeight);
                bool printed = PrintWindow(desktop, _desktopDc, PwRenderFullContent);
                if (!printed)
                    throw new Win32Exception(Marshal.GetLastWin32Error(), "PrintWindow(desktop) failed");
                if (!BitBlt(_memoryDc, 0, 0, width, height, _desktopDc, sourceX, sourceY, SrcCopy))
                    throw new Win32Exception(Marshal.GetLastWin32Error(), "BitBlt(desktop slice) failed");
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
            _ = ReleaseDC(IntPtr.Zero, screenDc);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RawRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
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

    internal static int BoxRadius(double sigma)
    {
        if (sigma < 0.35) return 0;
        // Three box passes have variance r(r+1), a close Gaussian approximation.
        double r = Math.Sqrt(sigma * sigma + 0.25) - 0.5;
        return Math.Max(1, (int)Math.Round(r));
    }

    internal static void BoxBlurHorizontal(byte[] source, byte[] destination, int width, int height, int radius)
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

    internal static void BoxBlurVertical(byte[] source, byte[] destination, int width, int height, int radius)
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

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);

    [DllImport("user32.dll")]
    private static extern IntPtr GetShellWindow();

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PrintWindow(IntPtr hwnd, IntPtr hdc, uint flags);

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

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr hwnd, out RawRect rect);
}
