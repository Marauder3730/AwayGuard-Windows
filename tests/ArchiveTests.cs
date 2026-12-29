using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace AwayGuard
{
    internal static class ArchiveTests
    {
        private static void Check(bool condition, string name)
        {
            if (!condition) throw new Exception("Archive test failed: " + name);
        }

        private static void Expect<T>(Action a) where T : Exception
        {
            try { a(); }
            catch (T) { return; }
            throw new Exception("Expected " + typeof(T).Name);
        }

        private static string Id(DateTime day)
        {
            return day.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture);
        }

        internal static void Run()
        {
            // Use a writable, unique directory. No elevation, installation path or real archive required.
            string root = Path.Combine(Path.GetTempPath(), "离席 测试 " + Guid.NewGuid().ToString("N"));
            var previous = Thread.CurrentThread.CurrentCulture;
            try
            {
                // A non-Gregorian default calendar exposes accidental use of the machine locale.
                Thread.CurrentThread.CurrentCulture = new CultureInfo("th-TH", false);
                Exercise(root, DateTime.Today);
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = previous;
                // Never recurse or clean a pre-existing directory. The test deletes each fixture itself.
                if (Directory.Exists(root) && !Directory.EnumerateFileSystemEntries(root).Any())
                    Directory.Delete(root);
            }
        }

        private static void Exercise(string root, DateTime today)
        {
            string current = Id(today), last = Id(today.AddDays(-6)), old = Id(today.AddDays(-7));
            var archive = new Archive(root);
            string log = Path.Combine(root, current + ".aglog");
            string photo = Path.Combine(root, current + ".agphoto");
            string neighbor = Path.Combine(root, old + ".txt");
            string invalidDate = Path.Combine(root, "20010230-000000-000.agphoto");
            string sample = "TEST_PRIVATE_123 | 制表符\t换行\r\n🙂";
            byte[] fakePhoto = Encoding.UTF8.GetBytes("synthetic-test-image-only");
            Check(Directory.GetAccessControl(root).AreAccessRulesProtected, "private new directory");
            Check(archive.Read(current).Count == 0 && archive.ReadPhoto(current) == null, "empty archive");
            Expect<ArgumentException>(() => archive.Delete("..\\escape"));
            Expect<ArgumentException>(() => archive.Add("20010230-000000-000", "x", "y"));
            Expect<ArgumentException>(() => archive.Read(current + "\u0000"));
            Expect<ArgumentException>(() => archive.SavePhoto(current, new byte[0]));
            Expect<ArgumentOutOfRangeException>(() => archive.Prune(0));

            archive.Add(current, "活动", sample);
            Check(archive.Sessions().SequenceEqual(new[] { current }) &&
                  !archive.HasPhoto(current) && archive.ReadPhoto(current) == null &&
                  !File.Exists(photo), "event-only session does not create photo");
            string renamedLog = Path.Combine(root, old + ".aglog");
            File.Move(log, renamedLog);
            Check(archive.Read(old).Single().Kind == "档案异常" && archive.Read(current).Count == 0,
                  "renaming a log cannot reassign events to another session");
            File.Move(renamedLog, log);
            archive.SavePhoto(current, fakePhoto);
            Check(archive.HasPhoto(current), "photo presence after save");
            Check(!File.ReadAllText(log).Contains("TEST_PRIVATE"), "no plaintext log");
            Check(!Encoding.UTF8.GetString(Convert.FromBase64String(File.ReadAllText(log))).Contains("TEST_PRIVATE"),
                  "log remains encrypted after base64");
            Check(!Encoding.UTF8.GetString(File.ReadAllBytes(photo)).Contains("synthetic-test"), "photo encrypted");
            // Re-open the same archive after a change of regional settings.
            Thread.CurrentThread.CurrentCulture = CultureInfo.InvariantCulture;
            archive = new Archive(root);
            Entry first = archive.Read(current).Single();
            Check(first.Detail == sample && first.Kind == "活动", "cross-culture unicode and whitespace round trip");
            Check(archive.ReadPhoto(current).SequenceEqual(fakePhoto), "photo round trip");
            archive.SavePhoto(current, new byte[] { 9, 8, 7 });
            Check(archive.ReadPhoto(current).SequenceEqual(new byte[] { 9, 8, 7 }), "photo replaced");
            Check(Directory.GetFiles(root).Length == 2, "no temporary files remain");

            var values = Enumerable.Range(0, 12).Select(i => i.ToString(CultureInfo.InvariantCulture)).ToArray();
            Parallel.ForEach(values, value => archive.Add(current, "事件", value));
            var saved = archive.Read(current).Where(e => e.Kind == "事件").Select(e => e.Detail);
            Check(saved.OrderBy(s => s, StringComparer.Ordinal).SequenceEqual(
                values.OrderBy(s => s, StringComparer.Ordinal)), "parallel writes kept each event exactly once");
            File.AppendAllText(log, "\nnot-valid-base64", Encoding.ASCII);
            archive.Add(current, "继续", "ok");
            var rows = archive.Read(current);
            Check(rows.Count == 15 && rows.Count(e => e.Kind == "继续") == 1 &&
                  rows.Count(e => e.Kind == "档案异常") == 1, "corrupt row isolated");
            Check(rows.SequenceEqual(rows.OrderBy(e => e.Time)), "ascending time");
            File.Copy(photo, Path.Combine(root, old + ".agphoto"));
            Expect<InvalidDataException>(() => archive.ReadPhoto(old));
            File.WriteAllBytes(photo, new byte[] { 1, 2, 3 });
            Expect<InvalidDataException>(() => archive.ReadPhoto(current));

            File.WriteAllText(neighbor, "keep");
            File.WriteAllText(invalidDate, "keep");
            archive.Add(last, "边界", "保留");
            Check(archive.Sessions().SequenceEqual(new[] { current, last, old }), "session order and filtering");
            archive.Prune(7);
            // If midnight passed, the sixth day may now be outside the retention window.
            Check(!archive.Sessions().Contains(old) && archive.Sessions().Contains(current), "calendar retention");
            if (DateTime.Today == today)
                Check(archive.Read(last).Single().Detail == "保留" && !archive.HasPhoto(last),
                      "oldest retained event-only session remains readable");
            Check(File.Exists(neighbor) && File.Exists(invalidDate), "unrelated files untouched");
            archive.Delete(current);
            archive.Delete(current);
            Check(!archive.HasPhoto(current) && archive.ReadPhoto(current) == null, "photo removed with session");
            archive.Delete(last);
            Check(archive.Sessions().Count == 0 && Directory.GetFiles(root).Length == 2, "exact deletion");
            File.Delete(neighbor);
            File.Delete(invalidDate);
        }

#if ARCHIVE_TEST
        public static void Main()
        {
            Run();
            Console.WriteLine("PASS: Unicode path, locale, private ACL, DPAPI, no-photo session, rename, concurrent writes, corruption, deletion and retention");
        }
#endif
    }
}
