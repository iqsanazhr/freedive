using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Automation;
using Microsoft.Win32;

namespace Freedive
{
    internal sealed class JsonObj
    {
        public readonly List<KeyValuePair<string, object>> Fields = new List<KeyValuePair<string, object>>();

        public JsonObj Add(string key, object value)
        {
            Fields.Add(new KeyValuePair<string, object>(key, value));
            return this;
        }
    }

    internal static class MiniJson
    {
        public static Dictionary<string, object> ParseObject(string text)
        {
            if (string.IsNullOrEmpty(text)) return null;
            int idx = 0;
            SkipWs(text, ref idx);
            if (idx >= text.Length || text[idx] != '{') return null;
            object val = ParseValue(text, ref idx);
            return val as Dictionary<string, object>;
        }

        private static void SkipWs(string s, ref int i)
        {
            while (i < s.Length)
            {
                char c = s[i];
                if (c == ' ' || c == '\t' || c == '\r' || c == '\n' || c == '\uFEFF')
                    i++;
                else
                    break;
            }
        }

        private static object ParseValue(string s, ref int i)
        {
            SkipWs(s, ref i);
            if (i >= s.Length) throw new FormatException("Unexpected end of JSON");
            char c = s[i];
            if (c == '{') return ParseDict(s, ref i);
            if (c == '[') return ParseArray(s, ref i);
            if (c == '"') return ParseString(s, ref i);
            if (c == 't')
            {
                if (i + 4 <= s.Length && s.Substring(i, 4) == "true") { i += 4; return true; }
                throw new FormatException("Invalid literal");
            }
            if (c == 'f')
            {
                if (i + 5 <= s.Length && s.Substring(i, 5) == "false") { i += 5; return false; }
                throw new FormatException("Invalid literal");
            }
            if (c == 'n')
            {
                if (i + 4 <= s.Length && s.Substring(i, 4) == "null") { i += 4; return null; }
                throw new FormatException("Invalid literal");
            }
            if (c == '-' || (c >= '0' && c <= '9')) return ParseNumber(s, ref i);
            throw new FormatException("Unexpected token");
        }

        private static Dictionary<string, object> ParseDict(string s, ref int i)
        {
            var dict = new Dictionary<string, object>(StringComparer.Ordinal);
            i++; // skip '{'
            SkipWs(s, ref i);
            if (i < s.Length && s[i] == '}') { i++; return dict; }
            while (i < s.Length)
            {
                SkipWs(s, ref i);
                if (i >= s.Length || s[i] != '"') throw new FormatException("Expected string key");
                string key = ParseString(s, ref i);
                SkipWs(s, ref i);
                if (i >= s.Length || s[i] != ':') throw new FormatException("Expected ':'");
                i++;
                object val = ParseValue(s, ref i);
                dict[key] = val;
                SkipWs(s, ref i);
                if (i < s.Length && s[i] == ',') { i++; continue; }
                if (i < s.Length && s[i] == '}') { i++; return dict; }
                throw new FormatException("Expected ',' or '}'");
            }
            throw new FormatException("Unterminated object");
        }

        private static List<object> ParseArray(string s, ref int i)
        {
            var list = new List<object>();
            i++; // skip '['
            SkipWs(s, ref i);
            if (i < s.Length && s[i] == ']') { i++; return list; }
            while (i < s.Length)
            {
                list.Add(ParseValue(s, ref i));
                SkipWs(s, ref i);
                if (i < s.Length && s[i] == ',') { i++; continue; }
                if (i < s.Length && s[i] == ']') { i++; return list; }
                throw new FormatException("Expected ',' or ']'");
            }
            throw new FormatException("Unterminated array");
        }

        private static string ParseString(string s, ref int i)
        {
            i++; // skip '"'
            var sb = new StringBuilder();
            while (i < s.Length)
            {
                char c = s[i++];
                if (c == '"') return sb.ToString();
                if (c == '\\')
                {
                    if (i >= s.Length) throw new FormatException("Unterminated escape");
                    char e = s[i++];
                    switch (e)
                    {
                        case '"': sb.Append('"'); break;
                        case '\\': sb.Append('\\'); break;
                        case '/': sb.Append('/'); break;
                        case 'b': sb.Append('\b'); break;
                        case 'f': sb.Append('\f'); break;
                        case 'n': sb.Append('\n'); break;
                        case 'r': sb.Append('\r'); break;
                        case 't': sb.Append('\t'); break;
                        case 'u':
                            if (i + 4 > s.Length) throw new FormatException("Invalid unicode escape");
                            int code = int.Parse(s.Substring(i, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                            i += 4;
                            sb.Append((char)code);
                            break;
                        default:
                            sb.Append(e);
                            break;
                    }
                }
                else
                {
                    sb.Append(c);
                }
            }
            throw new FormatException("Unterminated string");
        }

        private static object ParseNumber(string s, ref int i)
        {
            int start = i;
            if (s[i] == '-') i++;
            while (i < s.Length && s[i] >= '0' && s[i] <= '9') i++;
            bool isFloat = false;
            if (i < s.Length && s[i] == '.')
            {
                isFloat = true;
                i++;
                while (i < s.Length && s[i] >= '0' && s[i] <= '9') i++;
            }
            if (i < s.Length && (s[i] == 'e' || s[i] == 'E'))
            {
                isFloat = true;
                i++;
                if (i < s.Length && (s[i] == '+' || s[i] == '-')) i++;
                while (i < s.Length && s[i] >= '0' && s[i] <= '9') i++;
            }
            string numStr = s.Substring(start, i - start);
            if (!isFloat)
            {
                long lv;
                if (long.TryParse(numStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out lv))
                    return lv;
            }
            double dv;
            if (double.TryParse(numStr, NumberStyles.Float, CultureInfo.InvariantCulture, out dv))
                return dv;
            throw new FormatException("Invalid number");
        }

        public static string Serialize(object value)
        {
            var sb = new StringBuilder(256);
            WriteValue(sb, value);
            return sb.ToString();
        }

        private static void WriteValue(StringBuilder sb, object value)
        {
            if (value == null)
            {
                sb.Append("null");
                return;
            }
            string str = value as string;
            if (str != null)
            {
                WriteString(sb, str);
                return;
            }
            if (value is bool)
            {
                sb.Append(((bool)value) ? "true" : "false");
                return;
            }
            if (value is int)
            {
                sb.Append(((int)value).ToString(CultureInfo.InvariantCulture));
                return;
            }
            if (value is long)
            {
                sb.Append(((long)value).ToString(CultureInfo.InvariantCulture));
                return;
            }
            if (value is uint)
            {
                sb.Append(((uint)value).ToString(CultureInfo.InvariantCulture));
                return;
            }
            if (value is double)
            {
                double d = (double)value;
                if (double.IsNaN(d) || double.IsInfinity(d)) d = 0.0;
                sb.Append(d.ToString("0.##", CultureInfo.InvariantCulture));
                return;
            }
            if (value is float)
            {
                float f = (float)value;
                if (float.IsNaN(f) || float.IsInfinity(f)) f = 0f;
                sb.Append(f.ToString("0.##", CultureInfo.InvariantCulture));
                return;
            }
            JsonObj jobj = value as JsonObj;
            if (jobj != null)
            {
                sb.Append('{');
                for (int i = 0; i < jobj.Fields.Count; i++)
                {
                    if (i > 0) sb.Append(',');
                    WriteString(sb, jobj.Fields[i].Key);
                    sb.Append(':');
                    WriteValue(sb, jobj.Fields[i].Value);
                }
                sb.Append('}');
                return;
            }
            IDictionary dict = value as IDictionary;
            if (dict != null)
            {
                sb.Append('{');
                bool first = true;
                foreach (DictionaryEntry de in dict)
                {
                    if (!first) sb.Append(',');
                    first = false;
                    WriteString(sb, Convert.ToString(de.Key, CultureInfo.InvariantCulture) ?? "");
                    sb.Append(':');
                    WriteValue(sb, de.Value);
                }
                sb.Append('}');
                return;
            }
            IList list = value as IList;
            if (list != null)
            {
                sb.Append('[');
                for (int i = 0; i < list.Count; i++)
                {
                    if (i > 0) sb.Append(',');
                    WriteValue(sb, list[i]);
                }
                sb.Append(']');
                return;
            }
            WriteString(sb, Convert.ToString(value, CultureInfo.InvariantCulture) ?? "");
        }

        private static void WriteString(StringBuilder sb, string s)
        {
            sb.Append('"');
            if (!string.IsNullOrEmpty(s))
            {
                for (int i = 0; i < s.Length; i++)
                {
                    char c = s[i];
                    switch (c)
                    {
                        case '"': sb.Append("\\\""); break;
                        case '\\': sb.Append("\\\\"); break;
                        case '\b': sb.Append("\\b"); break;
                        case '\f': sb.Append("\\f"); break;
                        case '\n': sb.Append("\\n"); break;
                        case '\r': sb.Append("\\r"); break;
                        case '\t': sb.Append("\\t"); break;
                        default:
                            if (c < 32)
                                sb.AppendFormat(CultureInfo.InvariantCulture, "\\u{0:x4}", (int)c);
                            else
                                sb.Append(c);
                            break;
                    }
                }
            }
            sb.Append('"');
        }
    }

    internal static class FreediveUiaProgram
    {
        // Valid 2x2 RGBA PNG for in-memory base64 decode selftest
        private const string SelfTestPngB64 =
            "iVBORw0KGgoAAAANSUhEUgAAAAIAAAACCAIAAAD91JpzAAAAEElEQVR4nGP8zwACTGCSAQANHQEDgslX6wAAAABJRU5ErkJggg==";

        private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
        private const int DWMWA_CLOAKED = 14;
        private const int SW_RESTORE = 9;

        private const uint CWP_SKIPINVISIBLE = 0x0001;
        private const uint CWP_SKIPDISABLED = 0x0002;
        private const uint CWP_SKIPTRANSPARENT = 0x0004;

        private const uint WM_KEYDOWN = 0x0100;
        private const uint WM_KEYUP = 0x0101;
        private const uint WM_CHAR = 0x0102;

        private const uint WM_LBUTTONDOWN = 0x0201;
        private const uint WM_LBUTTONUP = 0x0202;
        private const uint WM_LBUTTONDBLCLK = 0x0203;
        private const uint WM_RBUTTONDOWN = 0x0204;
        private const uint WM_RBUTTONUP = 0x0205;
        private const uint WM_RBUTTONDBLCLK = 0x0206;
        private const uint WM_MBUTTONDOWN = 0x0207;
        private const uint WM_MBUTTONUP = 0x0208;

        private const int MK_LBUTTON = 0x0001;
        private const int MK_RBUTTON = 0x0002;
        private const int MK_MBUTTON = 0x0010;

        private const int VK_TAB = 0x09;
        private const int VK_RETURN = 0x0D;

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT
        {
            public int X;
            public int Y;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct GUITHREADINFO
        {
            public int cbSize;
            public int flags;
            public IntPtr hwndActive;
            public IntPtr hwndFocus;
            public IntPtr hwndCapture;
            public IntPtr hwndMenuOwner;
            public IntPtr hwndMoveSize;
            public IntPtr hwndCaret;
            public RECT rcCaret;
        }

        private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern IntPtr SetProcessDpiAwarenessContext(IntPtr dpiContext);

        [DllImport("shcore.dll")]
        private static extern int SetProcessDpiAwareness(int awareness);

        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern bool EnumChildWindows(IntPtr hWndParent, EnumWindowsProc lpEnumFunc, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern bool IsWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool IsWindowEnabled(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool IsIconic(IntPtr hWnd);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int InternalGetWindowText(IntPtr hWnd, StringBuilder pString, int cchMaxCount);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetWindowTextLengthW(IntPtr hWnd);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetWindowTextW(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetClassNameW(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool BringWindowToTop(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern void SwitchToThisWindow(IntPtr hWnd, bool fAltTab);

        [DllImport("user32.dll")]
        private static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);

        [DllImport("user32.dll")]
        private static extern IntPtr WindowFromPoint(POINT Point);

        [DllImport("user32.dll")]
        private static extern IntPtr ChildWindowFromPointEx(IntPtr hwndParent, POINT pt, uint uFlags);

        [DllImport("user32.dll")]
        private static extern bool ScreenToClient(IntPtr hWnd, ref POINT lpPoint);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern bool PostMessageW(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern bool GetGUIThreadInfo(uint idThread, ref GUITHREADINFO lpgui);

        [DllImport("dwmapi.dll")]
        private static extern int DwmGetWindowAttribute(IntPtr hwnd, int dwAttribute, out int pvAttribute, int cbAttribute);

        [DllImport("kernel32.dll")]
        private static extern uint GetCurrentThreadId();

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr OpenProcess(uint dwDesiredAccess, bool bInheritHandle, uint dwProcessId);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool QueryFullProcessImageNameW(IntPtr hProcess, uint dwFlags, StringBuilder lpExeName, ref uint lpdwSize);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr hObject);

        private static readonly string FreediveRootDir = InitFreediveRoot();
        private static readonly uint SelfPid = (uint)Process.GetCurrentProcess().Id;
        private static readonly object PidCacheLock = new object();
        private static readonly Dictionary<uint, string> PidExePathCache = new Dictionary<uint, string>();
        private static DateTime NextPidCachePurgeUtc = DateTime.UtcNow.AddSeconds(15);

        private sealed class MtaWorkItem
        {
            public Func<JsonObj> Action;
            public JsonObj Result;
            public Exception Error;
            public readonly ManualResetEvent Done = new ManualResetEvent(false);
        }

        private static readonly object WorkerLock = new object();
        private static readonly Queue<MtaWorkItem> WorkQueue = new Queue<MtaWorkItem>();
        private static readonly AutoResetEvent WorkSignal = new AutoResetEvent(false);
        private static Thread CurrentMtaThread;

        private static string InitFreediveRoot()
        {
            try
            {
                string baseDir = AppDomain.CurrentDomain.BaseDirectory;
                string root = Path.GetFullPath(Path.Combine(baseDir, ".."));
                return root.TrimEnd('\\', '/') + "\\";
            }
            catch
            {
                return @"D:\hermes\freedive\";
            }
        }

        private static void InitDpiAwareness()
        {
            try
            {
                IntPtr res = SetProcessDpiAwarenessContext(new IntPtr(-4));
                if (res != IntPtr.Zero) return;
            }
            catch { }

            try
            {
                if (SetProcessDpiAwareness(2) == 0) return;
            }
            catch { }

            try
            {
                SetProcessDPIAware();
            }
            catch { }
        }

        private static void EnsureMtaWorkerLocked()
        {
            if (CurrentMtaThread != null && CurrentMtaThread.IsAlive) return;
            var t = new Thread(MtaWorkerLoop);
            t.Name = "FreediveUiaMtaWorker";
            t.IsBackground = true;
            t.SetApartmentState(ApartmentState.MTA);
            t.Start();
            CurrentMtaThread = t;
        }

        private static void MtaWorkerLoop()
        {
            Thread me = Thread.CurrentThread;
            // Pre-warm UIAutomationClientsideProviders on MTA startup so first ax_query is <30ms
            try
            {
                IntPtr fg = GetForegroundWindow();
                if (fg != IntPtr.Zero)
                {
                    AutomationElement warm = AutomationElement.FromHandle(fg);
                    if (warm != null)
                    {
                        string warmName = warm.Current.Name;
                        if (warmName == null) warmName = "";
                    }
                }
            }
            catch { }

            while (true)
            {
                MtaWorkItem item = null;
                lock (WorkerLock)
                {
                    if (CurrentMtaThread != me) return;
                    if (WorkQueue.Count > 0)
                        item = WorkQueue.Dequeue();
                }
                if (item == null)
                {
                    WorkSignal.WaitOne(250);
                    continue;
                }
                try
                {
                    item.Result = item.Action();
                }
                catch (Exception ex)
                {
                    item.Error = ex;
                }
                finally
                {
                    try { item.Done.Set(); } catch { }
                }
            }
        }

        private static JsonObj RunOnMtaWorker(string id, Func<JsonObj> fn, int timeoutMs)
        {
            var item = new MtaWorkItem();
            item.Action = fn;
            lock (WorkerLock)
            {
                EnsureMtaWorkerLocked();
                WorkQueue.Enqueue(item);
            }
            WorkSignal.Set();

            bool finished = item.Done.WaitOne(timeoutMs);
            if (!finished)
            {
                lock (WorkerLock)
                {
                    CurrentMtaThread = null;
                    EnsureMtaWorkerLocked();
                }
                return MakeError(id, "uia_timeout");
            }
            if (item.Error != null)
            {
                return MakeError(id, item.Error.GetType().Name + ": " + item.Error.Message);
            }
            return item.Result ?? MakeError(id, "empty_result");
        }

        private static JsonObj MakeOk(string id)
        {
            return new JsonObj().Add("id", id ?? "").Add("ok", true);
        }

        private static JsonObj MakeError(string id, string error)
        {
            return new JsonObj().Add("id", id ?? "").Add("ok", false).Add("error", error ?? "error");
        }

        private static string GetString(Dictionary<string, object> d, string key, string fallback)
        {
            if (d == null) return fallback;
            object v;
            if (!d.TryGetValue(key, out v) || v == null) return fallback;
            string s = v as string;
            if (s != null) return s;
            return Convert.ToString(v, CultureInfo.InvariantCulture) ?? fallback;
        }

        private static bool HasNumber(Dictionary<string, object> d, string key)
        {
            if (d == null) return false;
            object v;
            if (!d.TryGetValue(key, out v) || v == null) return false;
            if (v is int || v is long || v is double || v is float) return true;
            double parsed;
            return double.TryParse(Convert.ToString(v, CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture, out parsed);
        }

        private static double GetDouble(Dictionary<string, object> d, string key, double fallback)
        {
            if (d == null) return fallback;
            object v;
            if (!d.TryGetValue(key, out v) || v == null) return fallback;
            if (v is double) return (double)v;
            if (v is long) return (double)(long)v;
            if (v is int) return (double)(int)v;
            if (v is float) return (double)(float)v;
            double parsed;
            if (double.TryParse(Convert.ToString(v, CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture, out parsed))
                return parsed;
            return fallback;
        }

        private static int GetInt(Dictionary<string, object> d, string key, int fallback)
        {
            return (int)Math.Round(GetDouble(d, key, fallback));
        }

        private static bool GetBool(Dictionary<string, object> d, string key, bool fallback)
        {
            if (d == null) return fallback;
            object v;
            if (!d.TryGetValue(key, out v) || v == null) return fallback;
            if (v is bool) return (bool)v;
            string s = Convert.ToString(v, CultureInfo.InvariantCulture);
            if (string.Equals(s, "true", StringComparison.OrdinalIgnoreCase)) return true;
            if (string.Equals(s, "false", StringComparison.OrdinalIgnoreCase)) return false;
            return fallback;
        }

        private static string GetProcessExePath(uint pid)
        {
            if (pid == 0) return "";
            lock (PidCacheLock)
            {
                if (DateTime.UtcNow >= NextPidCachePurgeUtc)
                {
                    PidExePathCache.Clear();
                    NextPidCachePurgeUtc = DateTime.UtcNow.AddSeconds(15);
                }
                string cached;
                if (PidExePathCache.TryGetValue(pid, out cached))
                    return cached;
            }

            string path = "";
            IntPtr hProc = IntPtr.Zero;
            try
            {
                hProc = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
                if (hProc != IntPtr.Zero)
                {
                    var sb = new StringBuilder(1024);
                    uint size = (uint)sb.Capacity;
                    if (QueryFullProcessImageNameW(hProc, 0, sb, ref size) && size > 0)
                    {
                        path = sb.ToString(0, (int)size);
                    }
                }
            }
            catch { }
            finally
            {
                if (hProc != IntPtr.Zero) CloseHandle(hProc);
            }

            if (string.IsNullOrEmpty(path))
            {
                try
                {
                    using (Process p = Process.GetProcessById((int)pid))
                    {
                        path = p.ProcessName ?? "";
                    }
                }
                catch { }
            }

            lock (PidCacheLock)
            {
                PidExePathCache[pid] = path;
            }
            return path;
        }

        private static string GetProcessBaseName(uint pid)
        {
            string exe = GetProcessExePath(pid);
            if (string.IsNullOrEmpty(exe)) return "";
            try
            {
                return Path.GetFileNameWithoutExtension(exe) ?? "";
            }
            catch
            {
                return exe;
            }
        }

        private static bool IsFreedivePid(uint pid)
        {
            if (pid == 0) return false;
            if (pid == SelfPid) return true;
            string exe = GetProcessExePath(pid);
            if (string.IsNullOrEmpty(exe)) return false;
            if (exe.StartsWith(FreediveRootDir, StringComparison.OrdinalIgnoreCase))
                return true;
            string baseName = "";
            try { baseName = Path.GetFileNameWithoutExtension(exe) ?? ""; } catch { }
            if (string.Equals(baseName, "Freedive", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(baseName, "FreediveUia", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(baseName, "FreediveVoiceSync", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
            return false;
        }

        private static string GetWindowTitle(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero) return "";
            try
            {
                var sbFast = new StringBuilder(512);
                int fastGot = InternalGetWindowText(hwnd, sbFast, sbFast.Capacity);
                if (fastGot > 0)
                    return sbFast.ToString(0, fastGot).Trim();

                int len = GetWindowTextLengthW(hwnd);
                if (len <= 0) return "";
                var sb = new StringBuilder(len + 2);
                int got = GetWindowTextW(hwnd, sb, sb.Capacity);
                return got > 0 ? sb.ToString(0, got).Trim() : "";
            }
            catch
            {
                return "";
            }
        }

        private static string GetWindowClass(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero) return "";
            try
            {
                var sb = new StringBuilder(256);
                int got = GetClassNameW(hwnd, sb, sb.Capacity);
                return got > 0 ? sb.ToString(0, got) : "";
            }
            catch
            {
                return "";
            }
        }

        private static bool IsWindowCloaked(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero) return false;
            try
            {
                int cloaked = 0;
                if (DwmGetWindowAttribute(hwnd, DWMWA_CLOAKED, out cloaked, sizeof(int)) == 0)
                    return cloaked != 0;
            }
            catch { }
            return false;
        }

        private static bool IsFreediveWindow(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero) return false;
            uint pid;
            GetWindowThreadProcessId(hwnd, out pid);
            return IsFreedivePid(pid);
        }

        private static bool IsIgnoredShellWindow(IntPtr hwnd, string title, string cls)
        {
            if (cls == "Progman" || cls == "WorkerW" || cls == "Shell_TrayWnd" || cls == "Shell_SecondaryTrayWnd")
                return true;
            if (string.Equals(title, "Program Manager", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(title, "Windows Input Experience", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(title, "Microsoft Text Input Application", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(title, "Default IME", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(title, "MSCTFIME UI", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
            return false;
        }

        private static IntPtr GetRealForegroundWindow()
        {
            IntPtr fg = GetForegroundWindow();
            if (fg != IntPtr.Zero && IsWindow(fg) && !IsFreediveWindow(fg))
            {
                string fgTitle = GetWindowTitle(fg);
                string fgCls = GetWindowClass(fg);
                if (!IsIgnoredShellWindow(fg, fgTitle, fgCls))
                    return fg;
            }

            IntPtr fallback = IntPtr.Zero;
            EnumWindows(delegate(IntPtr hWnd, IntPtr lParam)
            {
                if (!IsWindowVisible(hWnd) || IsIconic(hWnd) || IsWindowCloaked(hWnd))
                    return true;
                if (IsFreediveWindow(hWnd))
                    return true;
                string title = GetWindowTitle(hWnd);
                if (string.IsNullOrEmpty(title))
                    return true;
                string cls = GetWindowClass(hWnd);
                if (IsIgnoredShellWindow(hWnd, title, cls))
                    return true;
                RECT r;
                if (!GetWindowRect(hWnd, out r) || (r.Right - r.Left) < 40 || (r.Bottom - r.Top) < 40)
                    return true;
                fallback = hWnd;
                return false; // stop at top-most Z-order match
            }, IntPtr.Zero);

            return fallback != IntPtr.Zero ? fallback : fg;
        }

        private static string ResolveWindowProcessBaseName(IntPtr hwnd, ref uint pid)
        {
            if (hwnd == IntPtr.Zero) return "";
            if (pid == 0) GetWindowThreadProcessId(hwnd, out pid);
            string proc = GetProcessBaseName(pid);
            if (!string.Equals(proc, "ApplicationFrameHost", StringComparison.OrdinalIgnoreCase))
                return proc;

            // Resolve hosted UWP / Store app process inside ApplicationFrameHost
            uint hostedPid = 0;
            string hostedName = "";
            uint hostPid = pid;
            EnumChildWindows(hwnd, delegate(IntPtr child, IntPtr lParam)
            {
                uint cpid;
                GetWindowThreadProcessId(child, out cpid);
                if (cpid != 0 && cpid != hostPid && !IsFreedivePid(cpid))
                {
                    string cname = GetProcessBaseName(cpid);
                    if (!string.IsNullOrEmpty(cname) &&
                        !string.Equals(cname, "ApplicationFrameHost", StringComparison.OrdinalIgnoreCase))
                    {
                        hostedPid = cpid;
                        hostedName = cname;
                        return false;
                    }
                }
                return true;
            }, IntPtr.Zero);

            if (hostedPid != 0 && !string.IsNullOrEmpty(hostedName))
            {
                pid = hostedPid;
                return hostedName;
            }
            return proc;
        }

        private static readonly AutomationProperty OptionalIsDialogProperty = LookupOptionalProperty(30174);

        private static AutomationProperty LookupOptionalProperty(int propId)
        {
            try
            {
                return AutomationProperty.LookupById(propId);
            }
            catch
            {
                return null;
            }
        }

        private static bool IsDialogElement(AutomationElement el, ControlType ct, string className)
        {
            if (!string.IsNullOrEmpty(className) && string.Equals(className, "#32770", StringComparison.Ordinal))
                return true;
            if (el == null) return false;
            if (OptionalIsDialogProperty != null)
            {
                try
                {
                    object val = el.GetCurrentPropertyValue(OptionalIsDialogProperty, true);
                    if (val is bool && (bool)val) return true;
                }
                catch { }
            }
            if (ct == ControlType.Window)
            {
                try
                {
                    object wpObj;
                    if (el.TryGetCurrentPattern(WindowPattern.Pattern, out wpObj) && wpObj != null)
                    {
                        if (((WindowPattern)wpObj).Current.IsModal)
                            return true;
                    }
                }
                catch { }
            }
            return false;
        }

        private static string DetectContainerLayer(AutomationElement el, ControlType ct, string className)
        {
            if (ct == ControlType.Menu || ct == ControlType.MenuBar || string.Equals(className, "#32768", StringComparison.Ordinal))
                return "menu";
            if (ct == ControlType.ToolTip ||
                (!string.IsNullOrEmpty(className) &&
                 (className.IndexOf("Popup", StringComparison.OrdinalIgnoreCase) >= 0 ||
                  className.IndexOf("Flyout", StringComparison.OrdinalIgnoreCase) >= 0)))
                return "popover";
            if (IsDialogElement(el, ct, className))
                return "dialog";
            return "";
        }

        private static string ReadDialogContextForElement(AutomationElement el, string fallbackWinTitle)
        {
            if (el == null) return fallbackWinTitle ?? "";
            try
            {
                TreeWalker walker = TreeWalker.ControlViewWalker;
                AutomationElement cur = el;
                for (int hop = 0; hop < 6 && cur != null; hop++)
                {
                    if (Automation.Compare(cur, AutomationElement.RootElement)) break;
                    ControlType ct = null;
                    string cls = "";
                    try { ct = cur.Current.ControlType; } catch { }
                    try { cls = cur.Current.ClassName ?? ""; } catch { }
                    if (IsDialogElement(cur, ct, cls))
                    {
                        string dlgTitle = "";
                        try { dlgTitle = (cur.Current.Name ?? "").Trim(); } catch { }
                        var sb = new StringBuilder();
                        if (!string.IsNullOrEmpty(dlgTitle)) sb.Append(dlgTitle);
                        try
                        {
                            AutomationElementCollection texts = cur.FindAll(
                                TreeScope.Children,
                                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text));
                            if (texts != null)
                            {
                                for (int i = 0; i < texts.Count && i < 3; i++)
                                {
                                    string t = (texts[i].Current.Name ?? "").Trim();
                                    if (!string.IsNullOrEmpty(t) && !string.Equals(t, dlgTitle, StringComparison.OrdinalIgnoreCase))
                                    {
                                        if (sb.Length > 0) sb.Append(" — ");
                                        sb.Append(t);
                                    }
                                }
                            }
                        }
                        catch { }
                        string combined = sb.ToString().Trim();
                        if (!string.IsNullOrEmpty(combined))
                            return combined.Length > 200 ? combined.Substring(0, 200) : combined;
                    }
                    cur = walker.GetParent(cur);
                }
            }
            catch { }
            return fallbackWinTitle ?? "";
        }

        private static string MapControlRole(ControlType ct)
        {
            if (ct == null) return "element";
            if (ct == ControlType.Edit) return "field";
            if (ct == ControlType.Document) return "document";
            if (ct == ControlType.ComboBox) return "combobox";
            if (ct == ControlType.Button || ct == ControlType.SplitButton) return "button";
            if (ct == ControlType.CheckBox) return "checkbox";
            if (ct == ControlType.RadioButton) return "radiobutton";
            if (ct == ControlType.Hyperlink) return "link";
            if (ct == ControlType.MenuItem) return "menuitem";
            if (ct == ControlType.TabItem) return "tab";
            if (ct == ControlType.ListItem || ct == ControlType.TreeItem) return "listitem";
            if (ct == ControlType.DataItem) return "cell";
            if (ct == ControlType.Slider || ct == ControlType.Spinner) return "slider";
            if (ct == ControlType.Text) return "text";
            if (ct == ControlType.Window) return "window";

            string prog = ct.ProgrammaticName ?? "";
            int dot = prog.LastIndexOf('.');
            if (dot >= 0 && dot + 1 < prog.Length)
                prog = prog.Substring(dot + 1);
            return string.IsNullOrEmpty(prog) ? "element" : prog.ToLowerInvariant();
        }

        private static bool IsActionableControl(ControlType ct)
        {
            if (ct == null) return false;
            return ct == ControlType.Button ||
                   ct == ControlType.SplitButton ||
                   ct == ControlType.Edit ||
                   ct == ControlType.ComboBox ||
                   ct == ControlType.CheckBox ||
                   ct == ControlType.RadioButton ||
                   ct == ControlType.Hyperlink ||
                   ct == ControlType.MenuItem ||
                   ct == ControlType.TabItem ||
                   ct == ControlType.ListItem ||
                   ct == ControlType.DataItem ||
                   ct == ControlType.TreeItem;
        }

        private static bool TryUnpackRect(System.Windows.Rect r, out int x, out int y, out int w, out int h)
        {
            x = 0; y = 0; w = 0; h = 0;
            if (r.IsEmpty) return false;
            if (double.IsNaN(r.X) || double.IsInfinity(r.X) ||
                double.IsNaN(r.Y) || double.IsInfinity(r.Y) ||
                double.IsNaN(r.Width) || double.IsInfinity(r.Width) ||
                double.IsNaN(r.Height) || double.IsInfinity(r.Height))
            {
                return false;
            }
            x = (int)Math.Round(r.X);
            y = (int)Math.Round(r.Y);
            w = (int)Math.Round(r.Width);
            h = (int)Math.Round(r.Height);
            return w >= 0 && h >= 0;
        }

        // ------------------------------------------------------------------
        // 1. op="state"
        // ------------------------------------------------------------------
        private static JsonObj HandleState(string id, Dictionary<string, object> req)
        {
            string afterCmd = GetString(req, "after_cmd", "");
            IntPtr fg = GetRealForegroundWindow();
            uint pid = 0;
            string winTitle = "";
            string procName = "";

            if (fg != IntPtr.Zero)
            {
                GetWindowThreadProcessId(fg, out pid);
                if (IsFreedivePid(pid))
                {
                    fg = IntPtr.Zero;
                    pid = 0;
                }
                else
                {
                    winTitle = GetWindowTitle(fg);
                    procName = ResolveWindowProcessBaseName(fg, ref pid);
                }
            }

            string frontmostApp;
            if (string.Equals(procName, "ApplicationFrameHost", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(winTitle))
            {
                frontmostApp = winTitle;
            }
            else if (!string.IsNullOrEmpty(winTitle) && !string.IsNullOrEmpty(procName))
            {
                if (winTitle.IndexOf(procName, StringComparison.OrdinalIgnoreCase) >= 0)
                    frontmostApp = winTitle;
                else
                    frontmostApp = winTitle + " (" + procName + ")";
            }
            else if (!string.IsNullOrEmpty(winTitle))
            {
                frontmostApp = winTitle;
            }
            else
            {
                frontmostApp = procName;
            }

            JsonObj res = MakeOk(id)
                .Add("frontmost_app", frontmostApp ?? "")
                .Add("frontmost_pid", (int)pid);

            // Query FocusedElement on a bounded helper so an unresponsive foreground window never stalls op="state"
            JsonObj axFocusResult = null;
            List<object> focusedSecureRect = null;
            var focusDone = new ManualResetEvent(false);
            string capturedWinTitle = winTitle ?? "";
            string capturedAfterCmd = afterCmd ?? "";
            ThreadPool.QueueUserWorkItem(delegate(object stateObj)
            {
                try
                {
                    AutomationElement focused = AutomationElement.FocusedElement;
                    if (focused != null)
                    {
                        uint fPid = (uint)focused.Current.ProcessId;
                        if (!IsFreedivePid(fPid))
                        {
                            ControlType ct = focused.Current.ControlType;
                            bool isPwd = false;
                            try { isPwd = focused.Current.IsPassword; } catch { }
                            if (isPwd)
                            {
                                int sx, sy, swRect, shRect;
                                if (TryUnpackRect(focused.Current.BoundingRectangle, out sx, out sy, out swRect, out shRect) && swRect > 1 && shRect > 1)
                                {
                                    focusedSecureRect = new List<object>(1) { new List<object>(4) { sx, sy, swRect, shRect } };
                                }
                            }
                            string role = MapControlRole(ct);
                            string name = isPwd ? "Password" : (focused.Current.Name ?? "");
                            string ctx = ReadDialogContextForElement(focused, capturedWinTitle);
                            axFocusResult = new JsonObj()
                                .Add("role", role)
                                .Add("title", name)
                                .Add("context", ctx)
                                .Add("after_cmd", capturedAfterCmd);
                        }
                    }
                }
                catch { }
                finally
                {
                    try { focusDone.Set(); } catch { }
                }
            });

            if (focusDone.WaitOne(120))
            {
                if (axFocusResult != null)
                    res.Add("ax_focus", axFocusResult);
                if (focusedSecureRect != null)
                    res.Add("secure_rects", focusedSecureRect);
            }

            return res;
        }

        // ------------------------------------------------------------------
        // 2. op="element_at"
        // ------------------------------------------------------------------
        private static string ReadElementValueSafe(AutomationElement el)
        {
            if (el == null) return "";
            try
            {
                if (el.Current.IsPassword) return "";
            }
            catch { }

            try
            {
                object vpObj;
                if (el.TryGetCurrentPattern(ValuePattern.Pattern, out vpObj) && vpObj != null)
                {
                    string v = ((ValuePattern)vpObj).Current.Value ?? "";
                    return v.Length > 400 ? v.Substring(0, 400) : v;
                }
            }
            catch { }

            try
            {
                object rvObj;
                if (el.TryGetCurrentPattern(RangeValuePattern.Pattern, out rvObj) && rvObj != null)
                {
                    return ((RangeValuePattern)rvObj).Current.Value.ToString(CultureInfo.InvariantCulture);
                }
            }
            catch { }

            return "";
        }

        private static List<object> QueryElementChainAt(double x, double y, int depth)
        {
            var chain = new List<object>();
            if (depth < 0) depth = 0;
            if (depth > 16) depth = 16;

            try
            {
                AutomationElement root = AutomationElement.RootElement;
                AutomationElement cur = AutomationElement.FromPoint(new System.Windows.Point(x, y));
                if (cur != null && IsFreedivePid((uint)cur.Current.ProcessId))
                {
                    IntPtr under = FindDeepestWindowAtPoint((int)Math.Round(x), (int)Math.Round(y));
                    cur = under != IntPtr.Zero ? AutomationElement.FromHandle(under) : null;
                }
                TreeWalker walker = TreeWalker.ControlViewWalker;

                int steps = 0;
                while (cur != null && steps <= depth)
                {
                    if (steps > 0 && Automation.Compare(cur, root))
                        break;

                    string role = "element";
                    string title = "";
                    string desc = "";
                    string val = "";
                    bool isPwd = false;
                    int rx = 0, ry = 0, rw = 0, rh = 0;

                    try { isPwd = cur.Current.IsPassword; } catch { }
                    try { role = MapControlRole(cur.Current.ControlType); } catch { }
                    try { title = isPwd ? "Password" : (cur.Current.Name ?? ""); } catch { }
                    try { desc = isPwd ? "" : (cur.Current.HelpText ?? ""); } catch { }
                    val = isPwd ? "" : ReadElementValueSafe(cur);
                    try { TryUnpackRect(cur.Current.BoundingRectangle, out rx, out ry, out rw, out rh); } catch { }

                    var node = new JsonObj()
                        .Add("role", role)
                        .Add("title", title)
                        .Add("description", desc)
                        .Add("value", val)
                        .Add("x", rx)
                        .Add("y", ry)
                        .Add("w", rw)
                        .Add("h", rh);
                    chain.Add(node);

                    if (steps == depth || Automation.Compare(cur, root))
                        break;

                    AutomationElement parent = null;
                    try { parent = walker.GetParent(cur); } catch { }
                    cur = parent;
                    steps++;
                }
            }
            catch { }

            if (chain.Count == 0)
            {
                // Fast Win32 HWND fallback if UIA provider failed at point
                IntPtr hwnd = FindDeepestWindowAtPoint((int)Math.Round(x), (int)Math.Round(y));
                if (hwnd != IntPtr.Zero)
                {
                    RECT wr;
                    int wx = 0, wy = 0, ww = 0, wh = 0;
                    if (GetWindowRect(hwnd, out wr))
                    {
                        wx = wr.Left;
                        wy = wr.Top;
                        ww = Math.Max(0, wr.Right - wr.Left);
                        wh = Math.Max(0, wr.Bottom - wr.Top);
                    }
                    chain.Add(new JsonObj()
                        .Add("role", GetWindowClass(hwnd).ToLowerInvariant())
                        .Add("title", GetWindowTitle(hwnd))
                        .Add("description", "")
                        .Add("value", "")
                        .Add("x", wx)
                        .Add("y", wy)
                        .Add("w", ww)
                        .Add("h", wh));
                }
            }

            return chain;
        }

        private static JsonObj HandleElementAt(string id, Dictionary<string, object> req)
        {
            double x = GetDouble(req, "x", 0.0);
            double y = GetDouble(req, "y", 0.0);
            int depth = GetInt(req, "depth", 4);
            List<object> chain = QueryElementChainAt(x, y, depth);
            return MakeOk(id).Add("chain", chain);
        }

        // ------------------------------------------------------------------
        // 3. op="ax_query" (<120ms strict budget via CacheRequest BFS)
        // ------------------------------------------------------------------
        private struct BfsEntry
        {
            public AutomationElement Element;
            public int Depth;
            public string Layer;
            public string DialogText;
            public string AncestorName;
        }

        private static bool IsCompositeContentChildClass(string ccls)
        {
            if (string.IsNullOrEmpty(ccls)) return false;
            return ccls.IndexOf("Chrome_RenderWidgetHostHWND", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   ccls.IndexOf("Windows.UI.Core.CoreWindow", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   ccls.IndexOf("DesktopWindowXamlSource", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   ccls.IndexOf("DesktopChildSiteBridge", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static JsonObj HandleAxQuery(string id)
        {
            Stopwatch sw = Stopwatch.StartNew();
            var windowsList = new List<object>();
            var layerElementsList = new List<object>();
            var normalElementsList = new List<object>();
            var secureRectsList = new List<object>();

            IntPtr fg = GetRealForegroundWindow();
            if (fg == IntPtr.Zero || !IsWindow(fg) || IsFreediveWindow(fg))
            {
                return MakeOk(id)
                    .Add("windows", windowsList)
                    .Add("elements", normalElementsList)
                    .Add("secure_rects", secureRectsList);
            }

            RECT wr;
            int winX = 0, winY = 0, winW = 0, winH = 0;
            if (GetWindowRect(fg, out wr))
            {
                winX = wr.Left;
                winY = wr.Top;
                winW = Math.Max(0, wr.Right - wr.Left);
                winH = Math.Max(0, wr.Bottom - wr.Top);
                var rectArr = new List<object>(4) { winX, winY, winW, winH };
                windowsList.Add(rectArr);
            }

            const int MaxActionable = 96;
            const int MaxVisited = 2400;
            const int MaxDepth = 28;

            // Detect Chromium / Electron / CEF render widget child (Spotify, Chrome, Edge, VS Code, Discord)
            // so we wake up lazy Chromium accessibility and jump straight into the web DOM root!
            IntPtr renderChildHwnd = IntPtr.Zero;
            try
            {
                EnumChildWindows(fg, delegate(IntPtr ch, IntPtr lp)
                {
                    if (!IsWindowVisible(ch)) return true;
                    string ccls = GetWindowClass(ch);
                    if (IsCompositeContentChildClass(ccls))
                    {
                        renderChildHwnd = ch;
                        return false;
                    }
                    return true;
                }, IntPtr.Zero);

                if (renderChildHwnd != IntPtr.Zero)
                {
                    RECT rrc;
                    if (GetWindowRect(renderChildHwnd, out rrc) && (rrc.Right - rrc.Left) > 40 && (rrc.Bottom - rrc.Top) > 40)
                    {
                        double probeX = rrc.Left + (rrc.Right - rrc.Left) * 0.5;
                        double probeY = rrc.Top + (rrc.Bottom - rrc.Top) * 0.32;
                        try { AutomationElement.FromPoint(new System.Windows.Point(probeX, probeY)); } catch { }
                    }
                }
            }
            catch { }

            long TimeBudgetMs = renderChildHwnd != IntPtr.Zero ? 225 : 95;

            try
            {
                var cacheReq = new CacheRequest();
                cacheReq.Add(AutomationElement.ControlTypeProperty);
                cacheReq.Add(AutomationElement.NameProperty);
                cacheReq.Add(AutomationElement.BoundingRectangleProperty);
                cacheReq.Add(AutomationElement.IsEnabledProperty);
                cacheReq.Add(AutomationElement.IsOffscreenProperty);
                cacheReq.Add(AutomationElement.IsPasswordProperty);
                cacheReq.Add(AutomationElement.AutomationIdProperty);
                cacheReq.Add(AutomationElement.HelpTextProperty);
                cacheReq.Add(AutomationElement.ClassNameProperty);
                cacheReq.TreeFilter = Automation.ControlViewCondition;
                cacheReq.TreeScope = TreeScope.Element;

                using (cacheReq.Activate())
                {
                    AutomationElement rootEl = AutomationElement.FromHandle(fg);
                    if (rootEl != null)
                    {
                        string rootCls = GetWindowClass(fg);
                        string rootTitle = GetWindowTitle(fg);
                        string rootLayer = DetectContainerLayer(rootEl, ControlType.Window, rootCls);
                        string rootDialog = rootLayer == "dialog" ? rootTitle : "";

                        var queue = new Queue<BfsEntry>(256);
                        if (renderChildHwnd != IntPtr.Zero)
                        {
                            try
                            {
                                AutomationElement renderEl = AutomationElement.FromHandle(renderChildHwnd);
                                if (renderEl != null)
                                {
                                    var renderEntry = new BfsEntry();
                                    renderEntry.Element = renderEl;
                                    renderEntry.Depth = 1;
                                    renderEntry.Layer = rootLayer;
                                    renderEntry.DialogText = rootDialog;
                                    renderEntry.AncestorName = rootTitle;
                                    queue.Enqueue(renderEntry);
                                }
                            }
                            catch { }
                        }
                        var rootEntry = new BfsEntry();
                        rootEntry.Element = rootEl;
                        rootEntry.Depth = 0;
                        rootEntry.Layer = rootLayer;
                        rootEntry.DialogText = rootDialog;
                        rootEntry.AncestorName = "";
                        queue.Enqueue(rootEntry);

                        int visited = 0;
                        while (queue.Count > 0 &&
                               (layerElementsList.Count + normalElementsList.Count) < MaxActionable &&
                               visited < MaxVisited &&
                               (visited == 0 || sw.ElapsedMilliseconds < TimeBudgetMs))
                        {
                            BfsEntry cur = queue.Dequeue();
                            if (cur.Depth >= MaxDepth) continue;

                            AutomationElementCollection kids = null;
                            try
                            {
                                kids = cur.Element.FindAll(TreeScope.Children, Condition.TrueCondition);
                            }
                            catch { continue; }

                            if (kids == null) continue;
                            int count = kids.Count;
                            for (int i = 0; i < count; i++)
                            {
                                if ((layerElementsList.Count + normalElementsList.Count) >= MaxActionable || visited >= MaxVisited)
                                {
                                    break;
                                }

                                visited++;
                                AutomationElement child = kids[i];
                                if (child == null) continue;

                                ControlType ct = null;
                                string name = "";
                                string autoId = "";
                                string helpTxt = "";
                                string clsName = "";
                                bool enabled = true;
                                bool offscreen = false;
                                bool isPwd = false;
                                int ex = 0, ey = 0, ew = 0, eh = 0;
                                bool hasRect = false;

                                try
                                {
                                    ct = child.Cached.ControlType;
                                    name = child.Cached.Name ?? "";
                                    autoId = child.Cached.AutomationId ?? "";
                                    helpTxt = child.Cached.HelpText ?? "";
                                    clsName = child.Cached.ClassName ?? "";
                                    enabled = child.Cached.IsEnabled;
                                    offscreen = child.Cached.IsOffscreen;
                                    isPwd = child.Cached.IsPassword;
                                    hasRect = TryUnpackRect(child.Cached.BoundingRectangle, out ex, out ey, out ew, out eh);
                                }
                                catch { continue; }

                                // Freefall v0.3.0 privacy rule: never list password fields or anything under them;
                                // report their bounding rectangle separately so the frame pump blacks them out.
                                if (isPwd)
                                {
                                    if (!offscreen && hasRect && ew > 1 && eh > 1)
                                    {
                                        secureRectsList.Add(new List<object>(4) { ex, ey, ew, eh });
                                    }
                                    continue;
                                }

                                string childLayer = cur.Layer;
                                string childDialog = cur.DialogText;
                                string detectedLayer = DetectContainerLayer(child, ct, clsName);
                                if (!string.IsNullOrEmpty(detectedLayer))
                                {
                                    childLayer = detectedLayer;
                                    if (detectedLayer == "dialog" && !string.IsNullOrEmpty(name))
                                    {
                                        childDialog = name;
                                    }
                                }

                                if (!offscreen && hasRect && ew > 1 && eh > 1 && IsActionableControl(ct))
                                {
                                    var elObj = new JsonObj()
                                        .Add("role", MapControlRole(ct))
                                        .Add("title", name)
                                        .Add("x", ex)
                                        .Add("y", ey)
                                        .Add("w", ew)
                                        .Add("h", eh)
                                        .Add("enabled", enabled);

                                    if (!string.IsNullOrEmpty(autoId)) elObj.Add("id", autoId);
                                    if (!string.IsNullOrEmpty(helpTxt)) elObj.Add("help", helpTxt);
                                    if (string.IsNullOrEmpty(name) && !string.IsNullOrEmpty(cur.AncestorName))
                                        elObj.Add("ancestor", cur.AncestorName);
                                    if (!string.IsNullOrEmpty(childLayer)) elObj.Add("layer", childLayer);
                                    if (!string.IsNullOrEmpty(childDialog)) elObj.Add("dialog", childDialog);

                                    if (ct == ControlType.Edit || ct == ControlType.ComboBox)
                                    {
                                        string plainVal = ReadElementValueSafe(child);
                                        if (!string.IsNullOrEmpty(plainVal))
                                            elObj.Add("value", plainVal.Length > 160 ? plainVal.Substring(0, 160) : plainVal);
                                    }

                                    if (!string.IsNullOrEmpty(childLayer))
                                        layerElementsList.Add(elObj);
                                    else
                                        normalElementsList.Add(elObj);
                                }

                                // Expand container nodes (and menus/lists/tabs) within budget
                                if (cur.Depth + 1 < MaxDepth && !offscreen)
                                {
                                    var next = new BfsEntry();
                                    next.Element = child;
                                    next.Depth = cur.Depth + 1;
                                    next.Layer = childLayer;
                                    next.DialogText = childDialog;
                                    next.AncestorName = (!string.IsNullOrEmpty(name) && ct != ControlType.Window)
                                        ? name
                                        : cur.AncestorName;
                                    queue.Enqueue(next);
                                }
                            }
                        }
                    }
                }
            }
            catch { }

            // Freefall v0.3.0: open menus, popovers, and dialogs are listed first!
            var elementsList = new List<object>(layerElementsList.Count + normalElementsList.Count);
            for (int i = 0; i < layerElementsList.Count; i++) elementsList.Add(layerElementsList[i]);
            for (int i = 0; i < normalElementsList.Count; i++) elementsList.Add(normalElementsList[i]);

            return MakeOk(id)
                .Add("windows", windowsList)
                .Add("elements", elementsList)
                .Add("secure_rects", secureRectsList)
                .Add("elapsed_ms", (int)sw.ElapsedMilliseconds);
        }

        // ------------------------------------------------------------------
        // 3b. op="ax_act" (Live #N Element Re-Read, Password Guard & Direct UIA Invoke)
        // ------------------------------------------------------------------
        private static string NormalizeSimpleAxRole(string rawRole)
        {
            if (string.IsNullOrEmpty(rawRole)) return "";
            string r = rawRole.Trim().ToLowerInvariant();
            if (r.StartsWith("ax", StringComparison.Ordinal)) r = r.Substring(2);
            if (r == "textfield" || r == "textarea" || r == "searchfield" || r == "edit") return "field";
            if (r == "row") return "listitem";
            if (r == "statictext") return "text";
            return r;
        }

        private static bool RolesCompatible(string expectedNorm, ControlType actualCt)
        {
            if (string.IsNullOrEmpty(expectedNorm)) return true;
            string actual = MapControlRole(actualCt);
            if (string.Equals(expectedNorm, actual, StringComparison.OrdinalIgnoreCase)) return true;
            if (expectedNorm == "field" && (actual == "field" || actual == "document" || actual == "combobox")) return true;
            if (expectedNorm == "listitem" && (actual == "listitem" || actual == "cell" || actual == "button")) return true;
            return false;
        }

        private static AutomationElement ResolveLiveAxElement(
            double expCx,
            double expCy,
            string expRoleNorm,
            string expTitle,
            string expAutoId,
            out bool hitPassword)
        {
            hitPassword = false;
            TreeWalker walker = TreeWalker.ControlViewWalker;

            // Step 1: Fast hit-test at expected center (plus up to 3 ancestor hops)
            try
            {
                AutomationElement hit = AutomationElement.FromPoint(new System.Windows.Point(expCx, expCy));
                if (hit != null && !IsFreedivePid((uint)hit.Current.ProcessId))
                {
                    AutomationElement cur = hit;
                    AutomationElement fallbackAtPoint = null;
                    for (int hop = 0; hop < 4 && cur != null; hop++)
                    {
                        bool isPwd = false;
                        try { isPwd = cur.Current.IsPassword; } catch { }
                        if (isPwd)
                        {
                            hitPassword = true;
                            return null;
                        }
                        ControlType ct = null;
                        string nm = "";
                        string aid = "";
                        try
                        {
                            ct = cur.Current.ControlType;
                            nm = (cur.Current.Name ?? "").Trim();
                            aid = (cur.Current.AutomationId ?? "").Trim();
                        }
                        catch { break; }

                        if (fallbackAtPoint == null && IsActionableControl(ct))
                            fallbackAtPoint = cur;

                        bool idMatch = !string.IsNullOrEmpty(expAutoId) &&
                                       string.Equals(aid, expAutoId, StringComparison.OrdinalIgnoreCase);
                        bool titleMatch = !string.IsNullOrEmpty(expTitle) &&
                                          (string.Equals(nm, expTitle, StringComparison.OrdinalIgnoreCase) ||
                                           nm.IndexOf(expTitle, StringComparison.OrdinalIgnoreCase) >= 0 ||
                                           expTitle.IndexOf(nm, StringComparison.OrdinalIgnoreCase) >= 0 && nm.Length >= 3);
                        if (idMatch || (titleMatch && RolesCompatible(expRoleNorm, ct)))
                        {
                            return cur;
                        }
                        if (string.IsNullOrEmpty(expAutoId) && string.IsNullOrEmpty(expTitle) && RolesCompatible(expRoleNorm, ct))
                        {
                            return cur;
                        }
                        AutomationElement parent = null;
                        try { parent = walker.GetParent(cur); } catch { }
                        if (parent == null || Automation.Compare(parent, AutomationElement.RootElement))
                            break;
                        cur = parent;
                    }
                    if (string.IsNullOrEmpty(expTitle) && string.IsNullOrEmpty(expAutoId) && fallbackAtPoint != null)
                        return fallbackAtPoint;
                }
            }
            catch { }

            // Step 2: Bounded foreground window re-scan if the element scrolled or shifted
            if (string.IsNullOrEmpty(expTitle) && string.IsNullOrEmpty(expAutoId))
                return null;

            IntPtr fg = GetRealForegroundWindow();
            if (fg == IntPtr.Zero || !IsWindow(fg) || IsFreediveWindow(fg))
                return null;

            Stopwatch sw = Stopwatch.StartNew();
            AutomationElement bestEl = null;
            double bestScore = -1e9;
            try
            {
                var cacheReq = new CacheRequest();
                cacheReq.Add(AutomationElement.ControlTypeProperty);
                cacheReq.Add(AutomationElement.NameProperty);
                cacheReq.Add(AutomationElement.AutomationIdProperty);
                cacheReq.Add(AutomationElement.BoundingRectangleProperty);
                cacheReq.Add(AutomationElement.IsOffscreenProperty);
                cacheReq.Add(AutomationElement.IsPasswordProperty);
                cacheReq.TreeFilter = Automation.ControlViewCondition;
                cacheReq.TreeScope = TreeScope.Element;

                using (cacheReq.Activate())
                {
                    var q = new Queue<BfsEntry>(128);
                    IntPtr renderChild = IntPtr.Zero;
                    EnumChildWindows(fg, delegate(IntPtr ch, IntPtr lp)
                    {
                        if (!IsWindowVisible(ch)) return true;
                        string ccls = GetWindowClass(ch);
                        if (IsCompositeContentChildClass(ccls))
                        {
                            renderChild = ch;
                            return false;
                        }
                        return true;
                    }, IntPtr.Zero);

                    if (renderChild != IntPtr.Zero)
                    {
                        try
                        {
                            AutomationElement rel = AutomationElement.FromHandle(renderChild);
                            if (rel != null)
                            {
                                var re = new BfsEntry();
                                re.Element = rel;
                                re.Depth = 1;
                                q.Enqueue(re);
                            }
                        }
                        catch { }
                    }
                    AutomationElement rootEl = AutomationElement.FromHandle(fg);
                    if (rootEl != null)
                    {
                        var rootE = new BfsEntry();
                        rootE.Element = rootEl;
                        rootE.Depth = 0;
                        q.Enqueue(rootE);
                    }

                    int visited = 0;
                    while (q.Count > 0 && visited < 1200 && sw.ElapsedMilliseconds < 95)
                    {
                        BfsEntry cur = q.Dequeue();
                        if (cur.Depth >= 24) continue;
                        AutomationElementCollection kids = null;
                        try { kids = cur.Element.FindAll(TreeScope.Children, Condition.TrueCondition); }
                        catch { continue; }
                        if (kids == null) continue;
                        int cnt = kids.Count;
                        for (int i = 0; i < cnt && visited < 1200; i++)
                        {
                            visited++;
                            AutomationElement ch = kids[i];
                            if (ch == null) continue;
                            ControlType ct;
                            string nm, aid;
                            bool off, pwd;
                            int rx, ry, rw, rh;
                            bool hasR;
                            try
                            {
                                ct = ch.Cached.ControlType;
                                nm = (ch.Cached.Name ?? "").Trim();
                                aid = (ch.Cached.AutomationId ?? "").Trim();
                                off = ch.Cached.IsOffscreen;
                                pwd = ch.Cached.IsPassword;
                                hasR = TryUnpackRect(ch.Cached.BoundingRectangle, out rx, out ry, out rw, out rh);
                            }
                            catch { continue; }
                            if (pwd || off) continue;

                            if (hasR && rw > 1 && rh > 1 && IsActionableControl(ct))
                            {
                                bool idOk = !string.IsNullOrEmpty(expAutoId) &&
                                            string.Equals(aid, expAutoId, StringComparison.OrdinalIgnoreCase);
                                bool exactTitle = !string.IsNullOrEmpty(expTitle) &&
                                                  string.Equals(nm, expTitle, StringComparison.OrdinalIgnoreCase);
                                bool subTitle = !exactTitle && !string.IsNullOrEmpty(expTitle) && expTitle.Length >= 3 &&
                                                nm.IndexOf(expTitle, StringComparison.OrdinalIgnoreCase) >= 0;
                                if (idOk || exactTitle || subTitle)
                                {
                                    double cx = rx + rw * 0.5;
                                    double cy = ry + rh * 0.5;
                                    double dist = Math.Sqrt((cx - expCx) * (cx - expCx) + (cy - expCy) * (cy - expCy));
                                    if (dist <= 640.0)
                                    {
                                        double sc = (idOk ? 300.0 : 0.0) +
                                                    (exactTitle ? 220.0 : (subTitle ? 120.0 : 0.0)) +
                                                    (RolesCompatible(expRoleNorm, ct) ? 80.0 : -40.0) -
                                                    dist * 0.35;
                                        if (sc > bestScore)
                                        {
                                            bestScore = sc;
                                            bestEl = ch;
                                        }
                                    }
                                }
                            }
                            if (cur.Depth + 1 < 24)
                            {
                                var nx = new BfsEntry();
                                nx.Element = ch;
                                nx.Depth = cur.Depth + 1;
                                q.Enqueue(nx);
                            }
                        }
                    }
                }
            }
            catch { }

            return bestEl;
        }

        private static JsonObj HandleAxAct(string id, Dictionary<string, object> req)
        {
            double expX = GetDouble(req, "x", 0.0);
            double expY = GetDouble(req, "y", 0.0);
            double expW = Math.Max(2.0, GetDouble(req, "w", 20.0));
            double expH = Math.Max(2.0, GetDouble(req, "h", 20.0));
            string expRoleNorm = NormalizeSimpleAxRole(GetString(req, "role", ""));
            string expTitle = (GetString(req, "title", "") ?? "").Trim();
            string expAutoId = (GetString(req, "auto_id", "") ?? "").Trim();
            string action = (GetString(req, "action", "locate") ?? "locate").Trim().ToLowerInvariant();
            string mode = (GetString(req, "mode", "drive") ?? "drive").Trim().ToLowerInvariant();
            string text = GetString(req, "text", "");
            bool axOnly = GetBool(req, "ax_only", false);

            double expCx = expX + expW * 0.5;
            double expCy = expY + expH * 0.5;

            bool hitPassword;
            AutomationElement liveEl = ResolveLiveAxElement(expCx, expCy, expRoleNorm, expTitle, expAutoId, out hitPassword);
            if (hitPassword)
            {
                return MakeError(id, "off_target_element");
            }

            int rx = (int)Math.Round(expX);
            int ry = (int)Math.Round(expY);
            int rw = (int)Math.Round(expW);
            int rh = (int)Math.Round(expH);
            bool foundLive = false;

            if (liveEl != null)
            {
                bool isPwd = false;
                try { isPwd = liveEl.Current.IsPassword; } catch { }
                if (isPwd)
                {
                    return MakeError(id, "off_target_element");
                }
                int lx, ly, lw, lh;
                try
                {
                    if (TryUnpackRect(liveEl.Current.BoundingRectangle, out lx, out ly, out lw, out lh) && lw > 1 && lh > 1)
                    {
                        rx = lx; ry = ly; rw = lw; rh = lh;
                        foundLive = true;
                    }
                }
                catch { }
            }

            double rcx = rx + rw * 0.5;
            double rcy = ry + rh * 0.5;

            if (action == "locate" || mode == "guide" || mode == "dry-run")
            {
                return MakeAxActReply(id, foundLive, false, "locate", rx, ry, rw, rh, rcx, rcy);
            }

            if (action == "focus")
            {
                if (liveEl != null)
                {
                    try
                    {
                        liveEl.SetFocus();
                        return MakeAxActReply(id, foundLive, true, "uia_focus", rx, ry, rw, rh, rcx, rcy);
                    }
                    catch { }
                }
                if (axOnly)
                {
                    return MakeError(id, "ax_focus_failed");
                }
                return MakeAxActReply(id, foundLive, false, "fallback_coord", rx, ry, rw, rh, rcx, rcy);
            }

            if (mode == "drive")
            {
                if (axOnly && liveEl == null)
                {
                    return MakeError(id, "ax_focus_failed");
                }
                if (axOnly && action == "set_value" && liveEl != null)
                {
                    try
                    {
                        liveEl.SetFocus();
                        return MakeAxActReply(id, foundLive, false, "uia_focused_for_drive", rx, ry, rw, rh, rcx, rcy);
                    }
                    catch
                    {
                        return MakeError(id, "ax_focus_failed");
                    }
                }
                return MakeAxActReply(id, foundLive, false, "drive_coord", rx, ry, rw, rh, rcx, rcy);
            }

            // Background mode direct execution (zero cursor movement)
            if (action == "press")
            {
                if (liveEl != null)
                {
                    try
                    {
                        object pat;
                        if (liveEl.TryGetCurrentPattern(InvokePattern.Pattern, out pat) && pat != null)
                        {
                            ((InvokePattern)pat).Invoke();
                            return MakeAxActReply(id, foundLive, true, "uia_invoke", rx, ry, rw, rh, rcx, rcy);
                        }
                        if (liveEl.TryGetCurrentPattern(TogglePattern.Pattern, out pat) && pat != null)
                        {
                            ((TogglePattern)pat).Toggle();
                            return MakeAxActReply(id, foundLive, true, "uia_toggle", rx, ry, rw, rh, rcx, rcy);
                        }
                        if (liveEl.TryGetCurrentPattern(SelectionItemPattern.Pattern, out pat) && pat != null)
                        {
                            ((SelectionItemPattern)pat).Select();
                            return MakeAxActReply(id, foundLive, true, "uia_select", rx, ry, rw, rh, rcx, rcy);
                        }
                        if (liveEl.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out pat) && pat != null)
                        {
                            ((ExpandCollapsePattern)pat).Expand();
                            return MakeAxActReply(id, foundLive, true, "uia_expand", rx, ry, rw, rh, rcx, rcy);
                        }
                    }
                    catch { }
                }
                if (axOnly)
                {
                    return MakeError(id, "ax_focus_failed");
                }
                var clickReq = new Dictionary<string, object>();
                clickReq["x"] = rcx;
                clickReq["y"] = rcy;
                clickReq["button"] = "left";
                clickReq["count"] = 1;
                HandleBgClick(id, clickReq);
                return MakeAxActReply(id, foundLive, true, "bg_click_fallback", rx, ry, rw, rh, rcx, rcy);
            }

            if (action == "set_value")
            {
                if (liveEl != null)
                {
                    try { liveEl.SetFocus(); } catch { }
                    if (text.IndexOf('\n') < 0 && text.IndexOf('\r') < 0)
                    {
                        try
                        {
                            object vpObj;
                            if (liveEl.TryGetCurrentPattern(ValuePattern.Pattern, out vpObj) && vpObj != null)
                            {
                                var vp = (ValuePattern)vpObj;
                                if (!vp.Current.IsReadOnly)
                                {
                                    vp.SetValue(text);
                                    return MakeAxActReply(id, foundLive, true, "uia_value", rx, ry, rw, rh, rcx, rcy);
                                }
                            }
                        }
                        catch { }
                    }
                }
                if (axOnly)
                {
                    return MakeError(id, "ax_focus_failed");
                }
                var typeReq = new Dictionary<string, object>();
                typeReq["x"] = rcx;
                typeReq["y"] = rcy;
                typeReq["text"] = text;
                HandleBgType(id, typeReq);
                return MakeAxActReply(id, foundLive, true, "bg_type_fallback", rx, ry, rw, rh, rcx, rcy);
            }

            return MakeAxActReply(id, foundLive, false, "noop", rx, ry, rw, rh, rcx, rcy);
        }

        private static JsonObj MakeAxActReply(
            string id,
            bool foundLive,
            bool performed,
            string method,
            int rx,
            int ry,
            int rw,
            int rh,
            double rcx,
            double rcy)
        {
            return MakeOk(id)
                .Add("found", foundLive)
                .Add("performed", performed)
                .Add("method", method ?? "locate")
                .Add("x", rx)
                .Add("y", ry)
                .Add("w", rw)
                .Add("h", rh)
                .Add("cx", Math.Round(rcx, 1))
                .Add("cy", Math.Round(rcy, 1));
        }

        // ------------------------------------------------------------------
        // 4. op="bg_click" (Zero physical cursor movement!)
        // ------------------------------------------------------------------
        private static IntPtr MakeLParam(int loWord, int hiWord)
        {
            int packed = ((hiWord & 0xFFFF) << 16) | (loWord & 0xFFFF);
            return new IntPtr(packed);
        }

        private static bool PointInRect(int x, int y, RECT r)
        {
            return x >= r.Left && x < r.Right && y >= r.Top && y < r.Bottom;
        }

        private static IntPtr FindTopLevelNonFreediveAtPoint(int sx, int sy)
        {
            var pt = new POINT();
            pt.X = sx;
            pt.Y = sy;
            IntPtr hit = WindowFromPoint(pt);
            if (hit != IntPtr.Zero && !IsFreediveWindow(hit))
                return hit;

            IntPtr found = IntPtr.Zero;
            EnumWindows(delegate(IntPtr hWnd, IntPtr lParam)
            {
                if (!IsWindowVisible(hWnd) || IsIconic(hWnd) || IsWindowCloaked(hWnd))
                    return true;
                if (IsFreediveWindow(hWnd))
                    return true;
                RECT r;
                if (!GetWindowRect(hWnd, out r) || !PointInRect(sx, sy, r))
                    return true;
                string cls = GetWindowClass(hWnd);
                if (cls == "WorkerW" || cls == "Progman")
                    return true;
                found = hWnd;
                return false;
            }, IntPtr.Zero);

            return found;
        }

        private static IntPtr FindDeepestWindowAtPoint(int sx, int sy)
        {
            IntPtr cur = FindTopLevelNonFreediveAtPoint(sx, sy);
            if (cur == IntPtr.Zero) return IntPtr.Zero;

            // Step 1: Drill down via ChildWindowFromPointEx
            uint flags = CWP_SKIPINVISIBLE | CWP_SKIPDISABLED | CWP_SKIPTRANSPARENT;
            for (int guard = 0; guard < 24; guard++)
            {
                var clientPt = new POINT();
                clientPt.X = sx;
                clientPt.Y = sy;
                if (!ScreenToClient(cur, ref clientPt)) break;
                IntPtr child = ChildWindowFromPointEx(cur, clientPt, flags);
                if (child == IntPtr.Zero || child == cur)
                {
                    child = ChildWindowFromPointEx(cur, clientPt, CWP_SKIPINVISIBLE);
                }
                if (child == IntPtr.Zero || child == cur)
                    break;
                cur = child;
            }

            // Step 2: Check EnumChildWindows for smallest visible enabled child rect containing (sx, sy)
            // (handles overlapping Win32 groupbox siblings cleanly)
            IntPtr bestChild = cur;
            long bestArea = long.MaxValue;
            RECT curRect;
            if (GetWindowRect(cur, out curRect) && PointInRect(sx, sy, curRect))
            {
                bestArea = (long)Math.Max(1, curRect.Right - curRect.Left) * Math.Max(1, curRect.Bottom - curRect.Top);
            }

            EnumChildWindows(cur, delegate(IntPtr childHwnd, IntPtr lParam)
            {
                if (!IsWindowVisible(childHwnd) || !IsWindowEnabled(childHwnd))
                    return true;
                RECT cr;
                if (!GetWindowRect(childHwnd, out cr) || !PointInRect(sx, sy, cr))
                    return true;
                long w = Math.Max(1, cr.Right - cr.Left);
                long h = Math.Max(1, cr.Bottom - cr.Top);
                long area = w * h;
                if (area > 0 && area <= bestArea)
                {
                    bestArea = area;
                    bestChild = childHwnd;
                }
                return true;
            }, IntPtr.Zero);

            return bestChild;
        }

        private static string TryUiaSingleLeftAction(double x, double y)
        {
            try
            {
                AutomationElement el = AutomationElement.FromPoint(new System.Windows.Point(x, y));
                if (el == null) return null;
                uint pid = (uint)el.Current.ProcessId;
                if (IsFreedivePid(pid)) return null;

                TreeWalker walker = TreeWalker.ControlViewWalker;
                AutomationElement candidate = el;

                for (int hop = 0; hop < 3 && candidate != null; hop++)
                {
                    object pat;
                    if (candidate.TryGetCurrentPattern(InvokePattern.Pattern, out pat) && pat != null)
                    {
                        ((InvokePattern)pat).Invoke();
                        return "uia_invoke";
                    }
                    if (candidate.TryGetCurrentPattern(TogglePattern.Pattern, out pat) && pat != null)
                    {
                        ((TogglePattern)pat).Toggle();
                        return "uia_toggle";
                    }
                    if (candidate.TryGetCurrentPattern(SelectionItemPattern.Pattern, out pat) && pat != null)
                    {
                        ((SelectionItemPattern)pat).Select();
                        return "uia_select";
                    }
                    if (candidate.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out pat) && pat != null)
                    {
                        var ecp = (ExpandCollapsePattern)pat;
                        ExpandCollapseState st = ecp.Current.ExpandCollapseState;
                        if (st == ExpandCollapseState.Collapsed)
                            ecp.Expand();
                        else if (st == ExpandCollapseState.Expanded || st == ExpandCollapseState.PartiallyExpanded)
                            ecp.Collapse();
                        else
                            ecp.Expand();
                        return "uia_expand_collapse";
                    }

                    ControlType ct = candidate.Current.ControlType;
                    if (ct == ControlType.Edit || ct == ControlType.Document || ct == ControlType.ComboBox)
                    {
                        try
                        {
                            candidate.SetFocus();
                            return "uia_focus";
                        }
                        catch { }
                    }

                    // Walk up only from small inner label/icon elements (Text, Image, Pane, Custom)
                    if (ct != ControlType.Text && ct != ControlType.Image && ct != ControlType.Custom && ct != ControlType.Group)
                        break;

                    AutomationElement parent = walker.GetParent(candidate);
                    if (parent == null || Automation.Compare(parent, AutomationElement.RootElement))
                        break;
                    int px, py, pw, ph;
                    if (!TryUnpackRect(parent.Current.BoundingRectangle, out px, out py, out pw, out ph) || pw > 700 || ph > 240)
                        break;
                    candidate = parent;
                }
            }
            catch { }

            return null;
        }

        private static JsonObj HandleBgClick(string id, Dictionary<string, object> req)
        {
            double x = GetDouble(req, "x", 0.0);
            double y = GetDouble(req, "y", 0.0);
            string button = (GetString(req, "button", "left") ?? "left").Trim().ToLowerInvariant();
            int count = Math.Max(1, GetInt(req, "count", 1));

            if (button == "left" && count == 1)
            {
                string uiaMethod = TryUiaSingleLeftAction(x, y);
                if (!string.IsNullOrEmpty(uiaMethod))
                {
                    return MakeOk(id).Add("method", uiaMethod);
                }
            }

            int sx = (int)Math.Round(x);
            int sy = (int)Math.Round(y);
            IntPtr hwnd = FindDeepestWindowAtPoint(sx, sy);
            if (hwnd == IntPtr.Zero)
            {
                return MakeError(id, "no_target_window");
            }

            var pt = new POINT();
            pt.X = sx;
            pt.Y = sy;
            ScreenToClient(hwnd, ref pt);
            IntPtr lParam = MakeLParam(pt.X, pt.Y);

            string method;
            if (button == "right")
            {
                if (count >= 2)
                {
                    PostMessageW(hwnd, WM_RBUTTONDOWN, new IntPtr(MK_RBUTTON), lParam);
                    PostMessageW(hwnd, WM_RBUTTONUP, IntPtr.Zero, lParam);
                    PostMessageW(hwnd, WM_RBUTTONDBLCLK, new IntPtr(MK_RBUTTON), lParam);
                    PostMessageW(hwnd, WM_RBUTTONUP, IntPtr.Zero, lParam);
                    method = "postmessage_right_dblclk";
                }
                else
                {
                    PostMessageW(hwnd, WM_RBUTTONDOWN, new IntPtr(MK_RBUTTON), lParam);
                    PostMessageW(hwnd, WM_RBUTTONUP, IntPtr.Zero, lParam);
                    method = "postmessage_right";
                }
            }
            else if (button == "middle")
            {
                PostMessageW(hwnd, WM_MBUTTONDOWN, new IntPtr(MK_MBUTTON), lParam);
                PostMessageW(hwnd, WM_MBUTTONUP, IntPtr.Zero, lParam);
                method = "postmessage_middle";
            }
            else if (count >= 2)
            {
                PostMessageW(hwnd, WM_LBUTTONDOWN, new IntPtr(MK_LBUTTON), lParam);
                PostMessageW(hwnd, WM_LBUTTONUP, IntPtr.Zero, lParam);
                PostMessageW(hwnd, WM_LBUTTONDBLCLK, new IntPtr(MK_LBUTTON), lParam);
                PostMessageW(hwnd, WM_LBUTTONUP, IntPtr.Zero, lParam);
                method = "postmessage_dblclk";
            }
            else
            {
                PostMessageW(hwnd, WM_LBUTTONDOWN, new IntPtr(MK_LBUTTON), lParam);
                PostMessageW(hwnd, WM_LBUTTONUP, IntPtr.Zero, lParam);
                method = "postmessage_left";
            }

            return MakeOk(id).Add("method", method);
        }

        // ------------------------------------------------------------------
        // 5. op="bg_type" (Silent WM_CHAR / VK_RETURN without cursor steal)
        // ------------------------------------------------------------------
        private static IntPtr ResolveFocusedTargetHwnd()
        {
            try
            {
                AutomationElement focused = AutomationElement.FocusedElement;
                if (focused != null)
                {
                    uint fPid = (uint)focused.Current.ProcessId;
                    if (!IsFreedivePid(fPid))
                    {
                        int nh = focused.Current.NativeWindowHandle;
                        if (nh != 0)
                            return new IntPtr(nh);
                    }
                }
            }
            catch { }

            IntPtr fg = GetRealForegroundWindow();
            if (fg == IntPtr.Zero) return IntPtr.Zero;

            uint pid;
            uint tid = GetWindowThreadProcessId(fg, out pid);
            if (tid != 0)
            {
                var gti = new GUITHREADINFO();
                gti.cbSize = Marshal.SizeOf(typeof(GUITHREADINFO));
                if (GetGUIThreadInfo(tid, ref gti))
                {
                    if (gti.hwndFocus != IntPtr.Zero) return gti.hwndFocus;
                    if (gti.hwndCaret != IntPtr.Zero) return gti.hwndCaret;
                    if (gti.hwndActive != IntPtr.Zero) return gti.hwndActive;
                }
            }

            // Look for common editable child window (e.g. Windows 11 Notepad RichEditD2DPT / Edit / Chromium widget)
            IntPtr editChild = IntPtr.Zero;
            EnumChildWindows(fg, delegate(IntPtr child, IntPtr lParam)
            {
                if (!IsWindowVisible(child)) return true;
                string cls = GetWindowClass(child);
                if (cls.IndexOf("RichEdit", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    string.Equals(cls, "Edit", StringComparison.OrdinalIgnoreCase) ||
                    cls.IndexOf("Scintilla", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    cls.IndexOf("Chrome_RenderWidgetHostHWND", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    editChild = child;
                    return false;
                }
                return true;
            }, IntPtr.Zero);

            return editChild != IntPtr.Zero ? editChild : fg;
        }

        private static JsonObj HandleBgType(string id, Dictionary<string, object> req)
        {
            string text = GetString(req, "text", "");
            bool replace = GetBool(req, "replace", false);
            bool hasCoords = HasNumber(req, "x") && HasNumber(req, "y");

            AutomationElement targetEl = null;
            IntPtr targetHwnd = IntPtr.Zero;

            if (hasCoords)
            {
                double x = GetDouble(req, "x", 0.0);
                double y = GetDouble(req, "y", 0.0);
                try
                {
                    AutomationElement el = AutomationElement.FromPoint(new System.Windows.Point(x, y));
                    if (el != null && !IsFreedivePid((uint)el.Current.ProcessId))
                    {
                        targetEl = el;
                        try
                        {
                            if (el.Current.IsKeyboardFocusable)
                                el.SetFocus();
                        }
                        catch { }
                        int nh = el.Current.NativeWindowHandle;
                        if (nh != 0) targetHwnd = new IntPtr(nh);
                    }
                }
                catch { }

                if (targetHwnd == IntPtr.Zero)
                {
                    targetHwnd = FindDeepestWindowAtPoint((int)Math.Round(x), (int)Math.Round(y));
                }
            }
            else
            {
                try
                {
                    AutomationElement el = AutomationElement.FocusedElement;
                    if (el != null && !IsFreedivePid((uint)el.Current.ProcessId))
                        targetEl = el;
                }
                catch { }
                targetHwnd = ResolveFocusedTargetHwnd();
            }

            if (replace && targetEl != null && text.IndexOf('\n') < 0 && text.IndexOf('\r') < 0)
            {
                bool targetIsPwd = false;
                try { targetIsPwd = targetEl.Current.IsPassword; } catch { }
                if (targetIsPwd)
                {
                    return MakeError(id, "off_target_element");
                }
                try
                {
                    object vpObj;
                    if (targetEl.TryGetCurrentPattern(ValuePattern.Pattern, out vpObj) && vpObj != null)
                    {
                        var vp = (ValuePattern)vpObj;
                        if (!vp.Current.IsReadOnly)
                        {
                            vp.SetValue(text);
                            return MakeOk(id).Add("method", "uia_value");
                        }
                    }
                }
                catch { }
            }

            if (targetHwnd == IntPtr.Zero)
            {
                return MakeError(id, "no_target_window");
            }

            for (int i = 0; i < text.Length; i++)
            {
                char ch = text[i];
                if (ch == '\r')
                {
                    if (i + 1 < text.Length && text[i + 1] == '\n')
                        continue; // handled on '\n'
                    ch = '\n';
                }

                if (ch == '\n')
                {
                    PostMessageW(targetHwnd, WM_KEYDOWN, new IntPtr(VK_RETURN), new IntPtr(0x001C0001));
                    PostMessageW(targetHwnd, WM_KEYUP, new IntPtr(VK_RETURN), unchecked(new IntPtr((int)0xC01C0001)));
                    if (i + 1 < text.Length)
                        Thread.Sleep(20);
                }
                else if (ch == '\t')
                {
                    PostMessageW(targetHwnd, WM_KEYDOWN, new IntPtr(VK_TAB), new IntPtr(0x000F0001));
                    PostMessageW(targetHwnd, WM_CHAR, new IntPtr((int)'\t'), new IntPtr(1));
                    PostMessageW(targetHwnd, WM_KEYUP, new IntPtr(VK_TAB), unchecked(new IntPtr((int)0xC00F0001)));
                }
                else
                {
                    PostMessageW(targetHwnd, WM_CHAR, new IntPtr((int)ch), new IntPtr(1));
                }
            }

            return MakeOk(id).Add("method", "postmessage_char");
        }

        // ------------------------------------------------------------------
        // 6. op="open" (Smart Windows App & Folder Switcher / Launcher)
        // ------------------------------------------------------------------
        private static readonly Dictionary<string, string[]> KnownProcessStems = InitKnownProcessStems();
        private static readonly Dictionary<string, string> KnownAppAliases = InitKnownAppAliases();

        private static Dictionary<string, string[]> InitKnownProcessStems()
        {
            var d = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
            d["notepad"] = new string[] { "notepad" };
            d["calculator"] = new string[] { "calculatorapp", "calc", "win32calc" };
            d["calc"] = new string[] { "calculatorapp", "calc", "win32calc" };
            d["paint"] = new string[] { "mspaint" };
            d["mspaint"] = new string[] { "mspaint" };
            d["explorer"] = new string[] { "explorer" };
            d["file explorer"] = new string[] { "explorer" };
            d["files"] = new string[] { "explorer" };
            d["cmd"] = new string[] { "cmd" };
            d["command prompt"] = new string[] { "cmd" };
            d["powershell"] = new string[] { "powershell", "pwsh" };
            d["terminal"] = new string[] { "windowsterminal", "wt" };
            d["windows terminal"] = new string[] { "windowsterminal", "wt" };
            d["wt"] = new string[] { "windowsterminal", "wt" };
            d["settings"] = new string[] { "systemsettings" };
            d["task manager"] = new string[] { "taskmgr" };
            d["taskmgr"] = new string[] { "taskmgr" };
            d["chrome"] = new string[] { "chrome" };
            d["google chrome"] = new string[] { "chrome" };
            d["edge"] = new string[] { "msedge" };
            d["microsoft edge"] = new string[] { "msedge" };
            d["msedge"] = new string[] { "msedge" };
            d["code"] = new string[] { "code" };
            d["vscode"] = new string[] { "code" };
            d["vs code"] = new string[] { "code" };
            d["visual studio code"] = new string[] { "code" };
            d["spotify"] = new string[] { "spotify" };
            d["telegram"] = new string[] { "telegram" };
            d["discord"] = new string[] { "discord" };
            d["whatsapp"] = new string[] { "whatsapp" };
            return d;
        }

        private static Dictionary<string, string> InitKnownAppAliases()
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            d["notepad"] = "notepad.exe";
            d["calculator"] = "calc.exe";
            d["calc"] = "calc.exe";
            d["paint"] = "mspaint.exe";
            d["mspaint"] = "mspaint.exe";
            d["explorer"] = "explorer.exe";
            d["file explorer"] = "explorer.exe";
            d["files"] = "explorer.exe";
            d["cmd"] = "cmd.exe";
            d["command prompt"] = "cmd.exe";
            d["powershell"] = "powershell.exe";
            d["terminal"] = "wt.exe";
            d["windows terminal"] = "wt.exe";
            d["wt"] = "wt.exe";
            d["settings"] = "ms-settings:";
            d["windows settings"] = "ms-settings:";
            d["task manager"] = "taskmgr.exe";
            d["taskmgr"] = "taskmgr.exe";
            d["chrome"] = "chrome.exe";
            d["google chrome"] = "chrome.exe";
            d["edge"] = "msedge.exe";
            d["microsoft edge"] = "msedge.exe";
            d["msedge"] = "msedge.exe";
            d["code"] = "code";
            d["vscode"] = "code";
            d["vs code"] = "code";
            d["visual studio code"] = "code";
            d["control panel"] = "control.exe";
            d["snipping tool"] = "snippingtool.exe";
            return d;
        }

        private static string ResolveFolderAliasOrPath(string rawText)
        {
            if (string.IsNullOrEmpty(rawText)) return null;
            string q = rawText.Trim().Trim('"');
            string ql = q.ToLowerInvariant();
            string userHome = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

            if (ql == "downloads" || ql == "download")
                return Path.Combine(userHome, "Downloads");
            if (ql == "documents" || ql == "my documents")
                return Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            if (ql == "desktop")
                return Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            if (ql == "pictures" || ql == "photos")
                return Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
            if (ql == "music")
                return Environment.GetFolderPath(Environment.SpecialFolder.MyMusic);
            if (ql == "videos")
                return Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);

            string expanded = Environment.ExpandEnvironmentVariables(q);
            if (expanded.StartsWith("~\\", StringComparison.Ordinal) || expanded.StartsWith("~/", StringComparison.Ordinal))
            {
                expanded = Path.Combine(userHome, expanded.Substring(2));
            }

            try
            {
                if (Path.IsPathRooted(expanded) && (Directory.Exists(expanded) || File.Exists(expanded)))
                    return expanded;
            }
            catch { }

            return null;
        }

        private static bool ContainsWordIgnoreCase(string haystack, string needle)
        {
            if (string.IsNullOrEmpty(haystack) || string.IsNullOrEmpty(needle)) return false;
            int pos = 0;
            while (pos <= haystack.Length - needle.Length)
            {
                int idx = haystack.IndexOf(needle, pos, StringComparison.OrdinalIgnoreCase);
                if (idx < 0) return false;
                bool leftOk = (idx == 0) || !char.IsLetterOrDigit(haystack[idx - 1]);
                int end = idx + needle.Length;
                bool rightOk = (end >= haystack.Length) || !char.IsLetterOrDigit(haystack[end]);
                if (leftOk && rightOk) return true;
                pos = idx + 1;
            }
            return false;
        }

        private static IntPtr FindExistingMatchingWindow(string rawQuery, out string matchedTitle)
        {
            matchedTitle = "";
            string q = (rawQuery ?? "").Trim().Trim('"');
            if (string.IsNullOrEmpty(q)) return IntPtr.Zero;
            if (q.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                q = q.Substring(0, q.Length - 4);

            string[] mappedStems;
            bool hasMappedStems = KnownProcessStems.TryGetValue(q, out mappedStems);

            IntPtr bestHwnd = IntPtr.Zero;
            string bestTitle = "";
            int bestScore = 0;

            EnumWindows(delegate(IntPtr hWnd, IntPtr lParam)
            {
                if (!IsWindowVisible(hWnd))
                    return true;
                if (!IsIconic(hWnd) && IsWindowCloaked(hWnd))
                    return true;
                if (IsFreediveWindow(hWnd))
                    return true;

                string title = GetWindowTitle(hWnd);
                if (string.IsNullOrEmpty(title))
                    return true;
                string cls = GetWindowClass(hWnd);
                if (IsIgnoredShellWindow(hWnd, title, cls))
                    return true;

                uint pid;
                GetWindowThreadProcessId(hWnd, out pid);
                string proc = ResolveWindowProcessBaseName(hWnd, ref pid);

                // Only match File Explorer Cabinet/Explore windows, never shell desktop/tray helpers
                if (string.Equals(proc, "explorer", StringComparison.OrdinalIgnoreCase) &&
                    cls != "CabinetWClass" && cls != "ExploreWClass")
                {
                    return true;
                }

                int score = 0;
                bool isUwpHost = string.Equals(proc, "ApplicationFrameHost", StringComparison.OrdinalIgnoreCase);

                if (hasMappedStems)
                {
                    for (int i = 0; i < mappedStems.Length; i++)
                    {
                        if (string.Equals(proc, mappedStems[i], StringComparison.OrdinalIgnoreCase))
                        {
                            score = 100;
                            break;
                        }
                    }
                    if (score == 0 && isUwpHost)
                    {
                        if (string.Equals(title, q, StringComparison.OrdinalIgnoreCase) || ContainsWordIgnoreCase(title, q))
                            score = 95;
                    }
                }
                else
                {
                    if (string.Equals(proc, q, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(title, q, StringComparison.OrdinalIgnoreCase))
                    {
                        score = 100;
                    }
                    else if (q.Length >= 3 && ContainsWordIgnoreCase(proc, q))
                    {
                        score = 90;
                    }
                    else if (q.Length >= 3 && ContainsWordIgnoreCase(title, q))
                    {
                        score = 80;
                    }
                    else if (q.Length >= 4 && title.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        score = 70;
                    }
                }

                if (score > bestScore)
                {
                    bestScore = score;
                    bestHwnd = hWnd;
                    bestTitle = title;
                    if (bestScore >= 100)
                        return false;
                }
                return true;
            }, IntPtr.Zero);

            matchedTitle = bestTitle;
            return bestHwnd;
        }

        private static void ForceForegroundWindow(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero) return;
            try
            {
                if (IsIconic(hwnd))
                {
                    ShowWindow(hwnd, SW_RESTORE);
                }

                if (SetForegroundWindow(hwnd) && GetForegroundWindow() == hwnd)
                    return;

                IntPtr curFg = GetForegroundWindow();
                uint curTid = GetCurrentThreadId();
                uint fgPid, targetPid;
                uint fgTid = curFg != IntPtr.Zero ? GetWindowThreadProcessId(curFg, out fgPid) : 0;
                uint targetTid = GetWindowThreadProcessId(hwnd, out targetPid);

                bool attachedFg = false;
                bool attachedTarget = false;
                try
                {
                    if (fgTid != 0 && fgTid != curTid)
                        attachedFg = AttachThreadInput(curTid, fgTid, true);
                    if (targetTid != 0 && targetTid != curTid && targetTid != fgTid)
                        attachedTarget = AttachThreadInput(curTid, targetTid, true);

                    BringWindowToTop(hwnd);
                    SetForegroundWindow(hwnd);
                }
                finally
                {
                    if (attachedTarget) AttachThreadInput(curTid, targetTid, false);
                    if (attachedFg) AttachThreadInput(curTid, fgTid, false);
                }

                if (GetForegroundWindow() != hwnd)
                {
                    SwitchToThisWindow(hwnd, true);
                }
            }
            catch { }
        }

        private static string FindExecutableInPath(string exeName)
        {
            if (string.IsNullOrEmpty(exeName)) return null;
            if (exeName.EndsWith(":", StringComparison.Ordinal)) return exeName; // URI scheme such as ms-settings:

            var candidates = new List<string>();
            if (exeName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ||
                exeName.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase) ||
                exeName.EndsWith(".bat", StringComparison.OrdinalIgnoreCase))
            {
                candidates.Add(exeName);
            }
            else
            {
                candidates.Add(exeName + ".exe");
                candidates.Add(exeName + ".cmd");
                candidates.Add(exeName);
            }

            var searchDirs = new List<string>();
            try { searchDirs.Add(Environment.SystemDirectory); } catch { }
            try { searchDirs.Add(Environment.GetFolderPath(Environment.SpecialFolder.Windows)); } catch { }
            try
            {
                string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                if (!string.IsNullOrEmpty(localAppData))
                {
                    searchDirs.Add(Path.Combine(localAppData, @"Microsoft\WindowsApps"));
                    searchDirs.Add(Path.Combine(localAppData, @"Programs\Microsoft VS Code"));
                    searchDirs.Add(Path.Combine(localAppData, @"Programs\Microsoft VS Code\bin"));
                }
            }
            catch { }

            try
            {
                string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
                string pfx86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
                if (!string.IsNullOrEmpty(pf))
                {
                    searchDirs.Add(Path.Combine(pf, @"Google\Chrome\Application"));
                    searchDirs.Add(Path.Combine(pf, @"Microsoft\Edge\Application"));
                    searchDirs.Add(Path.Combine(pf, @"Microsoft VS Code"));
                }
                if (!string.IsNullOrEmpty(pfx86))
                {
                    searchDirs.Add(Path.Combine(pfx86, @"Google\Chrome\Application"));
                    searchDirs.Add(Path.Combine(pfx86, @"Microsoft\Edge\Application"));
                }
            }
            catch { }

            string pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
            string[] parts = pathEnv.Split(';');
            for (int i = 0; i < parts.Length; i++)
            {
                string p = parts[i].Trim().Trim('"');
                if (!string.IsNullOrEmpty(p))
                    searchDirs.Add(p);
            }

            for (int d = 0; d < searchDirs.Count; d++)
            {
                string dir = searchDirs[d];
                if (string.IsNullOrEmpty(dir)) continue;
                for (int c = 0; c < candidates.Count; c++)
                {
                    try
                    {
                        string full = Path.Combine(dir, candidates[c]);
                        if (File.Exists(full))
                            return full;
                    }
                    catch { }
                }
            }
            return null;
        }

        private static string LookupRegistryAppPaths(string query)
        {
            if (string.IsNullOrEmpty(query)) return null;
            string stem = query.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                ? query.Substring(0, query.Length - 4)
                : query;
            string exeKey = stem + ".exe";

            RegistryKey[] roots = new RegistryKey[] { Registry.CurrentUser, Registry.LocalMachine };
            const string SubPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths";

            // Pass 1: exact subkey match
            for (int r = 0; r < roots.Length; r++)
            {
                try
                {
                    using (RegistryKey baseKey = roots[r].OpenSubKey(SubPath, false))
                    {
                        if (baseKey == null) continue;
                        using (RegistryKey sk = baseKey.OpenSubKey(exeKey, false) ?? baseKey.OpenSubKey(query, false))
                        {
                            if (sk != null)
                            {
                                string val = Convert.ToString(sk.GetValue(null), CultureInfo.InvariantCulture);
                                if (!string.IsNullOrEmpty(val))
                                {
                                    val = Environment.ExpandEnvironmentVariables(val.Trim().Trim('"'));
                                    if (File.Exists(val)) return val;
                                }
                            }
                        }
                    }
                }
                catch { }
            }

            // Pass 2: fuzzy subkey stem match
            if (stem.Length >= 3)
            {
                for (int r = 0; r < roots.Length; r++)
                {
                    try
                    {
                        using (RegistryKey baseKey = roots[r].OpenSubKey(SubPath, false))
                        {
                            if (baseKey == null) continue;
                            string[] names = baseKey.GetSubKeyNames();
                            for (int i = 0; i < names.Length; i++)
                            {
                                string subStem = Path.GetFileNameWithoutExtension(names[i]) ?? "";
                                if (string.Equals(subStem, stem, StringComparison.OrdinalIgnoreCase) ||
                                    (stem.Length >= 4 && subStem.IndexOf(stem, StringComparison.OrdinalIgnoreCase) >= 0))
                                {
                                    using (RegistryKey sk = baseKey.OpenSubKey(names[i], false))
                                    {
                                        if (sk == null) continue;
                                        string val = Convert.ToString(sk.GetValue(null), CultureInfo.InvariantCulture);
                                        if (!string.IsNullOrEmpty(val))
                                        {
                                            val = Environment.ExpandEnvironmentVariables(val.Trim().Trim('"'));
                                            if (File.Exists(val)) return val;
                                        }
                                    }
                                }
                            }
                        }
                    }
                    catch { }
                }
            }

            return null;
        }

        private static void CollectStartMenuShortcuts(string dir, List<string> outFiles, int depth)
        {
            if (depth > 6 || string.IsNullOrEmpty(dir)) return;
            try
            {
                if (!Directory.Exists(dir)) return;
                string[] lnks = Directory.GetFiles(dir, "*.lnk");
                for (int i = 0; i < lnks.Length; i++) outFiles.Add(lnks[i]);
            }
            catch { }

            try
            {
                string[] subDirs = Directory.GetDirectories(dir);
                for (int i = 0; i < subDirs.Length; i++)
                    CollectStartMenuShortcuts(subDirs[i], outFiles, depth + 1);
            }
            catch { }
        }

        private static string LookupStartMenuShortcut(string query)
        {
            if (string.IsNullOrEmpty(query)) return null;
            var shortcuts = new List<string>(256);
            try { CollectStartMenuShortcuts(Environment.GetFolderPath(Environment.SpecialFolder.StartMenu), shortcuts, 0); } catch { }
            try { CollectStartMenuShortcuts(Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu), shortcuts, 0); } catch { }

            string bestPath = null;
            int bestScore = 0;

            for (int i = 0; i < shortcuts.Count; i++)
            {
                string full = shortcuts[i];
                string name = Path.GetFileNameWithoutExtension(full) ?? "";
                if (string.IsNullOrEmpty(name)) continue;
                if (name.IndexOf("uninstall", StringComparison.OrdinalIgnoreCase) >= 0) continue;

                int score = 0;
                if (string.Equals(name, query, StringComparison.OrdinalIgnoreCase))
                    score = 100;
                else if (name.StartsWith(query, StringComparison.OrdinalIgnoreCase))
                    score = 88;
                else if (query.Length >= 3 && ContainsWordIgnoreCase(name, query))
                    score = 80;
                else if (query.Length >= 4 && name.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0)
                    score = 65;

                if (score > bestScore)
                {
                    bestScore = score;
                    bestPath = full;
                    if (bestScore == 100) break;
                }
            }

            return bestPath;
        }

        internal static string ResolveAppTarget(string rawQuery)
        {
            if (string.IsNullOrEmpty(rawQuery)) return null;
            string q = rawQuery.Trim().Trim('"');
            if (string.IsNullOrEmpty(q)) return null;

            string folderOrFile = ResolveFolderAliasOrPath(q);
            if (!string.IsNullOrEmpty(folderOrFile))
                return folderOrFile;

            string aliasTarget;
            if (KnownAppAliases.TryGetValue(q, out aliasTarget))
            {
                if (aliasTarget.EndsWith(":", StringComparison.Ordinal))
                    return aliasTarget;

                // Map code -> Code.exe if present
                if (string.Equals(aliasTarget, "code", StringComparison.OrdinalIgnoreCase))
                {
                    string codeExe = FindExecutableInPath("Code.exe") ?? FindExecutableInPath("code.cmd");
                    if (!string.IsNullOrEmpty(codeExe)) return codeExe;
                }

                string foundAlias = FindExecutableInPath(aliasTarget) ?? LookupRegistryAppPaths(aliasTarget);
                if (!string.IsNullOrEmpty(foundAlias))
                    return foundAlias;
            }

            string directPath = FindExecutableInPath(q);
            if (!string.IsNullOrEmpty(directPath))
                return directPath;

            string regPath = LookupRegistryAppPaths(q);
            if (!string.IsNullOrEmpty(regPath))
                return regPath;

            string lnkPath = LookupStartMenuShortcut(q);
            if (!string.IsNullOrEmpty(lnkPath))
                return lnkPath;

            return null;
        }

        internal static string ValidateExplicitUriScheme(string text)
        {
            if (string.IsNullOrEmpty(text)) return null;
            int colon = text.IndexOf(':');
            if (colon <= 1) return null; // drive letter like C:\ or no scheme
            for (int i = 0; i < colon; i++)
            {
                char c = text[i];
                bool ok = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') ||
                          (i > 0 && ((c >= '0' && c <= '9') || c == '+' || c == '-' || c == '.'));
                if (!ok) return null;
            }
            string scheme = text.Substring(0, colon).ToLowerInvariant();
            if (scheme == "ms-settings")
            {
                return string.Equals(text, "ms-settings:", StringComparison.OrdinalIgnoreCase) ? null : "open_scheme_refused";
            }
            if (scheme != "http" && scheme != "https" && scheme != "mailto")
            {
                return "open_scheme_refused";
            }
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c <= 32 || c == '"' || c == '<' || c == '>' || c == '\\')
                    return "open_invalid_url";
            }
            Uri parsedUri;
            if (!Uri.TryCreate(text, UriKind.Absolute, out parsedUri))
                return "open_invalid_url";
            if ((scheme == "http" || scheme == "https") && string.IsNullOrEmpty(parsedUri.Host))
                return "open_invalid_url";
            return "VALID_URI";
        }

        private static JsonObj HandleOpen(string id, Dictionary<string, object> req)
        {
            string text = GetString(req, "text", "");
            if (string.IsNullOrEmpty(text)) text = GetString(req, "target", "");
            if (string.IsNullOrEmpty(text)) text = GetString(req, "name", "");
            text = (text ?? "").Trim().Trim('"');
            if (string.IsNullOrEmpty(text))
            {
                return MakeError(id, "open_not_found");
            }

            // 0. Freefall v0.3.0 safe link guard (allow http, https, mailto; refuse unsafe schemes)
            string uriStatus = ValidateExplicitUriScheme(text);
            if (uriStatus != null)
            {
                if (uriStatus != "VALID_URI")
                    return MakeError(id, uriStatus);
                try
                {
                    var psiUri = new ProcessStartInfo(text);
                    psiUri.UseShellExecute = true;
                    Process.Start(psiUri);
                    return MakeOk(id).Add("switched", false).Add("resolved", text);
                }
                catch
                {
                    return MakeError(id, "open_invalid_url");
                }
            }

            // 1. Check folder aliases or existing directory/file path
            string folderOrFile = ResolveFolderAliasOrPath(text);
            if (!string.IsNullOrEmpty(folderOrFile))
            {
                try
                {
                    if (Directory.Exists(folderOrFile))
                    {
                        var psiDir = new ProcessStartInfo("explorer.exe", "\"" + folderOrFile + "\"");
                        psiDir.UseShellExecute = true;
                        Process.Start(psiDir);
                    }
                    else
                    {
                        var psiFile = new ProcessStartInfo(folderOrFile);
                        psiFile.UseShellExecute = true;
                        Process.Start(psiFile);
                    }
                    return MakeOk(id).Add("switched", false).Add("resolved", folderOrFile);
                }
                catch
                {
                    return MakeError(id, "open_not_found");
                }
            }

            // 2. Search existing visible top-level windows (excluding Freedive)
            string matchedTitle;
            IntPtr existingHwnd = FindExistingMatchingWindow(text, out matchedTitle);
            if (existingHwnd != IntPtr.Zero)
            {
                ForceForegroundWindow(existingHwnd);
                return MakeOk(id).Add("switched", true).Add("resolved", matchedTitle);
            }

            // 3. Resolve aliases, PATH, Registry App Paths, Start Menu .lnk
            string resolved = ResolveAppTarget(text);
            if (string.IsNullOrEmpty(resolved))
            {
                return MakeError(id, "open_not_found");
            }

            try
            {
                var psi = new ProcessStartInfo(resolved);
                psi.UseShellExecute = true;
                Process.Start(psi);
                return MakeOk(id).Add("switched", false).Add("resolved", resolved);
            }
            catch
            {
                return MakeError(id, "open_not_found");
            }
        }

        // ------------------------------------------------------------------
        // 7. op="clipboard_png" (Runs on [STAThread] main thread)
        // ------------------------------------------------------------------
        private static System.Drawing.Bitmap DecodeBase64PngToBitmap(string b64)
        {
            if (string.IsNullOrEmpty(b64)) return null;
            string clean = b64.Trim();
            int comma = clean.IndexOf(',');
            if (comma >= 0 && clean.StartsWith("data:image", StringComparison.OrdinalIgnoreCase))
            {
                clean = clean.Substring(comma + 1);
            }
            byte[] raw = Convert.FromBase64String(clean);
            using (var ms = new MemoryStream(raw))
            using (System.Drawing.Image img = System.Drawing.Image.FromStream(ms))
            {
                return new System.Drawing.Bitmap(img);
            }
        }

        private static JsonObj HandleClipboardPngOnSta(string id, Dictionary<string, object> req)
        {
            string b64 = GetString(req, "png_b64", "");
            if (string.IsNullOrEmpty(b64))
                return MakeError(id, "missing_png_b64");

            try
            {
                using (System.Drawing.Bitmap bmp = DecodeBase64PngToBitmap(b64))
                {
                    if (bmp == null || bmp.Width <= 0 || bmp.Height <= 0)
                        return MakeError(id, "invalid_png");

                    Exception lastErr = null;
                    for (int attempt = 0; attempt < 5; attempt++)
                    {
                        try
                        {
                            System.Windows.Forms.Clipboard.SetImage(bmp);
                            lastErr = null;
                            break;
                        }
                        catch (Exception ex)
                        {
                            lastErr = ex;
                            Thread.Sleep(20);
                        }
                    }

                    if (lastErr != null)
                        return MakeError(id, "clipboard_busy: " + lastErr.Message);

                    return MakeOk(id).Add("width", bmp.Width).Add("height", bmp.Height);
                }
            }
            catch (Exception ex)
            {
                return MakeError(id, "invalid_png: " + ex.Message);
            }
        }

        // ------------------------------------------------------------------
        // Selftest (--selftest)
        // ------------------------------------------------------------------
        private static int RunSelfTest()
        {
            bool uiaOk = false;
            bool clipboardOk = false;
            bool resolverOk = false;
            bool v03SecurityOk = false;

            try
            {
                v03SecurityOk =
                    MapControlRole(ControlType.Edit) == "field" &&
                    MapControlRole(ControlType.Document) == "document" &&
                    ValidateExplicitUriScheme("https://freefall.run/docs") == "VALID_URI" &&
                    ValidateExplicitUriScheme("mailto:test@example.com") == "VALID_URI" &&
                    ValidateExplicitUriScheme("javascript:alert(1)") == "open_scheme_refused" &&
                    ValidateExplicitUriScheme("file:///C:/Windows/System32/cmd.exe") == "open_scheme_refused";
            }
            catch { }

            try
            {
                JsonObj uiaCheck = RunOnMtaWorker("selftest", delegate()
                {
                    bool rootValid = AutomationElement.RootElement != null;
                    JsonObj st = HandleState("st", null);
                    List<object> chain = QueryElementChainAt(64.0, 64.0, 2);
                    bool ok = rootValid && st != null && chain != null;
                    return new JsonObj().Add("ok", ok);
                }, 2500);
                if (uiaCheck != null)
                {
                    for (int i = 0; i < uiaCheck.Fields.Count; i++)
                    {
                        if (uiaCheck.Fields[i].Key == "ok" && uiaCheck.Fields[i].Value is bool)
                            uiaOk = (bool)uiaCheck.Fields[i].Value;
                    }
                }
            }
            catch { }

            try
            {
                using (System.Drawing.Bitmap bmp = DecodeBase64PngToBitmap(SelfTestPngB64))
                {
                    clipboardOk = (bmp != null && bmp.Width == 2 && bmp.Height == 2);
                }
            }
            catch { }

            try
            {
                string notepadTarget = ResolveAppTarget("Notepad");
                string calcTarget = ResolveAppTarget("Calculator");
                resolverOk = !string.IsNullOrEmpty(notepadTarget) && !string.IsNullOrEmpty(calcTarget);
            }
            catch { }

            Console.WriteLine(string.Format(
                CultureInfo.InvariantCulture,
                "SELFTEST UIA={0} CLIPBOARD={1} RESOLVER={2} V03_SECURITY={3}",
                uiaOk,
                clipboardOk,
                resolverOk,
                v03SecurityOk));

            return (uiaOk && clipboardOk && resolverOk && v03SecurityOk) ? 0 : 1;
        }

        private static JsonObj DispatchMtaOp(string id, string op, Dictionary<string, object> req)
        {
            switch (op)
            {
                case "state":
                    return HandleState(id, req);
                case "element_at":
                    return HandleElementAt(id, req);
                case "ax_query":
                    return HandleAxQuery(id);
                case "ax_act":
                    return HandleAxAct(id, req);
                case "bg_click":
                    return HandleBgClick(id, req);
                case "bg_type":
                    return HandleBgType(id, req);
                case "open":
                    return HandleOpen(id, req);
                case "ping":
                    return MakeOk(id).Add("pong", true);
                default:
                    return MakeError(id, "unknown_op");
            }
        }

        [STAThread]
        public static int Main(string[] args)
        {
            InitDpiAwareness();
            var utf8NoBom = new UTF8Encoding(false);
            Console.InputEncoding = utf8NoBom;
            Console.OutputEncoding = utf8NoBom;

            if (args != null && args.Length > 0 && args[0] == "--selftest")
            {
                return RunSelfTest();
            }

            lock (WorkerLock)
            {
                EnsureMtaWorkerLocked();
            }

            string line;
            while ((line = Console.In.ReadLine()) != null)
            {
                string trimmed = line.Trim();
                if (trimmed.Length == 0) continue;

                Dictionary<string, object> req = null;
                try
                {
                    req = MiniJson.ParseObject(trimmed);
                }
                catch
                {
                    req = null;
                }

                if (req == null)
                {
                    Console.Out.WriteLine(MiniJson.Serialize(MakeError("", "invalid_json")));
                    Console.Out.Flush();
                    continue;
                }

                string id = GetString(req, "id", "");
                string op = GetString(req, "op", "");

                if (op == "quit")
                {
                    Console.Out.WriteLine(MiniJson.Serialize(MakeOk(id)));
                    Console.Out.Flush();
                    break;
                }

                JsonObj resp;
                if (op == "clipboard_png")
                {
                    resp = HandleClipboardPngOnSta(id, req);
                }
                else
                {
                    resp = RunOnMtaWorker(id, delegate() { return DispatchMtaOp(id, op, req); }, 2500);
                }

                Console.Out.WriteLine(MiniJson.Serialize(resp));
                Console.Out.Flush();
            }

            return 0;
        }
    }
}
