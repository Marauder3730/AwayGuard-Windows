using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Windows.Devices.Enumeration;
using Windows.Foundation;
using Windows.Graphics.Imaging;
using Windows.Media.Capture;
using Windows.Media.Capture.Frames;
using Windows.Media.MediaProperties;
using Windows.Storage.Streams;

namespace AwayGuard
{
    internal static class Camera
    {
        // Invoke from a UI thread only after opt-in and a visible notice.
        internal static async Task<byte[]> CaptureAsync()
        {
            using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5)))
                return await CaptureAsync(timeout.Token);
        }

        internal static async Task<byte[]> CaptureAsync(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            var groups = await MediaFrameSourceGroup.FindAllAsync().AsTask(token);
            var sources = (from sourceGroup in groups
                          from info in sourceGroup.SourceInfos
                          where info.SourceKind == MediaFrameSourceKind.Color &&
                              (info.MediaStreamType == MediaStreamType.VideoPreview ||
                               info.MediaStreamType == MediaStreamType.VideoRecord)
                          let location = info.DeviceInformation == null ? null : info.DeviceInformation.EnclosureLocation
                          orderby (location != null && location.Panel == Panel.Front) descending,
                                  (info.MediaStreamType == MediaStreamType.VideoPreview) descending
                          select new { Group = sourceGroup, Source = info,
                              Front = location != null && location.Panel == Panel.Front,
                              Key = info.DeviceInformation == null || String.IsNullOrEmpty(info.DeviceInformation.Id)
                                  ? info.Id : info.DeviceInformation.Id })
                          .GroupBy(c=>c.Key,StringComparer.OrdinalIgnoreCase)
                          .Select(group=>group.First()).ToArray();
            int selected = CameraPolicy.Choose(sources.Select(c=>c.Front).ToArray());
            if (selected < 0)
                throw new InvalidOperationException("找不到可共享的彩色摄像头。");
            var choice = sources[selected];

            token.ThrowIfCancellationRequested();
            using (var capture = new MediaCapture())
            {
                await capture.InitializeAsync(new MediaCaptureInitializationSettings {
                    SourceGroup = choice.Group,
                    StreamingCaptureMode = StreamingCaptureMode.Video,
                    SharingMode = MediaCaptureSharingMode.SharedReadOnly,
                    MemoryPreference = MediaCaptureMemoryPreference.Cpu
                }).AsTask(token);
                token.ThrowIfCancellationRequested();
                var source = capture.FrameSources[choice.Source.Id];
                using (var reader = await capture.CreateFrameReaderAsync(source, MediaEncodingSubtypes.Argb32).AsTask(token))
                {
                    token.ThrowIfCancellationRequested();
                    var status = await reader.StartAsync().AsTask(token);
                    if (status != MediaFrameReaderStartStatus.Success)
                        throw new InvalidOperationException("摄像头无法提供共享画面 (" + status + ")。");
                    using (var bitmap = await NextFrameAsync(reader, token))
                    {
                        token.ThrowIfCancellationRequested();
                        await reader.StopAsync().AsTask(token);
                        return await EncodeAsync(bitmap, token);
                    }
                }
            }
        }

        private static async Task<SoftwareBitmap> NextFrameAsync(MediaFrameReader reader, CancellationToken token)
        {
            var ready = new TaskCompletionSource<SoftwareBitmap>(TaskCreationOptions.RunContinuationsAsynchronously);
            TypedEventHandler<MediaFrameReader, MediaFrameArrivedEventArgs> onFrame = delegate(MediaFrameReader sender, MediaFrameArrivedEventArgs args)
            {
                if (ready.Task.IsCompleted || token.IsCancellationRequested) return;
                try
                {
                    using (var frame = sender.TryAcquireLatestFrame())
                    {
                        if (frame == null || frame.VideoMediaFrame == null) return;
                        var image = frame.VideoMediaFrame.SoftwareBitmap;
                        if (image != null && !ready.TrySetResult(image)) image.Dispose();
                    }
                }
                catch (Exception error) { ready.TrySetException(error); }
            };
            using (token.Register(() => ready.TrySetCanceled()))
            {
                reader.FrameArrived += onFrame;
                try { return await ready.Task; }
                finally { reader.FrameArrived -= onFrame; }
            }
        }

        // The system C# compiler uses separate .winmd files instead of the SDK's
        // Windows.winmd. Bridge only the two WinRT operation types used here.
        private static async Task<T> AsTask<T>(this IAsyncOperation<T> operation, CancellationToken token)
        {
            var result = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
            operation.Completed = (op, status) => Complete(result, status, op.GetResults);
            using (token.Register(() => Cancel(operation)))
                return await result.Task;
        }

        private static async Task AsTask(this IAsyncAction operation, CancellationToken token)
        {
            var result = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            operation.Completed = (op, status) => Complete(result, status, () => { op.GetResults(); return true; });
            using (token.Register(() => Cancel(operation)))
                await result.Task;
        }

        private static void Complete<T>(TaskCompletionSource<T> result, AsyncStatus status, Func<T> getResults)
        {
            if (status == AsyncStatus.Canceled) { result.TrySetCanceled(); return; }
            try { result.TrySetResult(getResults()); }
            catch (Exception error) { result.TrySetException(error); }
        }

        private static void Cancel(IAsyncInfo operation)
        {
            try { operation.Cancel(); }
            catch (Exception) { /* Already closed or disconnected. */ }
        }

        private static async Task<byte[]> EncodeAsync(SoftwareBitmap bitmap, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            using (var stream = new InMemoryRandomAccessStream())
            {
                var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.JpegEncoderId, stream).AsTask(token);
                token.ThrowIfCancellationRequested();
                encoder.SetSoftwareBitmap(bitmap);
                await encoder.FlushAsync().AsTask(token);
                token.ThrowIfCancellationRequested();
                if (stream.Size == 0 || stream.Size > 16 * 1024 * 1024)
                    throw new InvalidOperationException("摄像头返回的图片大小异常。");
                uint length = (uint)stream.Size;
                using (var data = new DataReader(stream.GetInputStreamAt(0)))
                {
                    if (await data.LoadAsync(length).AsTask(token) != length)
                        throw new InvalidOperationException("未能读取完整照片。");
                    token.ThrowIfCancellationRequested();
                    var result = new byte[length];
                    data.ReadBytes(result);
                    return result;
                }
            }
        }
    }
}
