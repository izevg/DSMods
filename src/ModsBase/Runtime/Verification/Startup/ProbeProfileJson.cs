using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace DojinshiShop.ModsBase.Runtime.Verification;

internal sealed class ProbeProfileJson(string json)
{
    private int _position;

    internal static ProbeProfile Parse(string json)
    {
        var reader = new ProbeProfileJson(json);
        var profile = reader.ReadProfile();
        reader.SkipWhitespace();
        if (reader._position != json.Length)
            throw reader.Invalid("Unexpected content after the profile");
        return profile;
    }

    private ProbeProfile ReadProfile()
    {
        var profile = new ProbeProfile();
        ReadObject(
            new Dictionary<string, Action>(StringComparer.Ordinal)
            {
                ["schema"] = () => profile.schema = ReadInteger(),
                ["profileId"] = () => profile.profileId = ReadString(),
                ["mode"] = () => profile.mode = ReadString(),
                ["suites"] = () => profile.suites = ReadArray(ReadSuite),
            }
        );
        return profile;
    }

    private ProbeProfile.Suite ReadSuite()
    {
        var suite = new ProbeProfile.Suite();
        ReadObject(
            new Dictionary<string, Action>(StringComparer.Ordinal)
            {
                ["modGuid"] = () => suite.modGuid = ReadString(),
                ["moduleIds"] = () => suite.moduleIds = ReadArray(ReadString),
                ["checkIds"] = () => suite.checkIds = ReadArray(ReadString),
                ["methodSignatures"] = () => suite.methodSignatures = ReadArray(ReadString),
                ["patchedMethods"] = () => suite.patchedMethods = ReadInteger(),
                ["ownerMethodPairs"] = () => suite.ownerMethodPairs = ReadInteger(),
                ["registrations"] = () => suite.registrations = ReadInteger(),
                ["registrationSha256"] = () => suite.registrationSha256 = ReadString(),
            }
        );
        return suite;
    }

    private void ReadObject(Dictionary<string, Action> fields)
    {
        Expect('{');
        if (!Take('}'))
        {
            do
            {
                string name = ReadString();
                if (!fields.Remove(name, out var readValue))
                    throw Invalid("Unexpected or duplicate field");
                Expect(':');
                readValue();
            } while (Take(','));
            Expect('}');
        }

        if (fields.Count != 0)
            throw Invalid("Missing required fields");
    }

    private T[] ReadArray<T>(Func<T> readItem)
    {
        Expect('[');
        if (Take(']'))
            return [];

        var items = new List<T>();
        do
        {
            items.Add(readItem());
        } while (Take(','));
        Expect(']');
        return items.ToArray();
    }

    private string ReadString()
    {
        Expect('"');
        var value = new StringBuilder();
        while (_position < json.Length)
        {
            char current = json[_position++];
            switch (current)
            {
                case '"':
                    return value.ToString();
                case '\\':
                    ReadEscape(value);
                    break;
                case < ' ':
                    throw Invalid("Unescaped control character");
                default:
                    value.Append(current);
                    break;
            }
        }

        throw Invalid("Unterminated string");
    }

    private void ReadEscape(StringBuilder value)
    {
        char escaped = ReadCharacter();
        if (escaped == 'u')
        {
            char codeUnit = ReadCodeUnit();
            value.Append(codeUnit);
            if (char.IsHighSurrogate(codeUnit))
            {
                if (ReadCharacter() != '\\' || ReadCharacter() != 'u')
                    throw Invalid("Expected a low surrogate escape");
                char low = ReadCodeUnit();
                if (!char.IsLowSurrogate(low))
                    throw Invalid("Expected a low surrogate escape");
                value.Append(low);
            }
            else if (char.IsLowSurrogate(codeUnit))
                throw Invalid("Unexpected low surrogate escape");
            return;
        }

        value.Append(
            escaped switch
            {
                '"' or '\\' or '/' => escaped,
                'b' => '\b',
                'f' => '\f',
                'n' => '\n',
                'r' => '\r',
                't' => '\t',
                _ => throw Invalid("Invalid string escape"),
            }
        );
    }

    private char ReadCodeUnit()
    {
        int value = 0;
        for (int index = 0; index < 4; index++)
        {
            char character = ReadCharacter();
            int digit = character switch
            {
                >= '0' and <= '9' => character - '0',
                >= 'A' and <= 'F' => character - 'A' + 10,
                >= 'a' and <= 'f' => character - 'a' + 10,
                _ => throw Invalid("Invalid Unicode escape"),
            };
            value = (value * 16) + digit;
        }

        return (char)value;
    }

    private int ReadInteger()
    {
        SkipWhitespace();
        int start = _position;
        if (_position < json.Length && json[_position] == '-')
            _position++;

        int digits = _position;
        while (_position < json.Length && json[_position] is >= '0' and <= '9')
            _position++;

        if (
            _position == digits
            || (_position - digits > 1 && json[digits] == '0')
            || !int.TryParse(
                json.AsSpan(start, _position - start),
                NumberStyles.AllowLeadingSign,
                CultureInfo.InvariantCulture,
                out int value
            )
        )
            throw Invalid("Expected a 32-bit JSON integer");
        return value;
    }

    private char ReadCharacter() =>
        _position < json.Length ? json[_position++] : throw Invalid("Unexpected end of profile");

    private void Expect(char token)
    {
        if (!Take(token))
            throw Invalid($"Expected '{token}'");
    }

    private bool Take(char token)
    {
        SkipWhitespace();
        if (_position >= json.Length || json[_position] != token)
            return false;

        _position++;
        return true;
    }

    private void SkipWhitespace()
    {
        while (_position < json.Length && json[_position] is ' ' or '\t' or '\r' or '\n')
            _position++;
    }

    private FormatException Invalid(string message) =>
        new($"Invalid probe profile JSON at character {_position}: {message}.");
}
