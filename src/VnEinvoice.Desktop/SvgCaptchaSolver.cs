using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace VnEinvoice.Desktop;

/// <summary>
/// Reads the hoadondientu SVG CAPTCHA exactly, without OCR. Each character is one filled path whose
/// command sequence (M/L/Q/Z letters) is fixed per glyph; only coordinates move. Noise paths have fill="none".
/// Returns null when any glyph is unknown (font or generator changed), so callers fall back to OCR or manual input.
/// </summary>
public static class SvgCaptchaSolver
{
    // SHA-256 (first 8 bytes, hex) of a glyph's command letters → character. Built from 100 portal samples, 12/2026.
    private static readonly Dictionary<string, char> Glyphs = new(StringComparer.Ordinal)
    {
        ["EC14083F83F583BE"] = '2',
        ["4F306DD3FDD851D9"] = '3',
        ["74D684273D272E15"] = '4',
        ["0E0A76111C99D1D8"] = '5',
        ["FA80057A623F5219"] = '6',
        ["C99ED5E112AE7277"] = '7',
        ["75E7F23D8F0A5A7F"] = '8',
        ["2313913C46C3CD8D"] = '9',
        ["30916DD828676BA3"] = 'A',
        ["39CAAFDBC59865B0"] = 'B',
        ["7C99D4A1C394385C"] = 'C',
        ["20A7225212B7062E"] = 'D',
        ["5C782E4349AA94AD"] = 'E',
        ["32D539F2776CF78E"] = 'F',
        ["701EA7B38B0ECA08"] = 'G',
        ["6F666B7336F02726"] = 'H',
        ["A1499014710EDA9B"] = 'J',
        ["E41B9A1300D7C9E5"] = 'K',
        ["F91E5CA857927F2A"] = 'M',
        ["6DB1038FA027F89F"] = 'N',
        ["D6492BF540026046"] = 'P',
        ["842F574B0EE706D2"] = 'Q',
        ["3570F45F9FE097F9"] = 'R',
        ["0B4D11DB58AC0482"] = 'S',
        ["105213CAC992D100"] = 'T',
        ["B9DC9BD20445B466"] = 'V',
        ["EAEB913BE41EA1EF"] = 'W',
        ["9E43188F42FD82EC"] = 'X',
        ["2DC4154E02D2ED2C"] = 'Y',
        ["EC24E827A5898693"] = 'Z',
    };

    public static string? Solve(string svg)
    {
        try
        {
            using var input = new StringReader(svg);
            using var reader = XmlReader.Create(input, new() { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 250_000 });
            var root = XDocument.Load(reader).Root;
            if (root?.Name.LocalName != "svg") return null;
            var glyphs = new List<(double X, char Char)>();
            foreach (var path in root.Elements().Where(e => e.Name.LocalName == "path"))
            {
                var fill = (string?)path.Attribute("fill");
                if (fill is null or "none") continue; // noise curves
                var d = (string?)path.Attribute("d");
                if (string.IsNullOrEmpty(d) || d[0] != 'M') return null;
                var letters = string.Concat(d.Where(char.IsAsciiLetter));
                var hash = Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(letters)), 0, 8);
                if (!Glyphs.TryGetValue(hash, out var c)) return null;
                var end = d.IndexOf(' ');
                if (end < 2 || !double.TryParse(d.AsSpan(1, end - 1), NumberStyles.Float, CultureInfo.InvariantCulture, out var x)) return null;
                glyphs.Add((x, c));
            }
            if (glyphs.Count is < 4 or > 8) return null;
            return string.Concat(glyphs.OrderBy(g => g.X).Select(g => g.Char));
        }
        catch (XmlException) { return null; }
    }
}
