using System.Globalization;

namespace FourNect.Core.Protocols;

/// <summary>
/// Parses and renders custom HEX byte templates with dynamic variables:
/// {R}, {G}, {B}, {BRI} (0..255), {BRI100} (0..100), {MODE}, {SPEED}, {XOR}, {SUM}.
/// </summary>
public static class HexTemplateEngine
{
    public static bool TryRender(
        string? template,
        byte r,
        byte g,
        byte b,
        byte brightness255,
        out byte[] bytes,
        out string error,
        byte mode = 0,
        byte speed = 80)
    {
        bytes = Array.Empty<byte>();
        error = string.Empty;

        if (string.IsNullOrWhiteSpace(template))
            return true;

        string[] tokens = template.Split(
            new[] { ' ', '\t', '\r', '\n', ',', ';', '-' },
            StringSplitOptions.RemoveEmptyEntries);

        var list = new List<byte>(tokens.Length);
        byte bri100 = (byte)Math.Clamp((int)Math.Round(brightness255 / 2.55), 0, 100);

        foreach (string rawToken in tokens)
        {
            string token = rawToken.Trim().ToUpperInvariant();
            if (token.StartsWith("0X", StringComparison.Ordinal))
                token = token[2..];

            switch (token)
            {
                case "{R}":
                    list.Add(r);
                    break;
                case "{G}":
                    list.Add(g);
                    break;
                case "{B}":
                    list.Add(b);
                    break;
                case "{BRI}":
                    list.Add(brightness255);
                    break;
                case "{BRI100}":
                    list.Add(bri100);
                    break;
                case "{MODE}":
                    list.Add(mode);
                    break;
                case "{SPEED}":
                    list.Add(speed);
                    break;
                case "{XOR}":
                    {
                        byte xor = 0;
                        foreach (byte v in list) xor ^= v;
                        list.Add(xor);
                        break;
                    }
                case "{SUM}":
                    {
                        int sum = 0;
                        foreach (byte v in list) sum += v;
                        list.Add((byte)(sum & 0xFF));
                        break;
                    }
                default:
                    if (token.Length is 1 or 2 &&
                        byte.TryParse(token, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte parsed))
                    {
                        list.Add(parsed);
                    }
                    else
                    {
                        error = $"Неизвестный токен «{rawToken}». Используйте HEX-байты (00..FF) или {{R}}, {{G}}, {{B}}, {{BRI}}, {{BRI100}}, {{MODE}}, {{SPEED}}, {{XOR}}, {{SUM}}.";
                        return false;
                    }
                    break;
            }
        }

        bytes = list.ToArray();
        return true;
    }

    public static byte[] RenderOrEmpty(
        string? template,
        byte r = 0,
        byte g = 0,
        byte b = 0,
        byte brightness255 = 255,
        byte mode = 0,
        byte speed = 80)
        => TryRender(template, r, g, b, brightness255, out var bytes, out _, mode, speed)
            ? bytes
            : Array.Empty<byte>();

    public static string FormatHex(ReadOnlySpan<byte> bytes)
        => bytes.IsEmpty ? string.Empty : BitConverter.ToString(bytes.ToArray()).Replace('-', ' ');
}
