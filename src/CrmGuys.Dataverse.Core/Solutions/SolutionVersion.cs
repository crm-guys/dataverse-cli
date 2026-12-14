using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CrmGuys.Dataverse.Core.Solutions;

/// <summary>
/// A solution version: major, minor, build and revision, each a non-negative number. Serialises to
/// JSON as its string form, such as <c>1.2.0.3</c>.
/// </summary>
/// <param name="Major">The major number.</param>
/// <param name="Minor">The minor number.</param>
/// <param name="Build">The build number.</param>
/// <param name="Revision">The revision number.</param>
[JsonConverter(typeof(SolutionVersionJsonConverter))]
public readonly record struct SolutionVersion(int Major, int Minor, int Build, int Revision)
{
    /// <summary>Parses a version of two to four dot-separated numbers; missing parts are zero.</summary>
    /// <param name="value">The version, such as <c>1.2</c> or <c>1.2.0.3</c>.</param>
    /// <returns>The version.</returns>
    /// <exception cref="InputException"><paramref name="value"/> is not a valid version.</exception>
    public static SolutionVersion Parse(string? value) =>
        TryParse(value, out var version)
            ? version
            : throw new InputException($"'{value}' is not a valid solution version: use two to four numbers separated by dots, such as 1.0.0.0.");

    /// <summary>Parses a version without throwing on invalid input.</summary>
    /// <param name="value">The version, such as <c>1.2</c> or <c>1.2.0.3</c>.</param>
    /// <param name="version">The parsed version, or the default when parsing fails.</param>
    /// <returns><see langword="true"/> when <paramref name="value"/> is a valid version.</returns>
    public static bool TryParse([NotNullWhen(true)] string? value, out SolutionVersion version)
    {
        version = default;
        var parts = value?.Split('.') ?? [];
        if (parts.Length is < 2 or > 4)
        {
            return false;
        }

        var numbers = new int[4];
        for (var i = 0; i < parts.Length; i++)
        {
            if (parts[i].Length == 0
                || !parts[i].All(char.IsAsciiDigit)
                || !int.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out numbers[i]))
            {
                return false;
            }
        }

        version = new SolutionVersion(numbers[0], numbers[1], numbers[2], numbers[3]);
        return true;
    }

    /// <summary>Increments one part and resets the parts after it to zero.</summary>
    /// <param name="part">The part to increment.</param>
    /// <returns>The incremented version.</returns>
    /// <exception cref="InputException">The part is already at its maximum.</exception>
    public SolutionVersion Increment(SolutionVersionPart part)
    {
        var value = part switch
        {
            SolutionVersionPart.Major => Major,
            SolutionVersionPart.Minor => Minor,
            SolutionVersionPart.Build => Build,
            SolutionVersionPart.Revision => Revision,
            _ => throw new ArgumentOutOfRangeException(nameof(part), part, null),
        };
        if (value == int.MaxValue)
        {
            throw new InputException($"The {part.ToString().ToLowerInvariant()} part of {this} cannot be incremented further.");
        }

        return part switch
        {
            SolutionVersionPart.Major => new(Major + 1, 0, 0, 0),
            SolutionVersionPart.Minor => new(Major, Minor + 1, 0, 0),
            SolutionVersionPart.Build => new(Major, Minor, Build + 1, 0),
            _ => this with { Revision = Revision + 1 },
        };
    }

    /// <summary>Returns the version with all four parts.</summary>
    /// <returns>The version, such as <c>1.2.0.3</c>.</returns>
    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{Major}.{Minor}.{Build}.{Revision}");

    private sealed class SolutionVersionJsonConverter : JsonConverter<SolutionVersion>
    {
        public override SolutionVersion Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            TryParse(reader.GetString(), out var version) ? version : throw new JsonException("Expected a solution version.");

        public override void Write(Utf8JsonWriter writer, SolutionVersion value, JsonSerializerOptions options) =>
            writer.WriteStringValue(value.ToString());
    }
}

/// <summary>A part of a <see cref="SolutionVersion"/>.</summary>
public enum SolutionVersionPart
{
    /// <summary>The major number.</summary>
    Major,

    /// <summary>The minor number.</summary>
    Minor,

    /// <summary>The build number.</summary>
    Build,

    /// <summary>The revision number.</summary>
    Revision,
}
