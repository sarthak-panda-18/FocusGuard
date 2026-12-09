using System.Runtime.InteropServices;

namespace FocusGuard.Services;

/// <summary>
/// Trim-safe, non-blocking UI Automation helper that extracts the active browser address bar
/// value on a dedicated MTA background thread with a strict timeout so frozen browser tabs
/// can never stall ScreenTimeTracker or the UI thread.
/// </summary>
internal static unsafe class BrowserAddressBarReader
{
    private const uint CLSCTX_INPROC_SERVER = 0x1;
    private const uint COINIT_MULTITHREADED = 0x0;
    private const int TreeScope_Descendants = 0x4;
    private const int UIA_ValuePatternId = 10002;
    private const int UIA_ControlTypePropertyId = 30003;
    private const int UIA_EditControlTypeId = 50004;
    private const ushort VT_I4 = 3;

    private static readonly Guid ClsidCuiAutomation = new("ff48dba4-60ef-4201-aa87-54103eef594e");
    private static readonly Guid IidIuiAutomation = new("30cbe57d-d9d0-452a-ab13-7ac5ac4825ee");

    private static readonly object JobLock = new();
    private static readonly AutoResetEvent WorkSignal = new(false);
    private static Thread? _workerThread;
    private static PendingRequest? _pending;

    private sealed class PendingRequest
    {
        public nint Hwnd { get; init; }
        public ManualResetEventSlim Done { get; } = new(false);
        public string? Result { get; set; }
    }

    /// <summary>
    /// Attempts to read the active address bar string for <paramref name="hwnd"/> within
    /// <paramref name="timeoutMs"/>. Returns null on timeout, non-browser/hung windows, or error.
    /// </summary>
    public static string? TryReadAddressBarText(nint hwnd, int timeoutMs = 160)
    {
        if (hwnd == 0) return null;

        PendingRequest request;
        lock (JobLock)
        {
            if (_pending is not null && !_pending.Done.IsSet)
            {
                // A previous browser UIA call is still in flight on a slow/hung window; do not queue up.
                return null;
            }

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
        var hrInit = CoInitializeEx(0, COINIT_MULTITHREADED);
        nint automation = 0;
        nint editCondition = 0;

        try
        {
            while (!Environment.HasShutdownStarted)
            {
                WorkSignal.WaitOne();

                PendingRequest? req;
                lock (JobLock)
                {
                    req = _pending;
                }

                if (req is null) continue;

                try
                {
                    if (automation == 0)
                        CreateAutomation(out automation, out editCondition);

                    req.Result = automation != 0 && editCondition != 0
                        ? ReadAddressBarUnsafe(automation, editCondition, req.Hwnd)
                        : null;
                }
                catch
                {
                    // Drop potentially broken COM proxy so next probe cleanly re-initializes.
                    ComRelease(ref editCondition);
                    ComRelease(ref automation);
                    req.Result = null;
                }
                finally
                {
                    req.Done.Set();
                }
            }
        }
        finally
        {
            ComRelease(ref editCondition);
            ComRelease(ref automation);
            if (hrInit >= 0)
                CoUninitialize();
        }
    }

    private static void CreateAutomation(out nint automation, out nint editCondition)
    {
        automation = 0;
        editCondition = 0;

        var clsid = ClsidCuiAutomation;
        var iid = IidIuiAutomation;
        if (CoCreateInstance(&clsid, 0, CLSCTX_INPROC_SERVER, &iid, out automation) < 0 || automation == 0)
            return;

        var variant = new ComVariant
        {
            vt = VT_I4,
            ptr1 = (nint)UIA_EditControlTypeId
        };

        var createPropCond = (delegate* unmanaged[Stdcall]<nint, int, ComVariant, nint*, int>)GetVtblSlot(automation, 23);
        nint cond = 0;
        if (createPropCond(automation, UIA_ControlTypePropertyId, variant, &cond) >= 0 && cond != 0)
            editCondition = cond;
        else
            ComRelease(ref automation);
    }

    private static string? ReadAddressBarUnsafe(nint automation, nint editCondition, nint hwnd)
    {
        nint root = 0;
        nint arr = 0;
        try
        {
            var elementFromHandle = (delegate* unmanaged[Stdcall]<nint, nint, nint*, int>)GetVtblSlot(automation, 6);
            if (elementFromHandle(automation, hwnd, &root) < 0 || root == 0)
                return null;

            var findAll = (delegate* unmanaged[Stdcall]<nint, int, nint, nint*, int>)GetVtblSlot(root, 6);
            if (findAll(root, TreeScope_Descendants, editCondition, &arr) < 0 || arr == 0)
                return null;

            var getLength = (delegate* unmanaged[Stdcall]<nint, int*, int>)GetVtblSlot(arr, 3);
            var getElement = (delegate* unmanaged[Stdcall]<nint, int, nint*, int>)GetVtblSlot(arr, 4);

            int count = 0;
            if (getLength(arr, &count) < 0 || count <= 0)
                return null;

            var limit = Math.Min(count, 12);
            string? firstValidHost = null;

            for (var i = 0; i < limit; i++)
            {
                nint el = 0;
                nint pattern = 0;
                try
                {
                    if (getElement(arr, i, &el) < 0 || el == 0)
                        continue;

                    var getCurrentPattern = (delegate* unmanaged[Stdcall]<nint, int, nint*, int>)GetVtblSlot(el, 16);
                    if (getCurrentPattern(el, UIA_ValuePatternId, &pattern) < 0 || pattern == 0)
                        continue;

                    var getCurrentValue = (delegate* unmanaged[Stdcall]<nint, nint*, int>)GetVtblSlot(pattern, 4);
                    nint valBstr = 0;
                    if (getCurrentValue(pattern, &valBstr) < 0 || valBstr == 0)
                        continue;

                    string? text;
                    try
                    {
                        text = Marshal.PtrToStringBSTR(valBstr);
                    }
                    finally
                    {
                        SysFreeString(valBstr);
                    }

                    if (!BrowserSiteTracker.TryExtractHostFromUrl(text, out _))
                        continue;

                    var name = ReadElementNameUnsafe(el);
                    if (!string.IsNullOrEmpty(name) && LooksLikeAddressBarName(name))
                        return text;

                    firstValidHost ??= text;
                }
                finally
                {
                    ComRelease(ref pattern);
                    ComRelease(ref el);
                }
            }

            return firstValidHost;
        }
        finally
        {
            ComRelease(ref arr);
            ComRelease(ref root);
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

    private static bool LooksLikeAddressBarName(string name) =>
        name.Contains("address", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("search or enter", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("search with", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("url", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("location", StringComparison.OrdinalIgnoreCase);

    private static nint GetVtblSlot(nint comPtr, int index)
    {
        var vtbl = *(nint**)comPtr;
        return vtbl[index];
    }

    private static void ComRelease(ref nint comPtr)
    {
        if (comPtr == 0) return;
        var release = (delegate* unmanaged[Stdcall]<nint, uint>)GetVtblSlot(comPtr, 2);
        release(comPtr);
        comPtr = 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ComVariant
    {
        public ushort vt;
        public ushort wReserved1;
        public ushort wReserved2;
        public ushort wReserved3;
        public nint ptr1;
        public nint ptr2;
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
