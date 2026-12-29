using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;

namespace AwayGuard
{
    internal sealed class Entry
    {
        public DateTimeOffset Time { get; private set; }
        public string Kind { get; private set; }
        public string Detail { get; private set; }

        internal Entry(DateTimeOffset time, string kind, string detail)
        {
            Time = time;
            Kind = kind;
            Detail = detail;
        }
    }

    // Each event is separately protected. A partial final write cannot hide earlier events.
    internal sealed class Archive
    {
        private const string Stamp = "yyyyMMdd-HHmmss-fff";
        private const string Log = ".aglog", Photo = ".agphoto";
        private const int MaxPhoto = 24 * 1024 * 1024;
        private const DataProtectionScope Scope = DataProtectionScope.CurrentUser;
        private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
        private static readonly object Sync = new object();
        private readonly string root;

        internal Archive(string root)
        {
            if (String.IsNullOrWhiteSpace(root))
                throw new ArgumentException("请指定独立的本地档案目录。", "root");
            this.root = Path.GetFullPath(root);
            if (this.root.StartsWith(@"\\", StringComparison.Ordinal) ||
                this.root == Path.GetPathRoot(this.root))
                throw new ArgumentException("档案需要独立的本地子目录。", "root");
            // Apply a private ACL only when creating the directory. Never rewrite an existing ACL.
            var acl = new DirectorySecurity();
            acl.SetAccessRuleProtection(true, false);
            using (var me = WindowsIdentity.GetCurrent())
                acl.AddAccessRule(new FileSystemAccessRule(me.User, FileSystemRights.FullControl,
                    InheritanceFlags.ObjectInherit | InheritanceFlags.ContainerInherit,
                    PropagationFlags.None, AccessControlType.Allow));
            Directory.CreateDirectory(this.root, acl);
            CheckRoot();
        }

        private static bool Valid(string session)
        {
            DateTime time;
            return session != null && session.Length == Stamp.Length &&
                DateTime.TryParseExact(session, Stamp, Invariant, DateTimeStyles.None, out time) &&
                time.ToString(Stamp, Invariant) == session;
        }

        private void CheckRoot()
        {
            if ((File.GetAttributes(root) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("档案目录不能是链接。");
        }

        private string FileFor(string session, string suffix)
        {
            if (!Valid(session)) throw new ArgumentException("无效的守护时间。", "session");
            CheckRoot();
            string path = Path.Combine(root, session + suffix);
            try
            {
                if ((File.GetAttributes(path) & (FileAttributes.ReparsePoint | FileAttributes.Directory)) != 0)
                    throw new IOException("档案路径指向链接或目录。");
            }
            catch (FileNotFoundException) { }
            return path;
        }

        private static byte[] Context(string session, string suffix)
        {
            return Encoding.ASCII.GetBytes("AwayGuard/v1/" + session + suffix);
        }

        internal void Add(string session, string kind, string detail)
        {
            lock (Sync)
            {
                string path = FileFor(session, Log);
                byte[] encrypted;
                using (var data = new MemoryStream())
                using (var writer = new BinaryWriter(data))
                {
                    writer.Write(DateTimeOffset.Now.ToString("o", Invariant));
                    writer.Write(kind ?? "");
                    writer.Write(detail ?? "");
                    writer.Flush();
                    encrypted = ProtectedData.Protect(data.ToArray(), Context(session, Log), Scope);
                }
                // Separate new entries even after the previous line was truncated.
                using (var file = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read))
                {
                    byte[] line = Encoding.ASCII.GetBytes((file.Length == 0 ? "" : "\n") +
                                                         Convert.ToBase64String(encrypted));
                    file.Write(line, 0, line.Length);
                    file.Flush(true);
                }
            }
        }

        private static Entry Decode(string session, string line)
        {
            byte[] data = ProtectedData.Unprotect(Convert.FromBase64String(line), Context(session, Log), Scope);
            using (var reader = new BinaryReader(new MemoryStream(data)))
                return new Entry(DateTimeOffset.ParseExact(reader.ReadString(), "o", Invariant),
                                 reader.ReadString(), reader.ReadString());
        }

        internal List<Entry> Read(string session)
        {
            lock (Sync)
            {
                string path = FileFor(session, Log);
                var entries = new List<Entry>();
                if (!File.Exists(path)) return entries;
                int damaged = 0;
                foreach (string line in File.ReadLines(path, Encoding.ASCII))
                {
                    try { entries.Add(Decode(session, line)); }
                    catch (FormatException) { damaged++; }
                    catch (CryptographicException) { damaged++; }
                    catch (EndOfStreamException) { damaged++; }
                    catch (ArgumentException) { damaged++; }
                }
                if (damaged > 0 || entries.Count == 0)
                    entries.Add(new Entry(DateTimeOffset.Now, "档案异常",
                        "有 " + Math.Max(1, damaged) + " 条记录损坏或无法解密。此时间为读取时间。"));
                return entries.OrderBy(e => e.Time).ToList();
            }
        }

        internal void SavePhoto(string session, byte[] jpeg)
        {
            if (jpeg == null || jpeg.Length == 0 || jpeg.Length > MaxPhoto)
                throw new ArgumentException("照片为空或超过 24 MB。", "jpeg");
            lock (Sync)
            {
                string path = FileFor(session, Photo);
                byte[] encrypted = ProtectedData.Protect(jpeg, Context(session, Photo), Scope);
                string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    {
                        file.Write(encrypted, 0, encrypted.Length);
                        file.Flush(true);
                    }
                    if (File.Exists(path)) File.Replace(temp, path, null);
                    else File.Move(temp, path);
                }
                finally { if (File.Exists(temp)) File.Delete(temp); }
            }
        }

        internal bool HasPhoto(string session)
        {
            lock (Sync) return File.Exists(FileFor(session, Photo));
        }

        internal byte[] ReadPhoto(string session)
        {
            lock (Sync)
            {
                string path = FileFor(session, Photo);
                if (!File.Exists(path)) return null;
                if (new FileInfo(path).Length > MaxPhoto + 65536)
                    throw new InvalidDataException("照片档案大小异常。");
                try
                {
                    return ProtectedData.Unprotect(File.ReadAllBytes(path), Context(session, Photo), Scope);
                }
                catch (CryptographicException ex)
                {
                    throw new InvalidDataException("照片损坏或当前 Windows 账户无法解密。", ex);
                }
            }
        }

        internal List<string> Sessions()
        {
            lock (Sync)
            {
                CheckRoot();
                return Directory.EnumerateFiles(root)
                    .Where(p => Path.GetExtension(p) == Log || Path.GetExtension(p) == Photo)
                    .Select(p => Path.GetFileNameWithoutExtension(p))
                    .Where(Valid).Distinct().OrderByDescending(s => s, StringComparer.Ordinal).ToList();
            }
        }

        internal void Delete(string session)
        {
            lock (Sync)
            {
                File.Delete(FileFor(session, Photo));
                File.Delete(FileFor(session, Log));
            }
        }

        internal void Prune(int days)
        {
            if (days < 1) throw new ArgumentOutOfRangeException("days");
            lock (Sync)
            {
                DateTime today = DateTime.Today;
                foreach (string session in Sessions())
                    if ((today - DateTime.ParseExact(session, Stamp, Invariant).Date).Days >= days)
                        Delete(session);
            }
        }
    }
}
