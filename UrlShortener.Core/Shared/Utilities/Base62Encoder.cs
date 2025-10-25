using System.Text;

namespace UrlShortener.Core.Shared.Utilities;

public static class Base62Encoder
{
    private const string Alphabet = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz";

    public static string Encode(long value)
    {
        if (value < 0) throw new ArgumentOutOfRangeException(nameof(value));
        if (value == 0) return "0";

        var sb = new StringBuilder();
        while (value > 0)
        {
            var rem = (int)(value % 62);
            sb.Insert(0, Alphabet[rem]);
            value /= 62;
        }
        return sb.ToString();
    }

    public static bool IsValid(string s) => s.All(c => Alphabet.Contains(c));
}
