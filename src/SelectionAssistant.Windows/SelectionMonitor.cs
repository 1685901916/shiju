using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;

namespace SelectionAssistant.Windows;

internal sealed record CapturedSelection(string Text, string Source, double X, double Y, bool Explicit);

internal sealed class SelectionMonitor : IDisposable
{
    private sealed record CaptureRequest(bool Explicit);
    private readonly BlockingCollection<CaptureRequest> requests = new(1);
    private readonly Native.HookProc hookCallback;
    private readonly System.Threading.Timer debounce;
    private readonly System.Threading.Timer poll;
    private readonly Action<string>? diagnostic;
    private readonly Thread worker;
    private IntPtr hook;
    private volatile bool disposed;
    private string last = "";
    private int gesture, lastGesture;
    internal bool Enabled { get; set; } = true;
    internal bool HookAvailable => hook != IntPtr.Zero;
    internal event Action<CapturedSelection>? Selected;
    internal event Action? Dismiss;
    internal event Action<string>? Failed;
    /// The hotkey was pressed with nothing selected; carries the pointer position.
    internal event Action<int, int>? NothingSelected;

    internal SelectionMonitor(Action<string>? diagnostic = null)
    {
        this.diagnostic = diagnostic;
        debounce = new(_ => Queue(false), null, Timeout.Infinite, Timeout.Infinite);
        poll = new(_ => Queue(false), null, 650, 650);
        hookCallback = MouseHook;
        hook = Native.SetWindowsHookEx(14, hookCallback, Native.GetModuleHandle(null), 0);
        worker = new Thread(Work) { IsBackground = true, Name = "Selection UI Automation" };
        worker.SetApartmentState(ApartmentState.MTA);
        worker.Start();
    }

    private IntPtr MouseHook(int code, IntPtr message, IntPtr data)
    {
        if (code >= 0 && !disposed && Enabled)
        {
            if ((int)message == 0x0202) debounce.Change(180, Timeout.Infinite); // Mouse up: preserve selection before showing UI.
            if ((int)message == 0x0201)
            {
                var mouse = Marshal.PtrToStructure<Native.MouseData>(data);
                if (!Native.IsOurWindow(Native.WindowFromPoint(mouse.Pt)))
                {
                    Interlocked.Increment(ref gesture);
                    Dismiss?.Invoke();
                }
            }
        }
        return Native.CallNextHookEx(hook, code, message, data);
    }

    internal void Capture() => Queue(true);
    private void Queue(bool explicitRequest)
    {
        if (disposed || (!Enabled && !explicitRequest)) return;
        try { requests.TryAdd(new(explicitRequest)); } catch (InvalidOperationException) { }
    }

    private void Work()
    {
        diagnostic?.Invoke("worker-ready");
        foreach (var request in requests.GetConsumingEnumerable())
        {
            if (disposed) break;
            try { ReadSelection(request.Explicit); }
            catch (Exception ex)
            {
                diagnostic?.Invoke("capture-error:" + ex.GetType().Name);
                if (request.Explicit) Failed?.Invoke("此应用未提供可读取的选区。请复制文字后按 Alt+Shift+V，或粘贴到主窗口。");
            }
        }
    }

    private void ReadSelection(bool explicitRequest)
    {
        var foreground = Native.GetForegroundWindow();
        if (Native.IsOurWindow(foreground)) return;
        Native.GetWindowThreadProcessId(foreground, out var foregroundPid);
        diagnostic?.Invoke("capture-foreground:" + foregroundPid);
        Native.GetCursorPos(out var cursor);
        var selectionGesture = Volatile.Read(ref gesture);
        if (!explicitRequest && Native.GetAsyncKeyState(1) < 0) return;
        // Follow just the two relevant branches. FindAll(Descendants) eagerly walks the
        // entire provider tree and can strand the sole reader even after switching apps.
        var candidates = new List<AutomationElement>();
        try { candidates.Add(AutomationElement.FromPoint(new Point(cursor.X, cursor.Y))); } catch (ElementNotAvailableException) { }
        try { if (AutomationElement.FocusedElement is { } focus) candidates.Add(focus); } catch (ElementNotAvailableException) { }
        for (int i = 0; i < candidates.Count && i < 32; i++)
        {
            if (Native.GetForegroundWindow() != foreground) return;
            var item = candidates[i];
            try
            {
                if (item.Current.ProcessId != foregroundPid || item.Current.IsPassword) continue;
                if (TryRead(item, explicitRequest, foreground, out var capture))
                {
                    if (selectionGesture == Volatile.Read(ref gesture)) Emit(capture!, selectionGesture);
                    return;
                }
                var parent = TreeWalker.ControlViewWalker.GetParent(item);
                if (parent is not null && !candidates.Contains(parent)) candidates.Add(parent);
            }
            catch (ElementNotAvailableException) { } // A tooltip or text element disappeared during the read.
        }
        last = "";
        diagnostic?.Invoke("no-selection");
        if (!explicitRequest) return;
        if (NothingSelected is { } blank) blank(cursor.X, cursor.Y);
        else Failed?.Invoke("没有读到选中文字。请先选择文字，或复制后按 Alt+Shift+V。");
    }

    private static bool TryRead(AutomationElement element, bool explicitRequest, IntPtr foreground, out CapturedSelection? captured)
    {
        captured = null;
        var selected = SelectionTextReader.Read(element);
        if (selected is null || Native.GetForegroundWindow() != foreground) return false;
        Native.GetCursorPos(out var cursor);
        double x = cursor.X, y = cursor.Y;
        if (selected.LastBounds is { } bounds) { x = bounds.Right; y = bounds.Bottom; }
        captured = new(selected.Text, Native.Title(foreground), x, y, explicitRequest);
        return true;
    }

    private void Emit(CapturedSelection captured, int selectionGesture)
    {
        if (!captured.Explicit && (!Enabled || (captured.Text + captured.Source == last && selectionGesture == lastGesture))) return;
        lastGesture = selectionGesture;
        last = captured.Text + captured.Source;
        diagnostic?.Invoke("selection-read:" + captured.Text.Length);
        Selected?.Invoke(captured);
    }

    public void Dispose()
    {
        disposed = true;
        debounce.Dispose();
        poll.Dispose();
        if (hook != IntPtr.Zero) Native.UnhookWindowsHookEx(hook);
        hook = IntPtr.Zero;
        requests.CompleteAdding();
    }
}
