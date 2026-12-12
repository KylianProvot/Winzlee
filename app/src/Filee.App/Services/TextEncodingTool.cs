using System.Net;
using System.Text;
using System.Text.Json;

namespace Filee.App.Services;

internal enum TextFormat
{
    Text, Binary, Octal, Decimal, Hex, Base32, Base64, Base64Url, Url, Html, Json
}

internal static class TextEncodingTool
{
    private static readonly UTF8Encoding Utf8 = new(false, true);

    public static string ConvertText(string value, TextFormat source, TextFormat target) =>
        Encode(Decode(value, source), target);

    private static string Decode(string value, TextFormat format) => format switch
    {
        TextFormat.Text => value,
        TextFormat.Binary => Utf8.GetString(ParseBytes(value, 2)),
        TextFormat.Octal => Utf8.GetString(ParseBytes(value, 8)),
        TextFormat.Decimal => Utf8.GetString(ParseBytes(value, 10)),
        TextFormat.Hex => Utf8.GetString(Convert.FromHexString(string.Concat(value.Where(c => !char.IsWhiteSpace(c))))),
        TextFormat.Base32 => Utf8.GetString(DecodeBase32(value)),
        TextFormat.Base64 => Utf8.GetString(Convert.FromBase64String(value)),
        TextFormat.Base64Url => Utf8.GetString(Convert.FromBase64String(PadBase64(value.Replace('-', '+').Replace('_', '/')))),
        TextFormat.Url => Uri.UnescapeDataString(value),
        TextFormat.Html => WebUtility.HtmlDecode(value),
        TextFormat.Json => JsonSerializer.Deserialize<string>(value) ?? throw new FormatException(),
        _ => throw new ArgumentOutOfRangeException(nameof(format))
    };

    private static string Encode(string value, TextFormat format) => format switch
    {
        TextFormat.Text => value,
        TextFormat.Binary => FormatBytes(value, 2, 8),
        TextFormat.Octal => FormatBytes(value, 8, 3),
        TextFormat.Decimal => FormatBytes(value, 10, 1),
        TextFormat.Hex => Convert.ToHexString(Utf8.GetBytes(value)),
        TextFormat.Base32 => EncodeBase32(Utf8.GetBytes(value)),
        TextFormat.Base64 => Convert.ToBase64String(Utf8.GetBytes(value)),
        TextFormat.Base64Url => Convert.ToBase64String(Utf8.GetBytes(value)).TrimEnd('=').Replace('+', '-').Replace('/', '_'),
        TextFormat.Url => Uri.EscapeDataString(value),
        TextFormat.Html => WebUtility.HtmlEncode(value),
        TextFormat.Json => JsonSerializer.Serialize(value),
        _ => throw new ArgumentOutOfRangeException(nameof(format))
    };

    private static byte[] ParseBytes(string value, int radix)
    {
        var tokens = value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        return tokens.Select(token => Convert.ToByte(token, radix)).ToArray();
    }

    private static string FormatBytes(string value, int radix, int width) =>
        string.Join(" ", Utf8.GetBytes(value).Select(b => Convert.ToString(b, radix).PadLeft(width, '0')));

    private static string PadBase64(string value)
    {
        var compact = string.Concat(value.Where(c => !char.IsWhiteSpace(c)));
        return compact.PadRight((compact.Length + 3) / 4 * 4, '=');
    }

    private const string Base32Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";

    private static string EncodeBase32(byte[] bytes)
    {
        var text = new StringBuilder();
        var bits = 0;
        var buffer = 0;
        foreach (var value in bytes)
        {
            buffer = (buffer << 8) | value;
            bits += 8;
            while (bits >= 5)
            {
                bits -= 5;
                text.Append(Base32Alphabet[(buffer >> bits) & 31]);
            }
        }
        if (bits > 0)
            text.Append(Base32Alphabet[(buffer << (5 - bits)) & 31]);
        while (text.Length % 8 != 0)
            text.Append('=');
        return text.ToString();
    }

    private static byte[] DecodeBase32(string value)
    {
        var encoded = string.Concat(value.Where(c => !char.IsWhiteSpace(c))).ToUpperInvariant();
        var data = encoded.TrimEnd('=');
        if (data.Length % 8 is 1 or 3 or 6 ||
            (encoded.Length != data.Length && encoded.Length != (data.Length + 7) / 8 * 8))
            throw new FormatException();

        var bytes = new List<byte>();
        var bits = 0;
        var buffer = 0;
        foreach (var character in data)
        {
            var digit = Base32Alphabet.IndexOf(character);
            if (digit < 0)
                throw new FormatException();
            buffer = (buffer << 5) | digit;
            bits += 5;
            if (bits >= 8)
            {
                bits -= 8;
                bytes.Add((byte)(buffer >> bits));
            }
        }
        if ((buffer & ((1 << bits) - 1)) != 0)
            throw new FormatException();
        return bytes.ToArray();
    }
}
