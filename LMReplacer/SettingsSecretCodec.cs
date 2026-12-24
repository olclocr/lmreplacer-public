using System;
using System.Security.Cryptography;
using System.Text;

namespace LMReplacer
{
    internal static class SettingsSecretCodec
    {
        private static readonly byte[] s_entropy = Encoding.Unicode.GetBytes("ReplacerLM_Salt_Value");

        public static string ProtectSecret(string secret, bool keepPlaceholder = false)
        {
            if (string.IsNullOrEmpty(secret)) return secret;
            if (keepPlaceholder && secret == "YOUR_API_KEY_HERE") return secret;

            byte[] data = Encoding.Unicode.GetBytes(secret);
            byte[] encryptedData = ProtectedData.Protect(data, s_entropy, DataProtectionScope.CurrentUser);
            return Convert.ToBase64String(encryptedData);
        }

        public static string UnprotectSecret(
            string secret,
            bool allowPlaintextFallback = false,
            bool keepPlaceholder = false,
            bool throwOnFailure = false)
        {
            if (string.IsNullOrEmpty(secret)) return secret;
            if (keepPlaceholder && secret == "YOUR_API_KEY_HERE") return secret;

            try
            {
                byte[] encryptedData = Convert.FromBase64String(secret);
                byte[] decryptedData = ProtectedData.Unprotect(encryptedData, s_entropy, DataProtectionScope.CurrentUser);
                return Encoding.Unicode.GetString(decryptedData);
            }
            catch (FormatException ex)
            {
                if (throwOnFailure)
                {
                    throw new CryptographicException("Stored secret could not be decoded.", ex);
                }
                return allowPlaintextFallback ? secret : "";
            }
            catch (CryptographicException ex)
            {
                if (throwOnFailure)
                {
                    throw new CryptographicException("Stored secret could not be decrypted.", ex);
                }
                return allowPlaintextFallback ? secret : "";
            }
        }
    }
}
