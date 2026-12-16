using System.Globalization;

namespace AnWa.NetBoxPorter.Core.Api;

/// <summary>A NetBox version (major.minor.patch); suffixes such as <c>-Docker-3.4</c> are ignored.</summary>
public readonly record struct NetBoxVersion(int Major, int Minor, int Patch) : IComparable<NetBoxVersion>
{
    /// <summary>Oldest NetBox version NetBoxPorter supports as source or target.</summary>
    public static NetBoxVersion MinimumSupported { get; } = new(4, 5, 0);

    /// <summary>Parses the leading numeric part of a version text such as <c>4.7.6</c> or <c>v4.5.1-Docker-3.4.1</c>.</summary>
    public static bool TryParse(string? text, out NetBoxVersion version)
    {
        version = default;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        string value = text.Trim().TrimStart('v', 'V');
        int end = 0;
        while (end < value.Length && (char.IsAsciiDigit(value[end]) || value[end] == '.'))
        {
            end++;
        }

        string[] parts = value[..end].Split('.', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2)
        {
            return false;
        }

        int[] numbers = new int[3];
        for (int i = 0; i < Math.Min(parts.Length, 3); i++)
        {
            if (!int.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out numbers[i]))
            {
                return false;
            }
        }

        version = new NetBoxVersion(numbers[0], numbers[1], numbers[2]);
        return true;
    }

    public bool IsSupported => CompareTo(MinimumSupported) >= 0;

    public int CompareTo(NetBoxVersion other) =>
        Major != other.Major ? Major.CompareTo(other.Major)
        : Minor != other.Minor ? Minor.CompareTo(other.Minor)
        : Patch.CompareTo(other.Patch);

    public static bool operator <(NetBoxVersion left, NetBoxVersion right) => left.CompareTo(right) < 0;

    public static bool operator >(NetBoxVersion left, NetBoxVersion right) => left.CompareTo(right) > 0;

    public static bool operator <=(NetBoxVersion left, NetBoxVersion right) => left.CompareTo(right) <= 0;

    public static bool operator >=(NetBoxVersion left, NetBoxVersion right) => left.CompareTo(right) >= 0;

    public override string ToString() => $"{Major}.{Minor}.{Patch}";
}
