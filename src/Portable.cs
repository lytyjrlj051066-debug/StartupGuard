using System;
using System.IO;
using System.Security.Principal;

namespace StartupGuard {
    // A portable copy must never silently fall back to another profile or a different disk.
    internal static class Portable {
        public const string Version = "1.1.2";
        public const string Help = "无法使用程序旁的 Data 文件夹。请将整个压缩包解压到自己可写的本地文件夹，检查磁盘空间以及 Data 是否被同名文件、链接或只读设置占用。原有数据请先备份。";

        public static string Resolve(string executableFolder) {
            if (String.IsNullOrWhiteSpace(executableFolder) || !Path.IsPathRooted(executableFolder))
                throw new ArgumentException("程序目录必须为绝对路径。");
            return Path.GetFullPath(Path.Combine(executableFolder, "Data"));
        }

        public static string Instance(string home) {
            using (var user = WindowsIdentity.GetCurrent()) {
                string token = Util.Hash(user.User.Value + "|" + Path.GetFullPath(home).ToUpperInvariant());
                return @"Local\StartupGuard.Portable." + token.Replace("/", "_").Replace("+", "-");
            }
        }

        public static void Prepare(string path) {
            Directory.CreateDirectory(path);
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("不使用链接目录。");
            foreach (string name in new[] {
                Archive.FileFor(path), Archive.FileFor(path) + "-journal",
                Archive.FileFor(path) + "-wal", Archive.FileFor(path) + "-shm",
                new UsageFile(path).PathName, new UsageFile(path).PathName + ".tmp",
                Path.Combine(path, "运行状态.txt"), Path.Combine(path, "notifications.txt")
            }) {
                try {
                    var attributes = File.GetAttributes(name);
                    if ((attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint | FileAttributes.ReadOnly)) != 0)
                        throw new UnauthorizedAccessException();
                } catch (FileNotFoundException) { }
            }
            string probe = Path.Combine(path, Path.GetRandomFileName());
            using (var stream = new FileStream(probe, FileMode.CreateNew, FileAccess.Write,
                    FileShare.None, 1, FileOptions.DeleteOnClose)) {
                stream.WriteByte(0);
                stream.Flush(true);
            }
        }
    }
}
