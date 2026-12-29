using System;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using System.Reflection;
using System.Drawing;
using System.IO;
using Windows.Graphics.Imaging;
using Windows.Media.Capture.Frames;
namespace AwayGuard
{
    internal class TestSynthetic
    {
        [STAThread]
        static void Main()
        {
            foreach (var type in typeof(Camera).GetNestedTypes(BindingFlags.NonPublic))
            {
                var method = type.GetMethod("MoveNext", BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance);
                if (method == null || type.IsGenericTypeDefinition) continue;
                RuntimeHelpers.PrepareMethod(method.MethodHandle);
                Console.WriteLine("JIT OK " + type.Name);
            }
            foreach (BitmapAlphaMode mode in new[] { BitmapAlphaMode.Ignore, BitmapAlphaMode.Premultiplied, BitmapAlphaMode.Straight })
            using (var bitmap = new SoftwareBitmap(BitmapPixelFormat.Bgra8, 1920, 1080, mode))
            using (var cancellation = new CancellationTokenSource(3000))
            {
                var fn = typeof(Camera).GetMethod("EncodeAsync", BindingFlags.NonPublic | BindingFlags.Static);
                var job = (Task<byte[]>)fn.Invoke(null, new object[] { bitmap, cancellation.Token });
                if (!job.Wait(5000)) throw new TimeoutException();
                byte[] encoded = job.GetAwaiter().GetResult();
                using (var stream = new MemoryStream(encoded))
                using (var image = Image.FromStream(stream))
                {
                    Console.WriteLine("Synthetic test {0} x {1}, {2} B", image.Width, image.Height, encoded.Length);
                    if (image.Width != 1920 || image.Height != 1080 || encoded[0] != 0xff || encoded[1] != 0xd8)
                        throw new Exception("Expected JPEG");
                }
                var canceledJob = (Task<byte[]>)fn.Invoke(null, new object[] { bitmap, cancellation.Token });
                cancellation.Cancel();
                try { canceledJob.GetAwaiter().GetResult(); throw new Exception("Expected cancellation"); }
                catch (OperationCanceledException) { Console.WriteLine("cancel OK"); }
                catch (Exception ex) { Console.WriteLine("Cancellation observed {0} {1:X}", ex.GetType().FullName + " " + ex.Message, ex.HResult); Environment.ExitCode = 1; }
            }
        }
    }
}
