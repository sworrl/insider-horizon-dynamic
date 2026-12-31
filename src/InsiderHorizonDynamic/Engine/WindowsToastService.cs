using System.Collections.Concurrent;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security;
using System.Text;
using Microsoft.Win32;
using InsiderHorizonDynamic.Models;

namespace InsiderHorizonDynamic.Engine;

public sealed record ToastAction(string Label, string Arguments);

public sealed class ToastRequest
{
    public string Title { get; init; } = string.Empty;
    public string Body { get; init; } = string.Empty;
    public string? Attribution { get; private set; }
    public string LaunchArgs { get; init; } = "open";
    public List<ToastAction> Actions { get; } = [];
    public string? Tag { get; private set; }
    public string? Group { get; private set; }
    public bool Silent { get; private set; }

    public static ToastRequest Info(string title, string body) => new()
    {
        Title = title,
        Body = body,
        LaunchArgs = "open"
    };

    public ToastRequest WithAttribution(string attribution)
    {
        Attribution = attribution;
        return this;
    }

    public ToastRequest WithAction(string label, string arguments)
    {
        Actions.Add(new ToastAction(label, arguments));
        return this;
    }

    public ToastRequest WithTag(string tag)
    {
        Tag = tag;
        return this;
    }

    public ToastRequest WithGroup(string group)
    {
        Group = group;
        return this;
    }

    public ToastRequest WithSilent(bool silent)
    {
        Silent = silent;
        return this;
    }
}

/// <summary>
/// Native Windows 11 WinRT toast notification dispatcher matching Gantry's toast.rs contract.
/// Calls combase.dll WinRT ABI directly (zero CsWinRT / NuGet SDK bloat) with automatic fallback callback.
/// </summary>
public sealed partial class WindowsToastService : IDisposable
{
    public const string ToastAumid = "Sworrl.InsiderHorizonDynamic";
    public const string AppDisplayName = "Insider Horizon Dynamic";
    private const string EmbeddedIconResource = "InsiderHorizonDynamic.icon-256.png";

    private const int RO_INIT_MULTITHREADED = 1;
    private const int E_NOINTERFACE = unchecked((int)0x80004002);
    private const int S_OK = 0;

    private static readonly Guid IID_IUnknown = new("00000000-0000-0000-C000-000000000046");
    private static readonly Guid IID_IXmlDocumentIO = new("6CD0E74E-EE65-4489-9EBF-CA43E87BA637");
    private static readonly Guid IID_IToastNotification = new("997E2675-059E-4E60-8B06-1760917C8B80");
    private static readonly Guid IID_IToastNotification2 = new("9DFB9FD1-143A-490E-90BF-B9FBA7132DE7");
    private static readonly Guid IID_IToastNotificationFactory = new("04124B20-82C6-4229-B109-FD9ED4662B53");
    private static readonly Guid IID_IToastNotificationManagerStatics = new("50AC103F-D235-4598-BBEF-98FE4D1A3AD4");
    private static readonly Guid IID_IToastNotifier = new("75927B93-03F3-41EC-91D3-6E5BAC1B38E7");
    private static readonly Guid IID_IToastActivatedEventArgs = new("E3BF92F3-C197-436F-8265-0625824F8DAC");
    private static readonly Guid IID_TypedEventHandlerToastObject = new("AB54DE2D-97D9-5528-B6AD-105AFE156530");

    [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int SetCurrentProcessExplicitAppUserModelID(string appId);

    [LibraryImport("combase.dll")]
    private static partial int RoInitialize(int initType);

    [LibraryImport("combase.dll")]
    private static partial void RoUninitialize();

    [LibraryImport("combase.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int WindowsCreateString(string sourceString, uint length, out nint hstring);

    [LibraryImport("combase.dll")]
    private static partial int WindowsDeleteString(nint hstring);

    [LibraryImport("combase.dll")]
    private static unsafe partial char* WindowsGetStringRawBuffer(nint hstring, out uint length);

    [LibraryImport("combase.dll")]
    private static partial int RoActivateInstance(nint activatableClassId, out nint instance);

    [LibraryImport("combase.dll")]
    private static partial int RoGetActivationFactory(nint activatableClassId, in Guid iid, out nint factory);

    private readonly BlockingCollection<ToastRequest> _queue = [];
    private readonly Action<string>? _onActivate;
    private readonly Action<string, string>? _onFallback;
    private readonly Thread _worker;
    private readonly string? _iconPath;
    private bool _disposed;

    public WindowsToastService(Action<string>? onActivate = null, Action<string, string>? onFallback = null)
    {
        _onActivate = onActivate;
        _onFallback = onFallback;
        _iconPath = EnsureToastIcon();

        _worker = new Thread(WorkerLoop)
        {
            Name = "ihd-toast-winrt",
            IsBackground = true
        };
        _worker.Start();
    }

    public static string XmlEscape(string input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var sb = new StringBuilder(input.Length + 16);
        foreach (char ch in input)
        {
            switch (ch)
            {
                case '&': sb.Append("&amp;"); break;
                case '<': sb.Append("&lt;"); break;
                case '>': sb.Append("&gt;"); break;
                case '"': sb.Append("&quot;"); break;
                case '\'': sb.Append("&apos;"); break;
                default: sb.Append(ch); break;
            }
        }
        return sb.ToString();
    }

    public static string BuildToastXml(ToastRequest request, string? iconPath)
    {
        ArgumentNullException.ThrowIfNull(request);
        var sb = new StringBuilder(256);
        sb.Append("<toast launch=\"").Append(XmlEscape(request.LaunchArgs)).Append("\"><visual><binding template=\"ToastGeneric\">");

        if (!string.IsNullOrWhiteSpace(iconPath))
        {
            string normalized = iconPath.Replace('\\', '/');
            string uri = normalized.StartsWith('/') ? $"file://{normalized}" : $"file:///{normalized}";
            sb.Append("<image placement=\"appLogoOverride\" hint-crop=\"none\" src=\"")
              .Append(XmlEscape(uri))
              .Append("\"/>");
        }

        sb.Append("<text>").Append(XmlEscape(request.Title)).Append("</text>");
        sb.Append("<text>").Append(XmlEscape(request.Body)).Append("</text>");

        if (!string.IsNullOrWhiteSpace(request.Attribution))
        {
            sb.Append("<text placement=\"attribution\">")
              .Append(XmlEscape(request.Attribution))
              .Append("</text>");
        }

        sb.Append("</binding></visual>");

        if (request.Actions.Count > 0)
        {
            sb.Append("<actions>");
            foreach (var act in request.Actions)
            {
                sb.Append("<action content=\"")
                  .Append(XmlEscape(act.Label))
                  .Append("\" arguments=\"")
                  .Append(XmlEscape(act.Arguments))
                  .Append("\" activationType=\"foreground\"/>");
            }
            sb.Append("</actions>");
        }

        if (request.Silent)
            sb.Append("<audio silent=\"true\"/>");

        sb.Append("</toast>");
        return sb.ToString();
    }

    public static string? EnsureToastIcon()
    {
        try
        {
            Directory.CreateDirectory(AppSettings.DataDir);
            string dest = Path.Combine(AppSettings.DataDir, "toast-icon.png");

            using Stream? stream = typeof(WindowsToastService).Assembly.GetManifestResourceStream(EmbeddedIconResource);
            if (stream is null)
            {
                return File.Exists(dest) ? dest : null;
            }

            if (File.Exists(dest) && new FileInfo(dest).Length == stream.Length)
                return dest;

            string tmp = dest + ".tmp";
            using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                stream.CopyTo(fs);
            }
            File.Move(tmp, dest, overwrite: true);
            return dest;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Warn("Failed to extract toast icon.", ex);
            return null;
        }
    }

    public static void RegisterAppAumid(string aumid, string displayName, string? iconPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(aumid);
        ArgumentException.ThrowIfNullOrWhiteSpace(displayName);

        int hr = SetCurrentProcessExplicitAppUserModelID(aumid);
        if (hr != S_OK)
            AppLog.Warn($"SetCurrentProcessExplicitAppUserModelID returned 0x{hr:X8}.");

        try
        {
            using var key = Registry.CurrentUser.CreateSubKey($@"Software\Classes\AppUserModelId\{aumid}");
            key.SetValue("DisplayName", displayName, RegistryValueKind.String);
            key.SetValue("IconBackgroundColor", "FF0D0E11", RegistryValueKind.String);
            key.SetValue("ShowInSettings", 1, RegistryValueKind.DWord);
            if (!string.IsNullOrWhiteSpace(iconPath))
                key.SetValue("IconUri", iconPath, RegistryValueKind.String);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or SecurityException or IOException)
        {
            AppLog.Warn($"Failed to register AUMID '{aumid}'.", ex);
        }
    }

    public static void RegisterProcessAumid()
    {
        string? iconPath = EnsureToastIcon();
        RegisterAppAumid(ToastAumid, AppDisplayName, iconPath);
    }

    public void Send(ToastRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (_disposed) return;
        try
        {
            _queue.Add(request);
        }
        catch (InvalidOperationException)
        {
        }
    }

    public static bool SendSync(ToastRequest request, out string? error)
    {
        ArgumentNullException.ThrowIfNull(request);
        error = null;
        string? iconPath = EnsureToastIcon();
        RegisterAppAumid(ToastAumid, AppDisplayName, iconPath);

        int initHr = RoInitialize(RO_INIT_MULTITHREADED);
        bool shouldUninit = initHr >= 0;
        nint notifier = 0;
        try
        {
            int hr = CreateToastNotifier(ToastAumid, out notifier);
            if (hr < 0 || notifier == 0)
            {
                error = $"CreateToastNotifierWithId failed (0x{hr:X8})";
                return false;
            }

            hr = CreateAndShowToast(notifier, request, iconPath, null, out nint toastPtr);
            if (toastPtr != 0)
                ReleaseCom(toastPtr);

            if (hr < 0)
            {
                error = $"Show toast failed (0x{hr:X8})";
                return false;
            }
            return true;
        }
        finally
        {
            if (notifier != 0)
                ReleaseCom(notifier);
            if (shouldUninit)
                RoUninitialize();
        }
    }

    private void WorkerLoop()
    {
        int initHr = RoInitialize(RO_INIT_MULTITHREADED);
        bool shouldUninit = initHr >= 0;
        RegisterAppAumid(ToastAumid, AppDisplayName, _iconPath);

        nint notifier = 0;
        var liveToasts = new Queue<(nint Toast, nint Handler)>(16);

        try
        {
            foreach (var req in _queue.GetConsumingEnumerable())
            {
                if (notifier == 0)
                {
                    int nhr = CreateToastNotifier(ToastAumid, out notifier);
                    if (nhr < 0 || notifier == 0)
                    {
                        AppLog.Warn($"Toast notifier unavailable (0x{nhr:X8}); using tray balloon fallback.");
                        _onFallback?.Invoke(req.Title, req.Body);
                        continue;
                    }
                }

                nint handlerPtr = 0;
                int hr = CreateAndShowToast(notifier, req, _iconPath, _onActivate, out nint toastPtr, out handlerPtr);
                if (hr >= 0 && toastPtr != 0)
                {
                    liveToasts.Enqueue((toastPtr, handlerPtr));
                    while (liveToasts.Count > 16)
                    {
                        var old = liveToasts.Dequeue();
                        ReleaseCom(old.Toast);
                        if (old.Handler != 0)
                            ReleaseCom(old.Handler);
                    }
                }
                else
                {
                    if (toastPtr != 0) ReleaseCom(toastPtr);
                    if (handlerPtr != 0) ReleaseCom(handlerPtr);
                    AppLog.Warn($"Native toast failed (0x{hr:X8}); using tray balloon fallback.");
                    _onFallback?.Invoke(req.Title, req.Body);
                }
            }
        }
        finally
        {
            while (liveToasts.Count > 0)
            {
                var old = liveToasts.Dequeue();
                ReleaseCom(old.Toast);
                if (old.Handler != 0)
                    ReleaseCom(old.Handler);
            }
            if (notifier != 0)
                ReleaseCom(notifier);
            if (shouldUninit)
                RoUninitialize();
        }
    }

    private static int CreateToastNotifier(string aumid, out nint notifier)
    {
        notifier = 0;
        nint classHstr = 0;
        nint appIdHstr = 0;
        nint manager = 0;
        try
        {
            int hr = CreateHString("Windows.UI.Notifications.ToastNotificationManager", out classHstr);
            if (hr < 0) return hr;
            hr = RoGetActivationFactory(classHstr, in IID_IToastNotificationManagerStatics, out manager);
            if (hr < 0 || manager == 0) return hr;

            hr = CreateHString(aumid, out appIdHstr);
            if (hr < 0) return hr;

            unsafe
            {
                nint* vtbl = *(nint**)manager;
                var createWithId = (delegate* unmanaged<nint, nint, nint*, int>)vtbl[7];
                fixed (nint* pNotifier = &notifier)
                {
                    return createWithId(manager, appIdHstr, pNotifier);
                }
            }
        }
        finally
        {
            if (manager != 0) ReleaseCom(manager);
            if (appIdHstr != 0) _ = WindowsDeleteString(appIdHstr);
            if (classHstr != 0) _ = WindowsDeleteString(classHstr);
        }
    }

    private static int CreateAndShowToast(
        nint notifier,
        ToastRequest req,
        string? iconPath,
        Action<string>? onActivate,
        out nint toastOut)
        => CreateAndShowToast(notifier, req, iconPath, onActivate, out toastOut, out _);

    private static int CreateAndShowToast(
        nint notifier,
        ToastRequest req,
        string? iconPath,
        Action<string>? onActivate,
        out nint toastOut,
        out nint handlerOut)
    {
        toastOut = 0;
        handlerOut = 0;
        nint xmlClass = 0;
        nint xmlDoc = 0;
        nint xmlDocIo = 0;
        nint xmlHstr = 0;
        nint toastClass = 0;
        nint toastFactory = 0;
        nint toast2 = 0;
        nint tagHstr = 0;
        nint groupHstr = 0;

        try
        {
            string xml = BuildToastXml(req, iconPath);
            int hr = CreateHString("Windows.Data.Xml.Dom.XmlDocument", out xmlClass);
            if (hr < 0) return hr;
            hr = RoActivateInstance(xmlClass, out xmlDoc);
            if (hr < 0 || xmlDoc == 0) return hr;

            hr = QueryCom(xmlDoc, in IID_IXmlDocumentIO, out xmlDocIo);
            if (hr < 0 || xmlDocIo == 0) return hr;

            hr = CreateHString(xml, out xmlHstr);
            if (hr < 0) return hr;

            unsafe
            {
                nint* ioVtbl = *(nint**)xmlDocIo;
                var loadXml = (delegate* unmanaged<nint, nint, int>)ioVtbl[6];
                hr = loadXml(xmlDocIo, xmlHstr);
                if (hr < 0) return hr;
            }

            hr = CreateHString("Windows.UI.Notifications.ToastNotification", out toastClass);
            if (hr < 0) return hr;
            hr = RoGetActivationFactory(toastClass, in IID_IToastNotificationFactory, out toastFactory);
            if (hr < 0 || toastFactory == 0) return hr;

            unsafe
            {
                nint* facVtbl = *(nint**)toastFactory;
                var createToast = (delegate* unmanaged<nint, nint, nint*, int>)facVtbl[6];
                fixed (nint* pToast = &toastOut)
                {
                    hr = createToast(toastFactory, xmlDoc, pToast);
                }
                if (hr < 0 || toastOut == 0) return hr;
            }

            if ((!string.IsNullOrEmpty(req.Tag) || !string.IsNullOrEmpty(req.Group))
                && QueryCom(toastOut, in IID_IToastNotification2, out toast2) >= 0 && toast2 != 0)
            {
                unsafe
                {
                    nint* t2Vtbl = *(nint**)toast2;
                    if (!string.IsNullOrEmpty(req.Tag) && CreateHString(req.Tag, out tagHstr) >= 0)
                    {
                        var putTag = (delegate* unmanaged<nint, nint, int>)t2Vtbl[6];
                        _ = putTag(toast2, tagHstr);
                    }
                    if (!string.IsNullOrEmpty(req.Group) && CreateHString(req.Group, out groupHstr) >= 0)
                    {
                        var putGroup = (delegate* unmanaged<nint, nint, int>)t2Vtbl[8];
                        _ = putGroup(toast2, groupHstr);
                    }
                }
            }

            if (onActivate is not null)
            {
                handlerOut = ToastActivatedHandler.Create(onActivate);
                unsafe
                {
                    nint* tVtbl = *(nint**)toastOut;
                    var addActivated = (delegate* unmanaged<nint, nint, long*, int>)tVtbl[11];
                    long token = 0;
                    _ = addActivated(toastOut, handlerOut, &token);
                }
            }

            unsafe
            {
                nint* nVtbl = *(nint**)notifier;
                var show = (delegate* unmanaged<nint, nint, int>)nVtbl[6];
                return show(notifier, toastOut);
            }
        }
        finally
        {
            if (groupHstr != 0) _ = WindowsDeleteString(groupHstr);
            if (tagHstr != 0) _ = WindowsDeleteString(tagHstr);
            if (toast2 != 0) ReleaseCom(toast2);
            if (toastFactory != 0) ReleaseCom(toastFactory);
            if (toastClass != 0) _ = WindowsDeleteString(toastClass);
            if (xmlHstr != 0) _ = WindowsDeleteString(xmlHstr);
            if (xmlDocIo != 0) ReleaseCom(xmlDocIo);
            if (xmlDoc != 0) ReleaseCom(xmlDoc);
            if (xmlClass != 0) _ = WindowsDeleteString(xmlClass);
        }
    }

    private static int CreateHString(string value, out nint hstring) =>
        WindowsCreateString(value, (uint)value.Length, out hstring);

    private static unsafe string? HStringToManaged(nint hstring)
    {
        if (hstring == 0) return null;
        char* buf = WindowsGetStringRawBuffer(hstring, out uint len);
        return buf is null || len == 0 ? string.Empty : new string(buf, 0, (int)len);
    }

    private static unsafe int QueryCom(nint ptr, in Guid iid, out nint result)
    {
        result = 0;
        if (ptr == 0) return E_NOINTERFACE;
        nint* vtbl = *(nint**)ptr;
        var qi = (delegate* unmanaged<nint, Guid*, nint*, int>)vtbl[0];
        Guid g = iid;
        fixed (nint* pRes = &result)
        {
            return qi(ptr, &g, pRes);
        }
    }

    private static unsafe void ReleaseCom(nint ptr)
    {
        if (ptr == 0) return;
        nint* vtbl = *(nint**)ptr;
        var release = (delegate* unmanaged<nint, uint>)vtbl[2];
        _ = release(ptr);
    }

    /// <summary>
    /// Minimal unmanaged COM ITypedEventHandler&lt;ToastNotification, IInspectable&gt; implementation.
    /// </summary>
    private static unsafe class ToastActivatedHandler
    {
        private struct HandlerObj
        {
            public nint Vtbl;
            public int RefCount;
            public GCHandle CallbackHandle;
        }

        private static readonly nint SharedVtbl = BuildVtbl();

        private static nint BuildVtbl()
        {
            nint mem = Marshal.AllocHGlobal(sizeof(nint) * 4);
            var vtbl = (nint*)mem;
            vtbl[0] = (nint)(delegate* unmanaged<HandlerObj*, Guid*, nint*, int>)&QueryInterface;
            vtbl[1] = (nint)(delegate* unmanaged<HandlerObj*, uint>)&AddRef;
            vtbl[2] = (nint)(delegate* unmanaged<HandlerObj*, uint>)&Release;
            vtbl[3] = (nint)(delegate* unmanaged<HandlerObj*, nint, nint, int>)&Invoke;
            return mem;
        }

        public static nint Create(Action<string> callback)
        {
            var mem = (HandlerObj*)Marshal.AllocHGlobal(sizeof(HandlerObj));
            mem->Vtbl = SharedVtbl;
            mem->RefCount = 1;
            mem->CallbackHandle = GCHandle.Alloc(callback);
            return (nint)mem;
        }

        [UnmanagedCallersOnly]
        private static int QueryInterface(HandlerObj* self, Guid* riid, nint* ppv)
        {
            if (riid is null || ppv is null) return E_NOINTERFACE;
            if (*riid == IID_IUnknown || *riid == IID_TypedEventHandlerToastObject)
            {
                *ppv = (nint)self;
                _ = Interlocked.Increment(ref self->RefCount);
                return S_OK;
            }
            *ppv = 0;
            return E_NOINTERFACE;
        }

        [UnmanagedCallersOnly]
        private static uint AddRef(HandlerObj* self) => (uint)Interlocked.Increment(ref self->RefCount);

        [UnmanagedCallersOnly]
        private static uint Release(HandlerObj* self)
        {
            int next = Interlocked.Decrement(ref self->RefCount);
            if (next == 0)
            {
                if (self->CallbackHandle.IsAllocated)
                    self->CallbackHandle.Free();
                Marshal.FreeHGlobal((nint)self);
            }
            return (uint)next;
        }

        [UnmanagedCallersOnly]
        private static int Invoke(HandlerObj* self, nint sender, nint args)
        {
            try
            {
                string argStr = "open";
                if (args != 0 && QueryCom(args, in IID_IToastActivatedEventArgs, out nint actArgs) >= 0 && actArgs != 0)
                {
                    try
                    {
                        nint* aVtbl = *(nint**)actArgs;
                        var getArgs = (delegate* unmanaged<nint, nint*, int>)aVtbl[6];
                        nint hstr = 0;
                        if (getArgs(actArgs, &hstr) >= 0 && hstr != 0)
                        {
                            try
                            {
                                string? decoded = HStringToManaged(hstr);
                                if (!string.IsNullOrEmpty(decoded))
                                    argStr = decoded;
                            }
                            finally
                            {
                                _ = WindowsDeleteString(hstr);
                            }
                        }
                    }
                    finally
                    {
                        ReleaseCom(actArgs);
                    }
                }

                if (self->CallbackHandle.IsAllocated && self->CallbackHandle.Target is Action<string> cb)
                    cb(argStr);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                AppLog.Warn("Toast activation callback threw an exception.", ex);
            }
            return S_OK;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _queue.CompleteAdding();
        if (!_worker.Join(TimeSpan.FromSeconds(2)))
            AppLog.Warn("Toast worker thread did not stop within timeout.");
        _queue.Dispose();
    }
}
