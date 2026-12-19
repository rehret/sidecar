using System.Runtime.InteropServices;
using Avalonia.Controls;
using Avalonia.Platform;
using Avalonia.Threading;

namespace Sidecar.App.Services;

/// <summary>Adds an item to a web page's own right-click menu. Avalonia's web view has no way to, so this asks WebView2 itself.</summary>
public static class PageMenu
{
    // Places in WebView2's interfaces, which never change once published. From WebView2.h.
    private const int Environment = 67, MenuRequested = 100, CreateItem = 19, Items = 3, Target = 4, IsEditable = 4, InsertItem = 6, ItemChosen = 14;
    private static readonly Guid CoreWebView2 = new("0be78e56-c193-4051-b943-23b460c08bdb"), Environment9 = new("f06f41bf-4b5a-49d8-b9f6-fa16cd29f274");

    [ComImport, Guid("04d3fe1d-ab87-42fb-a898-da241d35b63c"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMenuRequested
    {
        [PreserveSig] int Invoke(nint view, nint menu);
    }

    [ComImport, Guid("49e1d0bc-fe9e-4481-b7c2-32324aa21998"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IItemChosen
    {
        [PreserveSig] int Invoke(nint item, nint nothing);
    }

    private sealed class Requested(Action<nint> open) : IMenuRequested
    {
        public int Invoke(nint view, nint menu)
        {
            try { open(menu); }
            catch (Exception e) when (e is COMException or InvalidCastException) { }   // the menu shows without the item
            return 0;
        }
    }

    private sealed class Chosen(Action chosen) : IItemChosen
    {
        public int Invoke(nint item, nint nothing)
        {
            Dispatcher.UIThread.Post(chosen);
            return 0;
        }
    }

    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int Get(nint self, out nint value);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int GetFlag(nint self, out int value);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int OnMenu(nint self, [MarshalAs(UnmanagedType.Interface)] IMenuRequested handler, out long token);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int OnChosen(nint self, [MarshalAs(UnmanagedType.Interface)] IItemChosen handler, out long token);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int Create(nint self, [MarshalAs(UnmanagedType.LPWStr)] string label, nint icon, int kind, out nint item);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int Insert(nint self, uint at, nint item);

    private static T Method<T>(nint self, int slot) => Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(self), slot * nint.Size));

    private static nint Read(nint self, int slot)
    {
        Marshal.ThrowExceptionForHR(Method<Get>(self, slot)(self, out var value));
        return value;
    }

    /// <summary>Adds an item to the menu of everything that can be typed in. False when that can't be done, such as on another system.</summary>
    public static bool AddToTextBoxes(NativeWebView view, string text, Action chosen)
    {
        if (!OperatingSystem.IsWindows() || view.TryGetPlatformHandle() is not IWindowsWebView2PlatformHandle { CoreWebView2: not 0 } handle) return false;
        if (Marshal.QueryInterface(handle.CoreWebView2, CoreWebView2, out var core) < 0) return false;   // an older WebView2
        try { return Method<OnMenu>(core, MenuRequested)(core, new Requested(menu => Add(handle.CoreWebView2, menu, text, chosen)), out _) >= 0; }
        finally { Marshal.Release(core); }
    }

    private static void Add(nint view, nint menu, string text, Action chosen)
    {
        var held = new List<nint>();
        nint Held(nint value) { held.Add(value); return value; }
        try
        {
            var target = Held(Read(menu, Target));
            Marshal.ThrowExceptionForHR(Method<GetFlag>(target, IsEditable)(target, out var editable));
            if (editable == 0) return;
            Marshal.ThrowExceptionForHR(Marshal.QueryInterface(view, CoreWebView2, out var core));
            Held(core);
            var plain = Held(Read(core, Environment));
            Marshal.ThrowExceptionForHR(Marshal.QueryInterface(plain, Environment9, out var environment));
            Held(environment);
            Marshal.ThrowExceptionForHR(Method<Create>(environment, CreateItem)(environment, text, 0, 0, out var item));
            Held(item);
            Marshal.ThrowExceptionForHR(Method<OnChosen>(item, ItemChosen)(item, new Chosen(chosen), out _));
            var items = Held(Read(menu, Items));
            Marshal.ThrowExceptionForHR(Method<Insert>(items, InsertItem)(items, 0, item));
        }
        finally { foreach (var one in held) Marshal.Release(one); }
    }
}
