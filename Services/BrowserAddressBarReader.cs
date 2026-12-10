using System.Runtime.InteropServices;

namespace FocusGuard.Services;

/// <summary>
/// Trim-safe, ReadyToRun-safe, non-blocking UI Automation helper that extracts the active browser
/// URL on a dedicated MTA background thread with a strict timeout.
/// </summary>
internal static class BrowserAddressBarReader
{
    private static readonly object JobLock = new();
    private static readonly AutoResetEvent WorkSignal = new(false);
    private static Thread? _workerThread;
    private static PendingRequest? _pending;
    private static volatile bool _workerFaulted;
    private static volatile bool _stopping;

    static BrowserAddressBarReader()
    {
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            _stopping = true;
            WorkSignal.Set();
        };
    }

    private sealed class PendingRequest
    {
        public nint Hwnd { get; init; }
        public ManualResetEventSlim Done { get; } = new(false);
        public string? Result { get; set; }
    }

    /// <summary>
    /// Attempts to read the active address bar or document URL for <paramref name="hwnd"/> within
    /// <paramref name="timeoutMs"/>. Returns null on timeout, non-browser/hung windows, or error.
    /// </summary>
    public static string? TryReadAddressBarText(nint hwnd, int timeoutMs = 220)
    {
        if (hwnd == 0 || _workerFaulted) return null;

        PendingRequest request;
        lock (JobLock)
        {
            if (_pending is not null && !_pending.Done.IsSet)
                return null;

            EnsureWorkerStartedLocked();
            request = new PendingRequest { Hwnd = hwnd };
            _pending = request;
            WorkSignal.Set();
        }

        return request.Done.Wait(timeoutMs) ? request.Result : null;
    }

    private static void EnsureWorkerStartedLocked()
    {
        if (_workerThread is { IsAlive: true })
            return;

        _workerThread = new Thread(WorkerLoop)
        {
            Name = "FocusGuard.BrowserUIA",
            IsBackground = true
        };
        _workerThread.SetApartmentState(ApartmentState.MTA);
        _workerThread.Start();
    }

    private static void WorkerLoop()
    {
        try
        {
            var comState = NativeUiaReader.InitializeComMta();
            nint automation = 0;
            nint walker = 0;

            try
            {
                while (!_stopping)
                {
                    WorkSignal.WaitOne();
                    if (_stopping) break;

                    PendingRequest? req;
                    lock (JobLock)
                    {
                        req = _pending;
                    }

                    if (req is null) continue;

                    req.Result = ProbeSingleRequest(ref automation, ref walker, req.Hwnd);
                    req.Done.Set();
                }
            }
            finally
            {
                NativeUiaReader.ReleasePair(ref walker, ref automation);
                if (comState >= 0)
                    NativeUiaReader.UninitializeCom();
            }
        }
        catch (Exception ex)
        {
            _workerFaulted = true;
            AppLogger.Error("BrowserAddressBarReader worker terminated safely.", ex);
            lock (JobLock)
            {
                _pending?.Done.Set();
            }
        }
    }

    private static string? ProbeSingleRequest(ref nint automation, ref nint walker, nint hwnd)
    {
        try
        {
            if (automation == 0 || walker == 0)
                NativeUiaReader.CreateAutomation(out automation, out walker);

            return automation != 0 && walker != 0
                ? NativeUiaReader.ReadAddressBarUnsafe(automation, walker, hwnd)
                : null;
        }
        catch
        {
            NativeUiaReader.ReleasePair(ref walker, ref automation);
            return null;
        }
    }

    private static unsafe class NativeUiaReader
    {
        private const uint CLSCTX_INPROC_SERVER = 0x1;
        private const uint COINIT_MULTITHREADED = 0x0;
        private const int UIA_ValuePatternId = 10002;
        private const int UIA_ComboBoxControlTypeId = 50003;
        private const int UIA_EditControlTypeId = 50004;
        private const int UIA_TabControlTypeId = 50018;
        private const int UIA_ToolBarControlTypeId = 50021;
        private const int UIA_CustomControlTypeId = 50025;
        private const int UIA_GroupControlTypeId = 50026;
        private const int UIA_DocumentControlTypeId = 50030;
        private const int UIA_WindowControlTypeId = 50032;
        private const int UIA_PaneControlTypeId = 50033;

        private static readonly Guid ClsidCuiAutomation = new("ff48dba4-60ef-4201-aa87-54103eef594e");
        private static readonly Guid IidIuiAutomation = new("30cbe57d-d9d0-452a-ab13-7ac5ac4825ee");
        private static readonly Guid IidValuePattern = new("a94cd8b1-0844-4cd6-9d2d-640537ab39e9");

        public static int InitializeComMta() => CoInitializeEx(0, COINIT_MULTITHREADED);

        public static void UninitializeCom() => CoUninitialize();

        public static void ReleasePair(ref nint walker, ref nint automation)
        {
            ComRelease(ref walker);
            ComRelease(ref automation);
        }

        public static void CreateAutomation(out nint automation, out nint walker)
        {
            automation = 0;
            walker = 0;

            var clsid = ClsidCuiAutomation;
            var iid = IidIuiAutomation;
            if (CoCreateInstance(&clsid, 0, CLSCTX_INPROC_SERVER, &iid, out automation) < 0 || automation == 0)
                return;

            // IUIAutomation::get_ControlViewWalker (vtable slot 14)
            var getWalker = (delegate* unmanaged[Stdcall]<nint, nint*, int>)GetVtblSlot(automation, 14);
            nint w = 0;
            if (getWalker(automation, &w) >= 0 && w != 0)
                walker = w;
            else
                ComRelease(ref automation);
        }

        public static string? ReadAddressBarUnsafe(nint automation, nint walker, nint hwnd)
        {
            // IUIAutomation::ElementFromHandle (vtable slot 6)
            var elementFromHandle = (delegate* unmanaged[Stdcall]<nint, nint, nint*, int>)GetVtblSlot(automation, 6);
            nint root = 0;
            if (elementFromHandle(automation, hwnd, &root) < 0 || root == 0)
                return null;

            var queue = new Queue<(nint Element, int Depth)>();
            queue.Enqueue((root, 0));

            var visited = 0;
            string? firstEditHost = null;
            string? firstDocumentHost = null;

            try
            {
                while (queue.Count > 0 && visited < 350)
                {
                    var (el, depth) = queue.Dequeue();
                    visited++;

                    try
                    {
                        // IUIAutomationElement::get_CurrentControlType (vtable slot 21)
                        var getControlType = (delegate* unmanaged[Stdcall]<nint, int*, int>)GetVtblSlot(el, 21);
                        int controlType = 0;
                        if (getControlType(el, &controlType) < 0)
                            continue;

                        if (controlType is UIA_EditControlTypeId or UIA_ComboBoxControlTypeId or UIA_DocumentControlTypeId)
                        {
                            var val = ReadValuePatternUnsafe(el);
                            if (BrowserSiteTracker.TryExtractHostFromUrl(val, out _))
                            {
                                if (controlType == UIA_DocumentControlTypeId)
                                {
                                    firstDocumentHost ??= val;
                                }
                                else
                                {
                                    var name = ReadElementNameUnsafe(el);
                                    if (LooksLikeAddressBarName(name))
                                        return val;
                                    firstEditHost ??= val;
                                }
                            }

                            if (controlType is UIA_EditControlTypeId or UIA_DocumentControlTypeId)
                                continue;
                        }

                        if (depth < 16 && ShouldDescend(controlType))
                            EnqueueChildrenUnsafe(walker, el, depth + 1, queue);
                    }
                    finally
                    {
                        ComRelease(ref el);
                    }
                }
            }
            finally
            {
                while (queue.Count > 0)
                {
                    var leftover = queue.Dequeue().Element;
                    ComRelease(ref leftover);
                }
            }

            return firstEditHost ?? firstDocumentHost;
        }

        private static void EnqueueChildrenUnsafe(
            nint walker,
            nint parent,
            int childDepth,
            Queue<(nint Element, int Depth)> queue)
        {
            var getFirst = (delegate* unmanaged[Stdcall]<nint, nint, nint*, int>)GetVtblSlot(walker, 4);
            var getNext = (delegate* unmanaged[Stdcall]<nint, nint, nint*, int>)GetVtblSlot(walker, 6);

            nint child = 0;
            if (getFirst(walker, parent, &child) < 0 || child == 0)
                return;

            var siblings = 0;
            while (child != 0)
            {
                if (siblings >= 120)
                {
                    ComRelease(ref child);
                    break;
                }
                siblings++;
                queue.Enqueue((child, childDepth));

                nint next = 0;
                if (getNext(walker, child, &next) < 0)
                    break;
                child = next;
            }
        }

        private static string? ReadValuePatternUnsafe(nint el)
        {
            var getPatternAs = (delegate* unmanaged[Stdcall]<nint, int, Guid*, nint*, int>)GetVtblSlot(el, 14);
            var iid = IidValuePattern;
            nint pattern = 0;
            if (getPatternAs(el, UIA_ValuePatternId, &iid, &pattern) < 0 || pattern == 0)
                return null;

            try
            {
                var getCurrentValue = (delegate* unmanaged[Stdcall]<nint, nint*, int>)GetVtblSlot(pattern, 4);
                nint bstr = 0;
                if (getCurrentValue(pattern, &bstr) < 0 || bstr == 0)
                    return null;
                try
                {
                    return Marshal.PtrToStringBSTR(bstr);
                }
                finally
                {
                    SysFreeString(bstr);
                }
            }
            finally
            {
                ComRelease(ref pattern);
            }
        }

        private static string? ReadElementNameUnsafe(nint el)
        {
            var getCurrentName = (delegate* unmanaged[Stdcall]<nint, nint*, int>)GetVtblSlot(el, 23);
            nint bstr = 0;
            if (getCurrentName(el, &bstr) < 0 || bstr == 0)
                return null;
            try
            {
                return Marshal.PtrToStringBSTR(bstr);
            }
            finally
            {
                SysFreeString(bstr);
            }
        }

        private static bool ShouldDescend(int controlType) =>
            controlType is UIA_WindowControlTypeId
                or UIA_PaneControlTypeId
                or UIA_ToolBarControlTypeId
                or UIA_GroupControlTypeId
                or UIA_CustomControlTypeId
                or UIA_ComboBoxControlTypeId
                or UIA_TabControlTypeId;

        private static bool LooksLikeAddressBarName(string? name) =>
            !string.IsNullOrEmpty(name) &&
            (name.Contains("address", StringComparison.OrdinalIgnoreCase) ||
             name.Contains("search or enter", StringComparison.OrdinalIgnoreCase) ||
             name.Contains("search with", StringComparison.OrdinalIgnoreCase) ||
             name.Contains("url", StringComparison.OrdinalIgnoreCase) ||
             name.Contains("location", StringComparison.OrdinalIgnoreCase));

        private static nint GetVtblSlot(nint comPtr, int index)
        {
            var vtbl = *(nint**)comPtr;
            return vtbl[index];
        }

        private static void ComRelease(ref nint comPtr)
        {
            if (comPtr == 0) return;
            var ptr = comPtr;
            comPtr = 0;
            var release = (delegate* unmanaged[Stdcall]<nint, uint>)GetVtblSlot(ptr, 2);
            release(ptr);
        }

        [DllImport("ole32.dll")]
        private static extern int CoInitializeEx(nint pvReserved, uint dwCoInit);

        [DllImport("ole32.dll")]
        private static extern void CoUninitialize();

        [DllImport("ole32.dll")]
        private static extern int CoCreateInstance(
            Guid* rclsid,
            nint pUnkOuter,
            uint dwClsContext,
            Guid* riid,
            out nint ppv);

        [DllImport("oleaut32.dll")]
        private static extern void SysFreeString(nint bstrString);
    }
}
