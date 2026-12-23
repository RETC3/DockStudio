using System;
using System.Linq;
using System.Security.Cryptography;

namespace DockPassword.Engine
{
    /// <summary>I tipi di carattere che una password può contenere.</summary>
    [Flags]
    public enum CharSets
    {
        None = 0,
        Upper = 1,
        Lower = 2,
        Digits = 4,
        Symbols = 8,
        All = Upper | Lower | Digits | Symbols,
    }

    /// <summary>Quanto è difficile indovinare una password, come la mostra la finestra Genera password.</summary>
    public enum Strength
    {
        Weak,
        Medium,
        Good,
        Strong,
    }

    /// <summary>Password casuali, senza i caratteri che si confondono a occhio (O e 0, l, I e 1).</summary>
    public static class PasswordGenerator
    {
        public const int MinLength = 4;
        public const int MaxLength = 64;

        private static readonly (CharSets Set, string Chars)[] Groups =
        {
            (CharSets.Upper, "ABCDEFGHJKLMNPQRSTUVWXYZ"),
            (CharSets.Lower, "abcdefghijkmnopqrstuvwxyz"),
            (CharSets.Digits, "23456789"),
            (CharSets.Symbols, "!#%+-=?@_"),
        };

        /// <summary>
        /// Almeno un carattere per ogni tipo scelto, come chiedono molti siti; il resto a caso, in ordine casuale.
        /// </summary>
        public static string Create(int length = 16, CharSets sets = CharSets.All)
        {
            var chosen = Groups.Where(g => sets.HasFlag(g.Set)).Select(g => g.Chars).ToArray();
            if (chosen.Length == 0) throw new ArgumentOutOfRangeException(nameof(sets), "Serve almeno un tipo di carattere.");
            ArgumentOutOfRangeException.ThrowIfLessThan(length, Math.Max(MinLength, chosen.Length));
            ArgumentOutOfRangeException.ThrowIfGreaterThan(length, MaxLength);
            var all = string.Concat(chosen);
            var chars = chosen.Select(Pick).Concat(Enumerable.Range(0, length - chosen.Length).Select(_ => Pick(all))).ToArray();
            RandomNumberGenerator.Shuffle(chars.AsSpan());
            return new string(chars);
        }

        /// <summary>
        /// Sicurezza di una password casuale con questa lunghezza e questi tipi: bit = lunghezza × log2(caratteri possibili).
        /// Sotto 40 Debole, sotto 60 Media, sotto 80 Buona, altrimenti Forte.
        /// </summary>
        public static Strength Rate(int length, CharSets sets)
        {
            int pool = Groups.Where(g => sets.HasFlag(g.Set)).Sum(g => g.Chars.Length);
            double bits = pool == 0 ? 0 : length * Math.Log2(pool);
            return bits < 40 ? Strength.Weak : bits < 60 ? Strength.Medium : bits < 80 ? Strength.Good : Strength.Strong;
        }

        private static char Pick(string from) => from[RandomNumberGenerator.GetInt32(from.Length)];
    }
}
