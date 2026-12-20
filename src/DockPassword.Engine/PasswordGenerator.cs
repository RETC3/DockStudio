using System;
using System.Linq;
using System.Security.Cryptography;

namespace DockPassword.Engine
{
    /// <summary>Password casuali, senza i caratteri che si confondono a occhio (O e 0, l, I e 1).</summary>
    public static class PasswordGenerator
    {
        private static readonly string[] Groups =
        {
            "ABCDEFGHJKLMNPQRSTUVWXYZ",
            "abcdefghijkmnopqrstuvwxyz",
            "23456789",
            "!#%+-=?@_",
        };

        /// <summary>Almeno un carattere per gruppo, come chiedono molti siti; il resto a caso, in ordine casuale.</summary>
        public static string Create(int length = 16)
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(length, Groups.Length);
            var all = string.Concat(Groups);
            var chars = Groups.Select(Pick).Concat(Enumerable.Range(0, length - Groups.Length).Select(_ => Pick(all))).ToArray();
            RandomNumberGenerator.Shuffle(chars.AsSpan());
            return new string(chars);
        }

        private static char Pick(string from) => from[RandomNumberGenerator.GetInt32(from.Length)];
    }
}
