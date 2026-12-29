using System;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading.Tasks;
using Windows.Foundation;
using Windows.Security.Credentials.UI;

namespace AwayGuard
{
    internal static class Hello
    {
        // Windows 11 desktop entry point. The SDK's UWP RequestVerificationAsync
        // has no owner HWND and must not be used by this WinForms application.
        [ComImport, Guid("39E050C3-4E74-441A-8DC0-B81104DF949C")]
        [InterfaceType(ComInterfaceType.InterfaceIsIInspectable)]
        private interface IUserConsentVerifierInterop
        {
            [PreserveSig]
            int RequestVerificationForWindowAsync(IntPtr owner, IntPtr message,
                                                   ref Guid iid, out IntPtr operation);
        }

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr window, IntPtr processId);
        [DllImport("kernel32.dll")]
        private static extern uint GetCurrentThreadId();

        internal static Task<string> AvailabilityAsync()
        {
            return Finish(UserConsentVerifier.CheckAvailabilityAsync());
        }

        // Invoke only after an explicit owner action, on the shield's UI thread.
        internal static Task<string> VerifyAsync(IntPtr owner)
        {
            if (owner == IntPtr.Zero || GetWindowThreadProcessId(owner, IntPtr.Zero) != GetCurrentThreadId())
                throw new ArgumentException("请从当前遮罩窗口发起身份验证。", "owner");

            var verifier = (IUserConsentVerifierInterop)
                WindowsRuntimeMarshal.GetActivationFactory(typeof(UserConsentVerifier));
            Guid iid = typeof(IAsyncOperation<UserConsentVerificationResult>).GUID;
            IntPtr operation = IntPtr.Zero;
            IntPtr message = WindowsRuntimeMarshal.StringToHString("请验证身份以结束离席保护。");
            try
            {
                int hr = verifier.RequestVerificationForWindowAsync(owner, message, ref iid, out operation);
                Marshal.ThrowExceptionForHR(hr);
                if (operation == IntPtr.Zero)
                    throw new InvalidOperationException("Windows 未返回身份验证请求。");
                var request = (IAsyncOperation<UserConsentVerificationResult>)
                    Marshal.GetObjectForIUnknown(operation);
                return Finish(request);
            }
            finally
            {
                if (operation != IntPtr.Zero) Marshal.Release(operation);
                WindowsRuntimeMarshal.FreeHString(message);
            }
        }

        private static Task<string> Finish<T>(IAsyncOperation<T> operation)
        {
            var result = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            operation.Completed = delegate(IAsyncOperation<T> current, AsyncStatus status)
            {
                try
                {
                    // Verified is the zero-valued enum, so never synthesize a default value.
                    if (status == AsyncStatus.Completed) result.TrySetResult(current.GetResults().ToString());
                    else if (status == AsyncStatus.Canceled) result.TrySetResult("Canceled");
                    else result.TrySetException(current.ErrorCode ??
                        new InvalidOperationException("Windows 未能完成身份验证。"));
                }
                catch (Exception ex) { result.TrySetException(ex); }
            };
            return result.Task;
        }
    }
}
