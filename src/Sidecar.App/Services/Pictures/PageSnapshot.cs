using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using Avalonia.Controls;
using Avalonia.Platform;

namespace Sidecar.App.Services.Pictures;

/// <summary>A picture of a web page as it's shown. Avalonia's web view has no way to ask for one, so this asks WebView2 itself.</summary>
public static class PageSnapshot
{
    private const int Png = 0, CapturePreviewSlot = 30;
    private static readonly Guid CoreWebView2 = new("76eceacb-0462-4d94-ac83-423a6793775e");

    [ComImport, Guid("697e05e9-3d8f-45fa-96f4-8ffe1ededaf5"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDone
    {
        [PreserveSig] int Invoke(int result);
    }

    private sealed class Done(TaskCompletionSource<bool> finished) : IDone
    {
        public int Invoke(int result)
        {
            finished.TrySetResult(result >= 0);
            return 0;
        }
    }

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int CapturePreview(nint self, int format, [MarshalAs(UnmanagedType.Interface)] IStream to, [MarshalAs(UnmanagedType.Interface)] IDone done);

    [DllImport("ole32.dll")]
    private static extern int CreateStreamOnHGlobal(nint memory, bool release, out IStream stream);

    /// <summary>A PNG, or null when there's none to be had, such as on another system.</summary>
    public static async Task<byte[]?> TakeSnapshot(NativeWebView view)
    {
        if (!OperatingSystem.IsWindows()) return null;
        if (view.TryGetPlatformHandle() is not IWindowsWebView2PlatformHandle { CoreWebView2: not 0 } handle) return null;
        if (Marshal.QueryInterface(handle.CoreWebView2, CoreWebView2, out var core) < 0) return null;
        try
        {
            if (CreateStreamOnHGlobal(0, true, out var stream) < 0) return null;
            var finished = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            // The method sits at a fixed place in the object's table of methods.
            var methods = Marshal.ReadIntPtr(core);
            var capture = Marshal.GetDelegateForFunctionPointer<CapturePreview>(Marshal.ReadIntPtr(methods, CapturePreviewSlot * nint.Size));
            if (capture(core, Png, stream, new Done(finished)) < 0) return null;
            if (!await finished.Task.WaitAsync(TimeSpan.FromSeconds(10))) return null;
            stream.Stat(out var about, 1);
            var data = new byte[about.cbSize];
            stream.Seek(0, 0, 0);
            stream.Read(data, data.Length, 0);
            return data;
        }
        catch (Exception e) when (e is COMException or TimeoutException) { return null; }   // hidden or closing
        finally { Marshal.Release(core); }
    }
}
