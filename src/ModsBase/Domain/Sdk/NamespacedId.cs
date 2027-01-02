using System;
using System.Runtime.InteropServices;

namespace DojinshiShop.ModsBase.Domain.Sdk;

[StructLayout(LayoutKind.Auto)]
public readonly struct NamespacedId : IEquatable<NamespacedId>, IComparable<NamespacedId>
{
    private const int MaxSegmentLength = 96;

    public NamespacedId(string modId, string key)
    {
        if (!IsValidModId(modId))
        {
            throw new ArgumentException($"Invalid mod identifier '{modId}'.", nameof(modId));
        }

        if (!IsValidKey(key))
        {
            throw new ArgumentException($"Invalid key segment '{key}'.", nameof(key));
        }

        ModId = modId;
        Key = key;
    }

    public string ModId { get; }

    public string Key { get; }

    public bool IsDefault => string.IsNullOrEmpty(ModId) || string.IsNullOrEmpty(Key);

    public static bool TryParse(string? text, out NamespacedId id)
    {
        id = default;
        if (string.IsNullOrEmpty(text))
        {
            return false;
        }

        int colon = text.IndexOf(':');
        if (colon <= 0 || colon >= text.Length - 1 || text.IndexOf(':', colon + 1) >= 0)
        {
            return false;
        }

        string modId = text.Substring(0, colon);
        string key = text.Substring(colon + 1);
        if (!IsValidModId(modId) || !IsValidKey(key))
        {
            return false;
        }

        id = new NamespacedId(modId, key);
        return true;
    }

    public static bool IsValidModId(string? modId)
    {
        if (string.IsNullOrEmpty(modId) || modId.Length > MaxSegmentLength)
        {
            return false;
        }

        char first = modId[0];
        if (!IsAsciiLowerLetter(first))
        {
            return false;
        }

        bool previousSeparator = false;
        for (int i = 1; i < modId.Length; i++)
        {
            char c = modId[i];
            if (c is '.' or '-')
            {
                if (previousSeparator || i == modId.Length - 1)
                {
                    return false;
                }

                previousSeparator = true;
            }
            else if (IsAsciiLowerLetterOrDigit(c))
            {
                previousSeparator = false;
            }
            else
            {
                return false;
            }
        }

        return true;
    }

    public static bool IsValidKey(string? key)
    {
        if (string.IsNullOrEmpty(key) || key.Length > MaxSegmentLength)
        {
            return false;
        }

        if (!IsAsciiLowerLetterOrDigit(key[0]))
        {
            return false;
        }

        bool previousSeparator = false;
        for (int i = 1; i < key.Length; i++)
        {
            char c = key[i];
            if (c is '.' or '_' or '-')
            {
                if (previousSeparator || i == key.Length - 1)
                {
                    return false;
                }

                previousSeparator = true;
            }
            else if (IsAsciiLowerLetterOrDigit(c))
            {
                previousSeparator = false;
            }
            else
            {
                return false;
            }
        }

        return true;
    }

    public bool Equals(NamespacedId other) =>
        string.Equals(ModId, other.ModId, StringComparison.Ordinal)
        && string.Equals(Key, other.Key, StringComparison.Ordinal);

    public override bool Equals(object? obj) => obj is NamespacedId other && Equals(other);

    public override int GetHashCode() =>
        HashCode.Combine(
            ModId is null ? 0 : StringComparer.Ordinal.GetHashCode(ModId),
            Key is null ? 0 : StringComparer.Ordinal.GetHashCode(Key)
        );

    public int CompareTo(NamespacedId other)
    {
        int modOrder = StringComparer.Ordinal.Compare(ModId, other.ModId);
        return modOrder != 0 ? modOrder : StringComparer.Ordinal.Compare(Key, other.Key);
    }

    public override string ToString() => IsDefault ? string.Empty : $"{ModId}:{Key}";

    public static bool operator ==(NamespacedId left, NamespacedId right) => left.Equals(right);

    public static bool operator !=(NamespacedId left, NamespacedId right) => !left.Equals(right);

    public static bool operator <(NamespacedId left, NamespacedId right) =>
        left.CompareTo(right) < 0;

    public static bool operator <=(NamespacedId left, NamespacedId right) =>
        left.CompareTo(right) <= 0;

    public static bool operator >(NamespacedId left, NamespacedId right) =>
        left.CompareTo(right) > 0;

    public static bool operator >=(NamespacedId left, NamespacedId right) =>
        left.CompareTo(right) >= 0;

    private static bool IsAsciiLowerLetter(char c) => c is >= 'a' and <= 'z';

    private static bool IsAsciiLowerLetterOrDigit(char c) =>
        c is (>= 'a' and <= 'z') or (>= '0' and <= '9');
}
