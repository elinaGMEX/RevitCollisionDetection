using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace SectionCheck
{
    public static class StateStore
    {
        public static string BytesFingerprint(byte[] bytes)
        {
            using (var hash = SHA256.Create())
                return Convert.ToBase64String(hash.ComputeHash(bytes));
        }

        public static string Fingerprint(string path)
        {
            if (!File.Exists(path))
                return null;
            using (var hash = SHA256.Create())
                return Convert.ToBase64String(hash.ComputeHash(File.ReadAllBytes(path)));
        }

        public static void Write(string path, string content)
        {
            Write(path, content, null, false);
        }

        public static void Write(string path, string content, string expected, bool compare)
        {
            path = Path.GetFullPath(path);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            using (
                var guard = new FileStream(
                    path + ".lock",
                    FileMode.OpenOrCreate,
                    FileAccess.ReadWrite,
                    FileShare.None
                )
            )
            {
                if (compare && Fingerprint(path) != expected)
                    throw new IOException(
                        "Файл изменён другим окном или процессом. Повторно откройте настройки и примените изменение."
                    );
                string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    using (
                        var stream = new FileStream(
                            temp,
                            FileMode.CreateNew,
                            FileAccess.Write,
                            FileShare.None
                        )
                    )
                    {
                        var bytes = new UTF8Encoding(false).GetBytes(content);
                        stream.Write(bytes, 0, bytes.Length);
                        stream.Flush(true);
                    }
                    if (File.Exists(path))
                        File.Replace(temp, path, path + ".bak");
                    else
                        File.Move(temp, path);
                }
                finally
                {
                    if (File.Exists(temp))
                        File.Delete(temp);
                }
            }
        }

        public static void SaveSettings(string path, Settings settings)
        {
            Validation.Settings(settings);
            Write(path, Json.Write(settings), settings.LoadedFingerprint, true);
            settings.LoadedFingerprint = Fingerprint(path);
        }
    }
}
