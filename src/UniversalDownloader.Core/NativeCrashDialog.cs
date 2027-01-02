using System;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace UniversalDownloader.Core;

public sealed class FatalErrorDialogOptions
{
    public string? FullReportText { get; init; }
    public string? CrashLogPath { get; init; }
    public string? IssueUrl { get; init; }
    public Func<(bool Success, string StatusMessage)>? OnSendReport { get; init; }
}

/// <summary>
/// Dependency-free native OS crash report window allowing users to read the full stack trace,
/// copy the formatted diagnostic report, or send it directly to the developer even when Avalonia/Skia cannot load.
/// </summary>
internal static unsafe partial class NativeCrashDialog
{
    private const uint WS_OVERLAPPED = 0x00000000;
    private const uint WS_CAPTION = 0x00C00000;
    private const uint WS_SYSMENU = 0x00080000;
    private const uint WS_CHILD = 0x40000000;
    private const uint WS_VISIBLE = 0x10000000;
    private const uint WS_TABSTOP = 0x00010000;
    private const uint WS_BORDER = 0x00800000;
    private const uint WS_VSCROLL = 0x00200000;
    private const uint WS_EX_TOPMOST = 0x00000008;
    private const uint WS_EX_CLIENTEDGE = 0x00000200;

    private const uint ES_MULTILINE = 0x0004;
    private const uint ES_AUTOVSCROLL = 0x0040;
    private const uint ES_READONLY = 0x0800;
    private const uint BS_PUSHBUTTON = 0x00000000;
    private const uint BS_DEFPUSHBUTTON = 0x00000001;
    private const uint SS_LEFT = 0x00000000;

    private const uint WM_DESTROY = 0x0002;
    private const uint WM_CLOSE = 0x0010;
    private const uint WM_SETFONT = 0x0030;
    private const uint WM_COMMAND = 0x0111;
    private const uint WM_CTLCOLORSTATIC = 0x0138;
    private const uint WM_APP_SEND_DONE = 0x8001;

    private const int ID_BTN_COPY = 1001;
    private const int ID_BTN_SEND = 1002;
    private const int ID_BTN_ISSUE = 1003;
    private const int ID_BTN_CLOSE = 1004;
    private const int IDCANCEL = 2;

    private const uint GMEM_MOVEABLE = 0x0002;
    private const uint GMEM_ZEROINIT = 0x0040;
    private const uint CF_UNICODETEXT = 13;

    private sealed class DialogSessionState
    {
        public required string ReportText { get; init; }
        public string? IssueUrl { get; init; }
        public Func<(bool Success, string StatusMessage)>? OnSendReport { get; init; }
        public IntPtr Hwnd { get; set; }
        public IntPtr StatusLabelHwnd { get; set; }
        public IntPtr SendButtonHwnd { get; set; }
        public IntPtr UiFont { get; set; }
        public IntPtr MonoFont { get; set; }
        public bool Sending { get; set; }
        public string LastSendStatus { get; set; } = string.Empty;
    }

    private static readonly object SessionLock = new();
    private static DialogSessionState? _activeSession;

    public static bool TryCopyToClipboardWindows(string text)
    {
        if (!OperatingSystem.IsWindows()) return false;
        var safeText = text ?? string.Empty;
        try
        {
            if (OpenClipboard(IntPtr.Zero) == 0)
                return false;
            try
            {
                EmptyClipboard();
                var chars = (safeText + '\0').ToCharArray();
                nuint bytes = (nuint)(chars.Length * sizeof(char));
                IntPtr hGlobal = GlobalAlloc(GMEM_MOVEABLE | GMEM_ZEROINIT, bytes);
                if (hGlobal == IntPtr.Zero) return false;

                IntPtr locked = GlobalLock(hGlobal);
                if (locked == IntPtr.Zero)
                {
                    GlobalFree(hGlobal);
                    return false;
                }
                try
                {
                    Marshal.Copy(chars, 0, locked, chars.Length);
                }
                finally
                {
                    GlobalUnlock(hGlobal);
                }

                if (SetClipboardData(CF_UNICODETEXT, hGlobal) == IntPtr.Zero)
                {
                    GlobalFree(hGlobal);
                    return false;
                }
                return true;
            }
            finally
            {
                CloseClipboard();
            }
        }
        catch
        {
            return false;
        }
    }

    public static bool ShowWindowsInteractiveCrashDialog(string title, string summaryText, FatalErrorDialogOptions options)
    {
        if (!OperatingSystem.IsWindows()) return false;

        bool opened = false;
        var reportText = !string.IsNullOrWhiteSpace(options.FullReportText)
            ? options.FullReportText!
            : summaryText;

        // Win32 EDIT expects CRLF line endings for clean display
        var editText = reportText.Replace("\r\n", "\n").Replace("\n", "\r\n");

        void RunDialog()
        {
            lock (SessionLock)
            {
                var className = $"UniversalDownloaderCrashDlg_{Environment.ProcessId}_{Environment.TickCount64}";
                var hInstance = GetModuleHandleW(null);
                var state = new DialogSessionState
                {
                    ReportText = editText,
                    IssueUrl = options.IssueUrl,
                    OnSendReport = options.OnSendReport,
                };
                _activeSession = state;

                fixed (char* pClassName = className)
                {
                    var wndClass = new WNDCLASSEXW
                    {
                        cbSize = (uint)Marshal.SizeOf<WNDCLASSEXW>(),
                        style = 0,
                        lpfnWndProc = &CrashWndProc,
                        cbClsExtra = 0,
                        cbWndExtra = 0,
                        hInstance = hInstance,
                        hIcon = IntPtr.Zero,
                        hCursor = LoadCursorW(IntPtr.Zero, (IntPtr)32512), // IDC_ARROW
                        hbrBackground = (IntPtr)16, // COLOR_BTNFACE + 1
                        lpszMenuName = null,
                        lpszClassName = pClassName,
                        hIconSm = IntPtr.Zero,
                    };

                    ushort atom = RegisterClassExW(&wndClass);
                    if (atom == 0)
                    {
                        _activeSession = null;
                        return;
                    }

                    try
                    {
                        const int winW = 700;
                        const int winH = 500;
                        int screenW = Math.Max(winW, GetSystemMetrics(0));
                        int screenH = Math.Max(winH, GetSystemMetrics(1));
                        int posX = Math.Max(20, (screenW - winW) / 2);
                        int posY = Math.Max(20, (screenH - winH) / 2);

                        IntPtr hwnd = CreateWindowExW(
                            WS_EX_TOPMOST,
                            className,
                            title,
                            WS_OVERLAPPED | WS_CAPTION | WS_SYSMENU | WS_VISIBLE,
                            posX,
                            posY,
                            winW,
                            winH,
                            IntPtr.Zero,
                            IntPtr.Zero,
                            hInstance,
                            IntPtr.Zero);

                        if (hwnd == IntPtr.Zero)
                        {
                            _activeSession = null;
                            return;
                        }

                        opened = true;
                        state.Hwnd = hwnd;
                        state.UiFont = CreateFontW(-14, 0, 0, 0, 400, 0, 0, 0, 1, 0, 0, 5, 0, "Segoe UI");
                        state.MonoFont = CreateFontW(-13, 0, 0, 0, 400, 0, 0, 0, 1, 0, 0, 5, 0, "Consolas");

                        IntPtr headerLbl = CreateWindowExW(
                            0,
                            "STATIC",
                            "Universal Media Downloader encountered an unexpected error and could not start.\r\nYou can copy the full diagnostic report or send it directly to the developer:",
                            WS_CHILD | WS_VISIBLE | SS_LEFT,
                            18, 14, 648, 38,
                            hwnd, IntPtr.Zero, hInstance, IntPtr.Zero);
                        ApplyFont(headerLbl, state.UiFont);

                        IntPtr editBox = CreateWindowExW(
                            WS_EX_CLIENTEDGE,
                            "EDIT",
                            editText,
                            WS_CHILD | WS_VISIBLE | WS_BORDER | WS_VSCROLL | WS_TABSTOP | ES_MULTILINE | ES_AUTOVSCROLL | ES_READONLY,
                            18, 58, 648, 315,
                            hwnd, IntPtr.Zero, hInstance, IntPtr.Zero);
                        ApplyFont(editBox, state.MonoFont != IntPtr.Zero ? state.MonoFont : state.UiFont);

                        state.StatusLabelHwnd = CreateWindowExW(
                            0,
                            "STATIC",
                            string.IsNullOrWhiteSpace(options.CrashLogPath)
                                ? "Ready — use Copy Error or Send to Developer below."
                                : $"Saved crash log: {options.CrashLogPath}",
                            WS_CHILD | WS_VISIBLE | SS_LEFT,
                            18, 382, 648, 24,
                            hwnd, IntPtr.Zero, hInstance, IntPtr.Zero);
                        ApplyFont(state.StatusLabelHwnd, state.UiFont);

                        IntPtr btnCopy = CreateWindowExW(
                            0, "BUTTON", "Copy Error",
                            WS_CHILD | WS_VISIBLE | WS_TABSTOP | BS_PUSHBUTTON,
                            18, 414, 130, 32,
                            hwnd, (IntPtr)ID_BTN_COPY, hInstance, IntPtr.Zero);
                        ApplyFont(btnCopy, state.UiFont);

                        state.SendButtonHwnd = CreateWindowExW(
                            0, "BUTTON", "Send to Developer",
                            WS_CHILD | WS_VISIBLE | WS_TABSTOP | BS_PUSHBUTTON,
                            158, 414, 160, 32,
                            hwnd, (IntPtr)ID_BTN_SEND, hInstance, IntPtr.Zero);
                        ApplyFont(state.SendButtonHwnd, state.UiFont);

                        IntPtr btnIssue = CreateWindowExW(
                            0, "BUTTON", "Report on GitHub",
                            WS_CHILD | WS_VISIBLE | WS_TABSTOP | BS_PUSHBUTTON,
                            328, 414, 150, 32,
                            hwnd, (IntPtr)ID_BTN_ISSUE, hInstance, IntPtr.Zero);
                        ApplyFont(btnIssue, state.UiFont);

                        IntPtr btnClose = CreateWindowExW(
                            0, "BUTTON", "Close",
                            WS_CHILD | WS_VISIBLE | WS_TABSTOP | BS_DEFPUSHBUTTON,
                            556, 414, 110, 32,
                            hwnd, (IntPtr)ID_BTN_CLOSE, hInstance, IntPtr.Zero);
                        ApplyFont(btnClose, state.UiFont);

                        ShowWindow(hwnd, 5 /* SW_SHOW */);
                        UpdateWindow(hwnd);
                        SetForegroundWindow(hwnd);

                        while (GetMessageW(out MSG msg, IntPtr.Zero, 0, 0) > 0)
                        {
                            if (IsDialogMessageW(hwnd, ref msg) == 0)
                            {
                                TranslateMessage(ref msg);
                                DispatchMessageW(ref msg);
                            }
                        }
                    }
                    finally
                    {
                        if (state.UiFont != IntPtr.Zero) DeleteObject(state.UiFont);
                        if (state.MonoFont != IntPtr.Zero) DeleteObject(state.MonoFont);
                        UnregisterClassW(pClassName, hInstance);
                        _activeSession = null;
                    }
                }
            }
        }

        if (Thread.CurrentThread.GetApartmentState() == ApartmentState.STA)
        {
            RunDialog();
        }
        else
        {
            var uiThread = new Thread(RunDialog) { IsBackground = false };
            uiThread.SetApartmentState(ApartmentState.STA);
            uiThread.Start();
            uiThread.Join();
        }

        return opened;
    }

    private static void ApplyFont(IntPtr hwndControl, IntPtr hFont)
    {
        if (hwndControl != IntPtr.Zero && hFont != IntPtr.Zero)
            SendMessageW(hwndControl, WM_SETFONT, hFont, (IntPtr)1);
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
    private static IntPtr CrashWndProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        var session = _activeSession;
        switch (msg)
        {
            case WM_CTLCOLORSTATIC:
                return GetSysColorBrush(15 /* COLOR_BTNFACE */);

            case WM_APP_SEND_DONE:
                if (session != null)
                {
                    session.Sending = false;
                    if (session.SendButtonHwnd != IntPtr.Zero)
                        EnableWindow(session.SendButtonHwnd, 1);

                    bool ok = wParam != IntPtr.Zero;
                    if (session.StatusLabelHwnd != IntPtr.Zero)
                        SetWindowTextW(session.StatusLabelHwnd, session.LastSendStatus);

                    if (!ok && !string.IsNullOrWhiteSpace(session.IssueUrl))
                    {
                        TryCopyToClipboardWindows(session.ReportText);
                        PlatformUtils.OpenUrl(session.IssueUrl);
                    }
                }
                return IntPtr.Zero;

            case WM_COMMAND:
                int cmdId = (int)((long)wParam & 0xFFFF);
                if (session != null)
                {
                    if (cmdId == ID_BTN_COPY)
                    {
                        bool copied = TryCopyToClipboardWindows(session.ReportText);
                        if (session.StatusLabelHwnd != IntPtr.Zero)
                            SetWindowTextW(session.StatusLabelHwnd, copied
                                ? "Copied full error report to clipboard."
                                : "Could not access clipboard; select text above and press Ctrl+C.");
                        return IntPtr.Zero;
                    }
                    if (cmdId == ID_BTN_SEND && !session.Sending)
                    {
                        session.Sending = true;
                        if (session.SendButtonHwnd != IntPtr.Zero)
                            EnableWindow(session.SendButtonHwnd, 0);
                        if (session.StatusLabelHwnd != IntPtr.Zero)
                            SetWindowTextW(session.StatusLabelHwnd, "Sending crash report to developer...");

                        var targetHwnd = hwnd;
                        var senderFn = session.OnSendReport;
                        _ = Task.Run(() =>
                        {
                            (bool ok, string statusMsg) res;
                            try
                            {
                                res = senderFn != null
                                    ? senderFn()
                                    : (false, "Opening pre-filled GitHub issue...");
                            }
                            catch (Exception ex)
                            {
                                res = (false, $"Telemetry unavailable ({ex.Message}); opening GitHub issue...");
                            }

                            session.LastSendStatus = res.ok
                                ? res.statusMsg
                                : $"{res.statusMsg} Opened GitHub issue & copied report.";
                            PostMessageW(targetHwnd, WM_APP_SEND_DONE, (IntPtr)(res.ok ? 1 : 0), IntPtr.Zero);
                        });
                        return IntPtr.Zero;
                    }
                    if (cmdId == ID_BTN_ISSUE)
                    {
                        TryCopyToClipboardWindows(session.ReportText);
                        if (!string.IsNullOrWhiteSpace(session.IssueUrl))
                            PlatformUtils.OpenUrl(session.IssueUrl);
                        if (session.StatusLabelHwnd != IntPtr.Zero)
                            SetWindowTextW(session.StatusLabelHwnd, "Copied report & opened GitHub issue form in browser.");
                        return IntPtr.Zero;
                    }
                    if (cmdId == ID_BTN_CLOSE || cmdId == IDCANCEL)
                    {
                        DestroyWindow(hwnd);
                        return IntPtr.Zero;
                    }
                }
                break;

            case WM_CLOSE:
                DestroyWindow(hwnd);
                return IntPtr.Zero;

            case WM_DESTROY:
                PostQuitMessage(0);
                return IntPtr.Zero;
        }

        return DefWindowProcW(hwnd, msg, wParam, lParam);
    }

    public static void ShowMacInteractiveCrashDialog(string title, string safeMessage, FatalErrorDialogOptions? options)
    {
        var reportText = options?.FullReportText ?? safeMessage;
        var escapedMsg = safeMessage.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r\n", "\n").Replace("\n", "\\n");
        var escapedTitle = title.Replace("\\", "\\\\").Replace("\"", "\\\"");

        var psi = new ProcessStartInfo("osascript") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
        psi.ArgumentList.Add("-e");
        psi.ArgumentList.Add(
            $"display dialog \"{escapedMsg}\" with title \"{escapedTitle}\" buttons {{\"Copy Error\", \"Send to Developer\", \"Close\"}} default button \"Close\" with icon stop");

        using var proc = Process.Start(psi);
        if (proc == null) return;
        var stdout = proc.StandardOutput.ReadToEnd();
        proc.WaitForExit(120000);

        if (stdout.Contains("Copy Error", StringComparison.OrdinalIgnoreCase))
        {
            CopyTextUnix("pbcopy", Array.Empty<string>(), reportText);
        }
        else if (stdout.Contains("Send to Developer", StringComparison.OrdinalIgnoreCase))
        {
            var sent = options?.OnSendReport?.Invoke() ?? (false, string.Empty);
            if (!sent.Success)
            {
                CopyTextUnix("pbcopy", Array.Empty<string>(), reportText);
                if (!string.IsNullOrWhiteSpace(options?.IssueUrl))
                    PlatformUtils.OpenUrl(options.IssueUrl);
            }
        }
    }

    public static void ShowLinuxInteractiveCrashDialog(string title, string safeMessage, FatalErrorDialogOptions? options)
    {
        var reportText = options?.FullReportText ?? safeMessage;
        if (TryZenityCrashDialog(title, safeMessage, reportText, options))
            return;

        if (TryRunSimpleDialog("kdialog", new[] { "--error", safeMessage, "--title", title }))
            return;

        TryRunSimpleDialog("xmessage", new[] { "-center", "-buttons", "OK:0", $"{title}\n\n{safeMessage}" });
    }

    private static bool TryZenityCrashDialog(string title, string safeMessage, string reportText, FatalErrorDialogOptions? options)
    {
        try
        {
            var psi = new ProcessStartInfo("zenity")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true
            };
            psi.ArgumentList.Add("--error");
            psi.ArgumentList.Add($"--title={title}");
            psi.ArgumentList.Add($"--text={safeMessage}");
            psi.ArgumentList.Add("--no-markup");
            psi.ArgumentList.Add("--extra-button=Copy Error");
            psi.ArgumentList.Add("--extra-button=Send to Developer");

            using var proc = Process.Start(psi);
            if (proc == null) return false;
            var clicked = proc.StandardOutput.ReadToEnd().Trim();
            proc.WaitForExit(120000);

            if (clicked.Equals("Copy Error", StringComparison.OrdinalIgnoreCase))
            {
                CopyTextToLinuxClipboard(reportText);
            }
            else if (clicked.Equals("Send to Developer", StringComparison.OrdinalIgnoreCase))
            {
                var sent = options?.OnSendReport?.Invoke() ?? (false, string.Empty);
                if (!sent.Success)
                {
                    CopyTextToLinuxClipboard(reportText);
                    if (!string.IsNullOrWhiteSpace(options?.IssueUrl))
                        PlatformUtils.OpenUrl(options.IssueUrl);
                }
            }
            return true;
        }
        catch
        {
            return false;
        }
    }

    internal static bool CopyTextToLinuxClipboard(string text)
    {
        return CopyTextUnix("wl-copy", Array.Empty<string>(), text)
            || CopyTextUnix("xclip", new[] { "-selection", "clipboard" }, text)
            || CopyTextUnix("xsel", new[] { "--clipboard", "--input" }, text);
    }

    internal static bool CopyTextUnix(string command, string[] args, string text)
    {
        try
        {
            var psi = new ProcessStartInfo(command)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true
            };
            foreach (var a in args) psi.ArgumentList.Add(a);
            using var proc = Process.Start(psi);
            if (proc == null) return false;
            proc.StandardInput.Write(text);
            proc.StandardInput.Close();
            proc.WaitForExit(3000);
            return proc.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }

    private static bool TryRunSimpleDialog(string command, string[] args)
    {
        try
        {
            var psi = new ProcessStartInfo(command) { UseShellExecute = false, CreateNoWindow = true };
            foreach (var a in args) psi.ArgumentList.Add(a);
            using var proc = Process.Start(psi);
            if (proc == null) return false;
            proc.WaitForExit(30000);
            return true;
        }
        catch
        {
            return false;
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WNDCLASSEXW
    {
        public uint cbSize;
        public uint style;
        public delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr, IntPtr, IntPtr> lpfnWndProc;
        public int cbClsExtra;
        public int cbWndExtra;
        public IntPtr hInstance;
        public IntPtr hIcon;
        public IntPtr hCursor;
        public IntPtr hbrBackground;
        public char* lpszMenuName;
        public char* lpszClassName;
        public IntPtr hIconSm;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG
    {
        public IntPtr hwnd;
        public uint message;
        public IntPtr wParam;
        public IntPtr lParam;
        public uint time;
        public int ptX;
        public int ptY;
    }

    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial IntPtr GetModuleHandleW(string? lpModuleName);

    [LibraryImport("kernel32.dll")]
    private static partial IntPtr GlobalAlloc(uint uFlags, nuint dwBytes);

    [LibraryImport("kernel32.dll")]
    private static partial IntPtr GlobalLock(IntPtr hMem);

    [LibraryImport("kernel32.dll")]
    private static partial int GlobalUnlock(IntPtr hMem);

    [LibraryImport("kernel32.dll")]
    private static partial IntPtr GlobalFree(IntPtr hMem);

    [LibraryImport("user32.dll")]
    private static partial int OpenClipboard(IntPtr hWndNewOwner);

    [LibraryImport("user32.dll")]
    private static partial int EmptyClipboard();

    [LibraryImport("user32.dll")]
    private static partial IntPtr SetClipboardData(uint uFormat, IntPtr hMem);

    [LibraryImport("user32.dll")]
    private static partial int CloseClipboard();

    [LibraryImport("user32.dll")]
    private static partial int GetSystemMetrics(int nIndex);

    [LibraryImport("user32.dll")]
    private static partial ushort RegisterClassExW(WNDCLASSEXW* lpwcx);

    [LibraryImport("user32.dll")]
    private static partial int UnregisterClassW(char* lpClassName, IntPtr hInstance);

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial IntPtr CreateWindowExW(
        uint dwExStyle,
        string lpClassName,
        string lpWindowName,
        uint dwStyle,
        int X,
        int Y,
        int nWidth,
        int nHeight,
        IntPtr hWndParent,
        IntPtr hMenu,
        IntPtr hInstance,
        IntPtr lpParam);

    [LibraryImport("user32.dll")]
    private static partial IntPtr LoadCursorW(IntPtr hInstance, IntPtr lpCursorName);

    [LibraryImport("user32.dll")]
    private static partial int ShowWindow(IntPtr hWnd, int nCmdShow);

    [LibraryImport("user32.dll")]
    private static partial int UpdateWindow(IntPtr hWnd);

    [LibraryImport("user32.dll")]
    private static partial int SetForegroundWindow(IntPtr hWnd);

    [LibraryImport("user32.dll")]
    private static partial int DestroyWindow(IntPtr hWnd);

    [LibraryImport("user32.dll")]
    private static partial int EnableWindow(IntPtr hWnd, int bEnable);

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int SetWindowTextW(IntPtr hWnd, string lpString);

    [LibraryImport("user32.dll")]
    private static partial IntPtr SendMessageW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [LibraryImport("user32.dll")]
    private static partial int PostMessageW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [LibraryImport("user32.dll")]
    private static partial int GetMessageW(out MSG lpMsg, IntPtr hWnd, uint wMsgFilterMin, uint wMsgFilterMax);

    [LibraryImport("user32.dll")]
    private static partial int IsDialogMessageW(IntPtr hDlg, ref MSG lpMsg);

    [LibraryImport("user32.dll")]
    private static partial int TranslateMessage(ref MSG lpMsg);

    [LibraryImport("user32.dll")]
    private static partial IntPtr DispatchMessageW(ref MSG lpMsg);

    [LibraryImport("user32.dll")]
    private static partial void PostQuitMessage(int nExitCode);

    [LibraryImport("user32.dll")]
    private static partial IntPtr DefWindowProcW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [LibraryImport("user32.dll")]
    private static partial IntPtr GetSysColorBrush(int nIndex);

    [LibraryImport("gdi32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial IntPtr CreateFontW(
        int cHeight,
        int cWidth,
        int cEscapement,
        int cOrientation,
        int cWeight,
        uint bItalic,
        uint bUnderline,
        uint bStrikeOut,
        uint iCharSet,
        uint iOutPrecision,
        uint iClipPrecision,
        uint iQuality,
        uint iPitchAndFamily,
        string pszFaceName);

    [LibraryImport("gdi32.dll")]
    private static partial int DeleteObject(IntPtr ho);
}
