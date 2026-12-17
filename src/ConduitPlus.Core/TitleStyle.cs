namespace ConduitPlus.Core;

public enum TitleAlignment { Left, Centre, Right }
public enum TitleWeight { Regular, Semibold, Bold }

public sealed record TitleStyle
{
    public TitleTextStyle Title { get; init; } = new();
    public TitleTextStyle Subtitle { get; init; } = new();
    public TitleTextStyle Description { get; init; } = new();
    public double? SubtitleGap { get; init; }
    public double? DescriptionGap { get; init; }
    public double? Padding { get; init; }
    public string? Fill { get; init; }
    public TitleAlignment? Alignment { get; init; }

    public void Validate()
    {
        ArgumentNullException.ThrowIfNull(Title);
        ArgumentNullException.ThrowIfNull(Subtitle);
        ArgumentNullException.ThrowIfNull(Description);
        Title.Validate();
        Subtitle.Validate();
        Description.Validate();
        ValidateNumber(SubtitleGap, nameof(SubtitleGap), 0, 512);
        ValidateNumber(DescriptionGap, nameof(DescriptionGap), 0, 512);
        ValidateNumber(Padding, nameof(Padding), 0, 200);
        ValidateColour(Fill, nameof(Fill), allowAlpha: true);
        if (Alignment is { } alignment && !Enum.IsDefined(alignment))
            throw new ArgumentException("Invalid title alignment.");
    }

    internal static void ValidateNumber(double? value, string name, double minimum, double maximum)
    {
        if (value is { } number && (!double.IsFinite(number) || number < minimum || number > maximum))
            throw new ArgumentException(FormattableString.Invariant($"{name} must be between {minimum} and {maximum} px."), name);
    }

    internal static void ValidateColour(string? value, string name, bool allowAlpha = false)
    {
        if (value is null) return;
        if ((value.Length != 7 && !(allowAlpha && value.Length == 9)) ||
            value[0] != '#' || !value.Skip(1).All(Uri.IsHexDigit))
            throw new ArgumentException(allowAlpha ? "Use #RRGGBB or #RRGGBBAA." : "Use #RRGGBB.", name);
    }
}

public sealed record TitleTextStyle
{
    public string? Font { get; init; }
    public string? Colour { get; init; }
    public TitleWeight? Weight { get; init; }
    public bool? Italic { get; init; }
    public double? Size { get; init; }
    public double? LineHeight { get; init; }
    public double? Tracking { get; init; }

    public void Validate()
    {
        if (Font is not null && (string.IsNullOrWhiteSpace(Font) || Font.Any(char.IsControl)))
            throw new ArgumentException("A font family must have a printable name.", nameof(Font));
        if (Weight is { } weight && !Enum.IsDefined(weight))
            throw new ArgumentException("Invalid title font weight.", nameof(Weight));
        TitleStyle.ValidateColour(Colour, nameof(Colour));
        TitleStyle.ValidateNumber(Size, nameof(Size), 1, 256);
        TitleStyle.ValidateNumber(LineHeight, nameof(LineHeight), 1, 512);
        TitleStyle.ValidateNumber(Tracking, nameof(Tracking), -32, 32);
    }
}
