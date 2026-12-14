namespace Iconoclast.Infrastructure.Android.Icons;

// A typed Res_value as stored in compiled XML attributes and resources.arsc entries.
internal readonly record struct ResValue(byte Type, uint Data)
{
    public const byte TypeReference = 0x01;
    public const byte TypeAttribute = 0x02;
    public const byte TypeString = 0x03;
    public const byte TypeFloat = 0x04;
    public const byte TypeDimension = 0x05;
    public const byte TypeFraction = 0x06;
    public const byte TypeIntDec = 0x10;
    public const byte TypeIntHex = 0x11;
    public const byte TypeColorArgb8 = 0x1C;
    public const byte TypeColorRgb8 = 0x1D;
    public const byte TypeColorArgb4 = 0x1E;
    public const byte TypeColorRgb4 = 0x1F;

    public bool IsReference => Type == TypeReference;
    public bool IsColor => Type is >= TypeColorArgb8 and <= TypeColorRgb4;

    // aapt stores colors already expanded to 0xAARRGGBB; the RGB variants just leave alpha unset.
    public uint Argb => Type is TypeColorRgb8 or TypeColorRgb4 ? Data | 0xFF000000 : Data;

    public float AsFloat() => Type switch
    {
        TypeFloat => BitConverter.Int32BitsToSingle((int)Data),
        TypeDimension or TypeFraction => ComplexToFloat(Data),
        TypeIntDec or TypeIntHex => (int)Data,
        _ => 0f
    };

    // Dimensions and fractions pack a 24-bit signed mantissa with a 2-bit radix (Android's
    // TypedValue.complexToFloat). Units are ignored: vector viewports and insets are unitless.
    private static float ComplexToFloat(uint complex)
    {
        var mantissa = (int)(complex & 0xFFFFFF00);
        var radix = (complex >> 4) & 0x3;
        var multiplier = radix switch
        {
            0 => 1f / (1 << 8),
            1 => 1f / (1 << 15),
            2 => 1f / (1 << 23),
            _ => 1f / (1L << 31)
        };
        return mantissa * multiplier;
    }
}
