namespace InsiderHorizonDynamic.Models;

public readonly record struct Rgb24(byte R, byte G, byte B)
{
    public static Rgb24 FromHex(string hex)
    {
        ReadOnlySpan<char> s = hex.AsSpan().TrimStart('#');
        if (s.Length != 6)
            throw new FormatException($"Expected 6-digit RGB hex color, got '{hex}'.");
        byte r = byte.Parse(s[..2], System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture);
        byte g = byte.Parse(s.Slice(2, 2), System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture);
        byte b = byte.Parse(s.Slice(4, 2), System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture);
        return new Rgb24(r, g, b);
    }

    public string ToHex() => $"#{R:X2}{G:X2}{B:X2}";
}

/// <summary>
/// Sparse star pixel storing excess sky luminance only where stars exist (vs a dense float[W*H*3] buffer).
/// </summary>
public readonly record struct StarPixel(ushort X, ushort Y, byte R, byte G, byte B);

/// <summary>
/// Tightly packed 24-bit BGR pixel buffer compatible directly with WPF/WIC BitmapSource.
/// </summary>
public sealed class RenderedFrame
{
    public int Width { get; }
    public int Height { get; }
    public int Stride { get; }
    public int ByteCount { get; }
    public byte[] Bgr24 { get; }

    public RenderedFrame(int width, int height, byte[] bgr24)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        ArgumentNullException.ThrowIfNull(bgr24);

        int expected = checked(width * height * 3);
        if (bgr24.Length < expected)
            throw new ArgumentException($"Expected at least {expected} BGR24 bytes for {width}x{height}, got {bgr24.Length}.", nameof(bgr24));

        Width = width;
        Height = height;
        Stride = width * 3;
        ByteCount = expected;
        Bgr24 = bgr24;
    }
}
