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

    /// <summary>The method at a place in a COM object's table of methods.</summary>
    private static T FindMethod<T>(nint self, int slot)
    {
        var methods = Marshal.ReadIntPtr(self);
        return Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(methods, slot * nint.Size));
    }

    /// <summary>Calls a getter that gives back another COM object.</summary>
    private static nint ReadObject(nint self, int slot)
    {
        Marshal.ThrowExceptionForHR(FindMethod<Get>(self, slot)(self, out var value));
        return value;
    }

    /// <summary>Adds an item to the menu of everything that can be typed in. False when that can't be done, such as on another system.</summary>
    public static bool AddToTextBoxes(NativeWebView view, string text, Action chosen)
    {
        if (!OperatingSystem.IsWindows()) return false;
        if (view.TryGetPlatformHandle() is not IWindowsWebView2PlatformHandle { CoreWebView2: not 0 } handle) return false;
        if (Marshal.QueryInterface(handle.CoreWebView2, CoreWebView2, out var core) < 0) return false;   // an older WebView2
        try
        {
            var onMenu = FindMethod<OnMenu>(core, MenuRequested);
            return onMenu(core, new Requested(menu => AddItem(handle.CoreWebView2, menu, text, chosen)), out _) >= 0;
        }
        finally { Marshal.Release(core); }
    }

    /// <summary>Puts the item first in a menu that's opening, when it opens on something that can be typed in.</summary>
    private static void AddItem(nint view, nint menu, string text, Action chosen)
    {
        // Every COM object this gets is released at the end.
        var held = new List<nint>();
        nint Hold(nint value)
        {
            held.Add(value);
            return value;
        }
        try
        {
            var target = Hold(ReadObject(menu, Target));
            Marshal.ThrowExceptionForHR(FindMethod<GetFlag>(target, IsEditable)(target, out var editable));
            if (editable == 0) return;
            Marshal.ThrowExceptionForHR(Marshal.QueryInterface(view, CoreWebView2, out var core));
            Hold(core);
            var plain = Hold(ReadObject(core, Environment));
            Marshal.ThrowExceptionForHR(Marshal.QueryInterface(plain, Environment9, out var environment));
            Hold(environment);
            Marshal.ThrowExceptionForHR(FindMethod<Create>(environment, CreateItem)(environment, text, 0, 0, out var item));
            Hold(item);
            Marshal.ThrowExceptionForHR(FindMethod<OnChosen>(item, ItemChosen)(item, new Chosen(chosen), out _));
            var items = Hold(ReadObject(menu, Items));
            Marshal.ThrowExceptionForHR(FindMethod<Insert>(items, InsertItem)(items, 0, item));
        }
        finally { foreach (var one in held) Marshal.Release(one); }
    }
}
