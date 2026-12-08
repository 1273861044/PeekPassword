using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Automation;

namespace PeekPwd
{
    [StructLayout(LayoutKind.Sequential)]
    public struct POINT { public int X; public int Y; public POINT(int x, int y) { X = x; Y = y; } }

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT { public int Left, Top, Right, Bottom; }

    public class ExtractResult
    {
        public bool Ok;
        public string Text = "";
        public string Method = "";
        public string ClassName = "";
        public string ProcessName = "";
        public bool IsPasswordStyle;
        public IntPtr Hwnd = IntPtr.Zero;
        public string Reason = "";
    }

    public static class Native
    {
        public const uint WM_GETTEXT = 0x000D;
        public const uint WM_GETTEXTLENGTH = 0x000E;
        public const uint SMTO_ABORTIFHUNG = 0x0002;
        public const uint SMTO_BLOCK = 0x0001;
        public const int GWL_STYLE = -16;
        public const long ES_PASSWORD = 0x0020;

        [DllImport("user32.dll")] public static extern IntPtr WindowFromPoint(POINT p);
        [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClassName(IntPtr h, StringBuilder sb, int n);
        [DllImport("user32.dll")] public static extern IntPtr GetParent(IntPtr h);
        [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr h);
        [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll", EntryPoint = "GetWindowLong")] public static extern int GetWindowLong32(IntPtr h, int idx);
        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtr")] public static extern IntPtr GetWindowLongPtr64(IntPtr h, int idx);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam, uint flags, uint timeout, out IntPtr result);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint msg, IntPtr wParam, StringBuilder lParam, uint flags, uint timeout, out IntPtr result);

        [DllImport("oleacc.dll")]
        public static extern int AccessibleObjectFromWindow(IntPtr hwnd, uint dwId, ref Guid riid,
            [MarshalAs(UnmanagedType.Interface)] out object ppvObject);

        public const uint WM_NCLBUTTONDOWN = 0x00A1;
        public const int HTCAPTION = 2;
        [DllImport("user32.dll")] public static extern bool ReleaseCapture();
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern IntPtr SendMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

        public delegate bool EnumProc(IntPtr h, IntPtr l);
        [DllImport("user32.dll")] public static extern bool EnumChildWindows(IntPtr parent, EnumProc cb, IntPtr l);

        public static long GetStyle(IntPtr h)
        {
            if (IntPtr.Size == 8) return GetWindowLongPtr64(h, GWL_STYLE).ToInt64();
            return GetWindowLong32(h, GWL_STYLE);
        }

        public static string ClassOf(IntPtr h)
        {
            var sb = new StringBuilder(256);
            GetClassName(h, sb, 256);
            return sb.ToString();
        }
    }

    public static class PwdExtractor
    {
        static string GetTextRaw(IntPtr h)
        {
            IntPtr res;
            // 注意：SendMessageTimeout 的“结果”在 out 参数里，函数返回值只是成功标志
            Native.SendMessageTimeout(h, Native.WM_GETTEXTLENGTH, IntPtr.Zero, IntPtr.Zero,
                Native.SMTO_ABORTIFHUNG | Native.SMTO_BLOCK, 400, out res);
            int len = (int)res.ToInt64();
            if (len <= 0) return "";
            if (len > 8192) len = 8192;
            var sb = new StringBuilder(len + 2);
            Native.SendMessageTimeout(h, Native.WM_GETTEXT, (IntPtr)(len + 1), sb,
                Native.SMTO_ABORTIFHUNG | Native.SMTO_BLOCK, 400, out res);
            return sb.ToString();
        }

        static string TryUia(IntPtr h)
        {
            try
            {
                AutomationElement el = AutomationElement.FromHandle(h);
                if (el == null) return "";
                object pat;
                if (el.TryGetCurrentPattern(ValuePattern.Pattern, out pat))
                {
                    string v = ((ValuePattern)pat).Current.Value;
                    if (!string.IsNullOrEmpty(v)) return v;
                }
                if (el.TryGetCurrentPattern(TextPattern.Pattern, out pat))
                {
                    string v = ((TextPattern)pat).DocumentRange.GetText(-1);
                    if (!string.IsNullOrEmpty(v)) return v;
                }
            }
            catch { }
            return "";
        }

        static string TryMsaa(IntPtr h)
        {
            try
            {
                Guid iid = new Guid("618736E0-3C3D-11CF-810C-00AA00389B71"); // IAccessible
                object acc;
                if (Native.AccessibleObjectFromWindow(h, 0xFFFFFFFC /*OBJID_CLIENT*/, ref iid, out acc) == 0 && acc != null)
                {
                    var ia = (Accessibility.IAccessible)acc;
                    object v = ia.get_accValue(0);
                    if (v != null && v.ToString().Length > 0) return v.ToString();
                }
            }
            catch { }
            return "";
        }

        static string ProcName(IntPtr h)
        {
            try
            {
                uint pid;
                Native.GetWindowThreadProcessId(h, out pid);
                return Process.GetProcessById((int)pid).ProcessName + ".exe";
            }
            catch { return "?"; }
        }

        static List<IntPtr> Candidates(IntPtr h, POINT pt)
        {
            var list = new List<IntPtr>();
            if (h != IntPtr.Zero) list.Add(h);

            var hit = new List<IntPtr>();
            var passLike = new List<IntPtr>();
            var others = new List<IntPtr>();
            if (h != IntPtr.Zero)
            {
                Native.EnumChildWindows(h, delegate(IntPtr c, IntPtr l)
                {
                    if (c == h) return true;
                    string cls = Native.ClassOf(c);
                    long style = Native.GetStyle(c);
                    RECT r;
                    bool contains = Native.GetWindowRect(c, out r) && pt.X >= r.Left && pt.X < r.Right && pt.Y >= r.Top && pt.Y < r.Bottom;
                    if (contains) hit.Add(c);
                    else if ((style & Native.ES_PASSWORD) != 0 || cls.IndexOf("Edit", StringComparison.OrdinalIgnoreCase) >= 0) passLike.Add(c);
                    else others.Add(c);
                    return true;
                }, IntPtr.Zero);
            }

            var parents = new List<IntPtr>();
            IntPtr p = h;
            for (int i = 0; i < 4 && p != IntPtr.Zero; i++)
            {
                p = Native.GetParent(p);
                if (p != IntPtr.Zero) parents.Add(p);
            }

            list.AddRange(hit);
            list.AddRange(passLike);
            list.AddRange(parents);
            list.AddRange(others);
            return list;
        }

        public static ExtractResult FromWindowAt(POINT pt)
        {
            var h = Native.WindowFromPoint(pt);
            if (h == IntPtr.Zero) return new ExtractResult { Ok = false, Reason = "鼠标下没有窗口" };
            return FromWindow(h, pt);
        }

        public static ExtractResult FromWindow(IntPtr h, POINT pt)
        {
            var res = new ExtractResult { Hwnd = h };
            if (h == IntPtr.Zero || !Native.IsWindow(h)) { res.Reason = "窗口句柄无效"; return res; }

            res.ClassName = Native.ClassOf(h);
            res.ProcessName = ProcName(h);
            res.IsPasswordStyle = (Native.GetStyle(h) & Native.ES_PASSWORD) != 0;

            foreach (var c in Candidates(h, pt))
            {
                string t = GetTextRaw(c);
                if (!string.IsNullOrEmpty(t))
                {
                    res.Ok = true; res.Text = t; res.Method = "WM_GETTEXT"; res.Hwnd = c;
                    res.ClassName = Native.ClassOf(c);
                    res.IsPasswordStyle = (Native.GetStyle(c) & Native.ES_PASSWORD) != 0;
                    return res;
                }
            }
            foreach (var c in Candidates(h, pt))
            {
                string t = TryUia(c);
                if (!string.IsNullOrEmpty(t))
                {
                    res.Ok = true; res.Text = t; res.Method = "UI Automation"; res.Hwnd = c;
                    res.ClassName = Native.ClassOf(c);
                    return res;
                }
            }
            foreach (var c in Candidates(h, pt))
            {
                string t = TryMsaa(c);
                if (!string.IsNullOrEmpty(t))
                {
                    res.Ok = true; res.Text = t; res.Method = "MSAA"; res.Hwnd = c;
                    res.ClassName = Native.ClassOf(c);
                    return res;
                }
            }
            res.Reason = "三种系统接口都取不到文字（多半是自绘控件或内嵌浏览器渲染的输入框）";
            return res;
        }
    }
}