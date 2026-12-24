using System.Security.Cryptography;

namespace Privon.Detection.Restoration;

/// <summary>The six letters every token of one session carries (docs/restoration.md §3). No vowels and no Y, so no words are formed.</summary>
public static class SessionLetters
{
    public const int Length = 6;
    private const string Alphabet = "BCDFGHJKLMNPQRSTVWXZ";

    public static string Next() => string.Create(Length, 0, static (span, _) =>
    {
        for (int i = 0; i < span.Length; i++) span[i] = Alphabet[RandomNumberGenerator.GetInt32(Alphabet.Length)];
    });

    public static bool IsValid(ReadOnlySpan<char> letters)
    {
        if (letters.Length != Length) return false;
        foreach (var letter in letters)
        {
            if (!Alphabet.Contains(letter)) return false;
        }

        return true;
    }
}
