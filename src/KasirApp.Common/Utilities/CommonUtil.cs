using System;
using System.Security.Cryptography;
using System.Text;

namespace KasirApp.Common.Utilities
{
    public static class CryptoUtil
    {
        private const int SaltSize = 16; // 128 bit salt
        private const int KeySize = 32;  // 256 bit subkey
        private const int Iterations = 100_000;
        private static readonly HashAlgorithmName Algorithm = HashAlgorithmName.SHA256;
        private const string Prefix = "PBKDF2$";

        public static string HashPassword(string password)
        {
            if (string.IsNullOrEmpty(password)) return string.Empty;

            byte[] salt = RandomNumberGenerator.GetBytes(SaltSize);
            byte[] hash = Rfc2898DeriveBytes.Pbkdf2(
                Encoding.UTF8.GetBytes(password),
                salt,
                Iterations,
                Algorithm,
                KeySize);

            return $"{Prefix}{Iterations}${Convert.ToBase64String(salt)}${Convert.ToBase64String(hash)}";
        }

        public static bool VerifyPassword(string password, string hashedPassword)
        {
            if (string.IsNullOrEmpty(password) || string.IsNullOrEmpty(hashedPassword)) return false;

            // Format baru: Salted PBKDF2
            if (hashedPassword.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase))
            {
                var parts = hashedPassword.Split('$');
                if (parts.Length == 4 && int.TryParse(parts[1], out int iterations))
                {
                    try
                    {
                        byte[] salt = Convert.FromBase64String(parts[2]);
                        byte[] expectedHash = Convert.FromBase64String(parts[3]);

                        byte[] actualHash = Rfc2898DeriveBytes.Pbkdf2(
                            Encoding.UTF8.GetBytes(password),
                            salt,
                            iterations,
                            Algorithm,
                            expectedHash.Length);

                        return CryptographicOperations.FixedTimeEquals(actualHash, expectedHash);
                    }
                    catch
                    {
                        return false;
                    }
                }
            }

            // Fallback backward-compatibility: Legacy SHA-256 (unsalted)
            return VerifyLegacySha256(password, hashedPassword);
        }

        public static bool NeedsRehash(string hashedPassword)
        {
            if (string.IsNullOrEmpty(hashedPassword)) return true;
            return !hashedPassword.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase);
        }

        private static bool VerifyLegacySha256(string password, string hashedPassword)
        {
            using var sha256 = SHA256.Create();
            var bytes = sha256.ComputeHash(Encoding.UTF8.GetBytes(password));
            var builder = new StringBuilder();
            foreach (var b in bytes)
            {
                builder.Append(b.ToString("x2"));
            }
            var legacyHash = builder.ToString();
            return string.Equals(legacyHash, hashedPassword, StringComparison.OrdinalIgnoreCase);
        }
    }

    public static class FormatUtil
    {
        public static string ToRupiah(decimal amount)
        {
            return string.Format(new System.Globalization.CultureInfo("id-ID"), "Rp {0:N0}", amount);
        }

        public static string ToDisplayDate(DateTime dateTime)
        {
            return dateTime.ToString("dd/MM/yyyy HH:mm");
        }
    }
}
