using System;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace WpfGram.Helpers
{
    /// <summary>
    /// TDLib database encryption key. Generated once (32 random bytes) and stored in
    /// key.bin protected with DPAPI for the current Windows user.
    /// </summary>
    public sealed class DatabaseKey
    {
        private const int KeySize = 32;
        private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("WpfGram.DatabaseKey.v1");

        public byte[] Value { get; }

        /// <summary>True when the key was generated on this start (no usable key.bin existed).</summary>
        public bool IsNew { get; }

        private DatabaseKey(byte[] value, bool isNew)
        {
            Value = value;
            IsNew = isNew;
        }

        public static DatabaseKey LoadOrCreate(string keyFile)
        {
            if (File.Exists(keyFile))
            {
                try
                {
                    byte[] key = ProtectedData.Unprotect(File.ReadAllBytes(keyFile), Entropy, DataProtectionScope.CurrentUser);
                    if (key.Length == KeySize)
                        return new DatabaseKey(key, isNew: false);

                    Debug.WriteLine($"[DatabaseKey] {keyFile} has an unexpected length ({key.Length}); generating a new key.");
                }
                catch (CryptographicException ex)
                {
                    // Corrupted, or protected by another Windows user: the old database cannot be opened anyway.
                    Debug.WriteLine($"[DatabaseKey] Could not decrypt {keyFile}; generating a new key. {ex}");
                }
            }

            byte[] newKey = RandomNumberGenerator.GetBytes(KeySize);
            Directory.CreateDirectory(Path.GetDirectoryName(keyFile)!);
            File.WriteAllBytes(keyFile, ProtectedData.Protect(newKey, Entropy, DataProtectionScope.CurrentUser));
            return new DatabaseKey(newKey, isNew: true);
        }
    }
}
