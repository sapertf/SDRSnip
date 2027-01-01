// SPDX-License-Identifier: GPL-3.0-only OR LicenseRef-SDRSnip-Commercial
// SDRSnip - HDR to SDR screenshot and annotation tool
// Copyright (c) sapertf and the respective rights holders.
// This program is free software under GNU GPL version 3 only, without
// warranty of merchantability or fitness for a particular purpose.
// See LICENSE for the full terms and COMMERCIAL.md for the alternative.
using System.Collections.Generic;
using System.Drawing.Drawing2D;
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using System.IO;
using System.Threading;
using P = System.IntPtr;
using M = System.Runtime.InteropServices.Marshal;

[assembly: System.Reflection.AssemblyTitle("SDRSnip")]
[assembly: System.Reflection.AssemblyProduct("SDRSnip")]
[assembly: System.Reflection.AssemblyDescription("SDRSnip")]
[assembly: System.Reflection.AssemblyVersion("1.0.0.0")]
[assembly: System.Reflection.AssemblyFileVersion("1.4.1.0")]
[assembly: System.Reflection.AssemblyCopyright("Copyright (c) sapertf and the respective rights holders")]
unsafe class Snap : Form
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "PrivateExtractIconsW", ExactSpelling = true)]
    static extern uint ExtractResource(string file, int index, int width, int height, out P icon, out uint resourceId, uint count, uint flags);
    [DllImport("user32.dll")]
    static extern bool DestroyIcon(P icon);
    [DllImport("user32.dll")]
    static extern int GetSystemMetrics(int metric);
    static Icon BrandIcon(int side)
    {
        P icon;
        uint id;
        if (ExtractResource(Application.ExecutablePath, 0, side, side, out icon, out id, 1, 0) == 1 && icon != P.Zero)
        {
            try
            {
                return (Icon)Icon.FromHandle(icon).Clone();
            }
            finally
            {
                DestroyIcon(icon);
            }
        }

        return Icon.ExtractAssociatedIcon(Application.ExecutablePath);
    }

    static class Brand
    {
        internal static readonly Icon Window = BrandIcon(64);
        internal static readonly Icon Small = BrandIcon(Math.Max(16, GetSystemMetrics(49)));
    }

    static void EnsureNotifier()
    {
        try
        {
            using (var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(@"Software\Classes\AppUserModelId\" + AppId))
            {
                if (key.GetValue("DisplayName") == null)
                    key.SetValue("DisplayName", "SDRSnip");
            }
        }
        catch (UnauthorizedAccessException)
        {
        }
        catch (System.Security.SecurityException)
        {
        }
        catch (IOException)
        {
        }
    }

    [DllImport("user32")]
    static extern bool SetProcessDpiAwarenessContext(P ctx);
    [DllImport("user32")]
    static extern int GetDisplayConfigBufferSizes(int flags, out uint n, out uint m);
    [DllImport("user32")]
    static extern int QueryDisplayConfig(int flags, ref uint n, byte* paths, ref uint m, byte* modes, P top);
    [DllImport("user32")]
    static extern int DisplayConfigGetDeviceInfo(byte* b);
    [DllImport("dxgi")]
    static extern int CreateDXGIFactory1(ref Guid g, out P factory);
    [DllImport("d3d11")]
    static extern int D3D11CreateDevice(P adapter, int type, P mod, int flags, P levels, int count, int sdk, out P device, out int feature, out P context);
    static void Check(int hr)
    {
        if (hr < 0)
            M.ThrowExceptionForHR(hr);
    }

    static T Fn<T>(P p, int i)
    {
        return (T)(object)M.GetDelegateForFunctionPointer(M.ReadIntPtr(M.ReadIntPtr(p), 8 * i), typeof(T));
    }

    delegate int EnumObj(P p, uint i, out P t);
    delegate int Desc(P p, byte* b);
    delegate int Dup(P p, P dev, int flags, int n, int* fmts, out P dup);
    delegate int Acquire(P p, int ms, byte* info, out P res);
    delegate int EndFrame(P p);
    delegate void TexDesc(P p, int* d);
    delegate int CreateTex(P p, int* d, P init, out P t);
    delegate void Copy(P p, P dst, P src);
    delegate int Map(P p, P t, int sub, int mode, int flags, byte* map);
    delegate void Unmap(P p, P t, int sub);
    static P Query(P p, string id)
    {
        Guid g = new Guid(id);
        P r;
        Check(M.QueryInterface(p, ref g, out r));
        return r;
    }

    static void Release(params P[] list)
    {
        foreach (P p in list)
            if (p != P.Zero)
                M.Release(p);
    }

    static int White(string name)
    {
        uint n, m;
        CheckWin(GetDisplayConfigBufferSizes(2, out n, out m));
        byte* paths = stackalloc byte[(int)n * 72];
        byte* modes = stackalloc byte[(int)m * 64];
        CheckWin(QueryDisplayConfig(2, ref n, paths, ref m, modes, P.Zero));
        byte* b = stackalloc byte[84];
        int* d = (int*)b;
        for (int i = 0; i < n; i++)
        {
            byte* a = paths + i * 72;
            d[0] = 1;
            d[1] = 84;
            for (int j = 0; j < 12; j++)
                b[8 + j] = a[j];
            if (DisplayConfigGetDeviceInfo(b) != 0 || new string ((char*)(b + 20)) != name)
                continue;
            for (int j = 0; j < 12; j++)
                b[8 + j] = a[20 + j];
            d[0] = 9;
            d[1] = 32;
            CheckWin(DisplayConfigGetDeviceInfo(b));
            if ((d[5] & 2) == 0)
                return 0;
            d[0] = 11;
            d[1] = 24;
            CheckWin(DisplayConfigGetDeviceInfo(b));
            if (d[5] >= 1000)
                return d[5];
            break;
        }

        throw new Exception(L("無法讀取 SDR 白點") + " " + name);
    }

    static void CheckWin(int e)
    {
        if (e != 0)
            throw new System.ComponentModel.Win32Exception(e);
    }

    [ThreadStatic]
    static string report = "";
    static Bitmap Grab(Screen s)
    {
        int white = White(s.DeviceName);
        report = s.DeviceName + " white=" + white;
        P f = P.Zero, a = P.Zero, o = P.Zero;
        Guid g = new Guid("770aae78-f26f-4dba-a829-253c83d1b387");
        byte* buf = stackalloc byte[128];
        try
        {
            Check(CreateDXGIFactory1(ref g, out f));
            for (uint i = 0; Fn<EnumObj>(f, 12)(f, i, out a) == 0; i++)
            {
                try
                {
                    for (uint j = 0; Fn<EnumObj>(a, 7)(a, j, out o) == 0; j++)
                    {
                        try
                        {
                            Check(Fn<Desc>(o, 7)(o, buf));
                            if (new string ((char*)buf) == s.DeviceName)
                                return Read(a, o, white, s.Bounds, s.DeviceName);
                        }
                        finally
                        {
                            Release(o);
                        }
                    }
                }
                finally
                {
                    Release(a);
                }
            }
        }
        finally
        {
            Release(f);
        }

        throw new Exception(L("找不到顯示器"));
    }

    // Reuse device handles only. No duplication session or frame survives a capture.
    sealed class Device : IDisposable
    {
        public P dev, ctx;
        public Device(P a)
        {
            int fl;
            Check(D3D11CreateDevice(a, 0, P.Zero, 32, P.Zero, 0, 7, out dev, out fl, out ctx));
        }

        public void Dispose()
        {
            Release(ctx, dev);
            ctx = dev = P.Zero;
        }
    }

    static Dictionary<string, Device> devices = new Dictionary<string, Device>();
    static void ClearDevices()
    {
        lock (devices)
        {
            foreach (var d in devices.Values)
                d.Dispose();
            devices.Clear();
        }
    }

    static Bitmap Read(P a, P o, int white, Rectangle bounds, string name)
    {
        Device d;
        lock (devices)
            devices.TryGetValue(name, out d);
        if (d != null)
        {
            try
            {
                return ReadFrame(d.dev, d.ctx, o, white, bounds);
            }
            catch (COMException)
            {
                lock (devices)
                    devices.Remove(name);
                d.Dispose();
            }
        }

        d = new Device(a);
        lock (devices)
            devices[name] = d;
        return ReadFrame(d.dev, d.ctx, o, white, bounds);
    }

    static Bitmap ReadFrame(P dev, P ctx, P o, int white, Rectangle bounds)
    {
        P v = P.Zero, dup = P.Zero, res = P.Zero, tex = P.Zero, tmp = P.Zero;
        bool held = false, mapped = false;
        try
        {
            v = Query(o, "80A07424-AB52-42EB-833C-0C42FD282D98");
            int* fmt = stackalloc int[2];
            fmt[0] = 10;
            fmt[1] = 87;
            Check(Fn<Dup>(v, 26)(v, dev, 0, 2, fmt, out dup));
            byte* info = stackalloc byte[64];
            for (int k = 0; k < 12; k++)
            {
                int hr = Fn<Acquire>(dup, 8)(dup, 150, info, out res);
                if (hr == unchecked((int)0x887A0027))
                    continue;
                Check(hr);
                held = true;
                if (*(long*)info != 0)
                    break;
                Release(res);
                res = P.Zero;
                Fn<EndFrame>(dup, 14)(dup);
                held = false;
            }

            if (!held)
                throw new Exception(L("畫面擷取逾時"));
            tex = Query(res, "6f15aaf2-d208-4e89-9ab4-489535d34f9c");
            int* d = stackalloc int[11];
            Fn<TexDesc>(tex, 10)(tex, d);
            int w = d[0], h = d[1], format = d[4];
            report += " format=" + format + " " + w + "x" + h;
            if (w != bounds.Width || h != bounds.Height)
                throw new Exception(L("目前不支援旋轉的畫面"));
            if (format != 10 && (format != 87 || white > 0))
                throw new Exception(L("未取得可用的高精度畫面") + " " + report);
            d[7] = 3;
            d[8] = 0;
            d[9] = 0x20000;
            d[10] = 0;
            Check(Fn<CreateTex>(dev, 5)(dev, d, P.Zero, out tmp));
            Fn<Copy>(ctx, 47)(ctx, tmp, tex);
            byte* data = stackalloc byte[16];
            Check(Fn<Map>(ctx, 14)(ctx, tmp, 0, 1, 0, data));
            mapped = true;
            Bitmap pic = new Bitmap(w, h, PixelFormat.Format32bppRgb);
            BitmapData dest = pic.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, pic.PixelFormat);
            byte* lut = stackalloc byte[65536];
            for (int i = 0; i < 31744; i++)
            {
                int e = i >> 10;
                double x = (e == 0 ? i : (1024 + (i & 1023))) * Math.Pow(2, Math.Max(e, 1) - 25) * 1000 / Math.Max(1000, white);
                lut[i] = (byte)Math.Round(255 * (x >= 1 ? 1 : x <= 0.0031308 ? 12.92 * x : 1.055 * Math.Pow(x, 1 / 2.4) - 0.055));
            }

            for (int i = 31744; i < 65536; i++)
                lut[i] = (byte)(i < 32768 ? 255 : 0);
            P mapData = (P)data, table = (P)lut;
            Rows(h, delegate (int y)
            {
                byte* dataRow = (byte*)mapData;
                byte* values = (byte*)table;
                byte* src = *(byte**)dataRow + y * ((int*)dataRow)[2];
                uint* dst = (uint*)((byte*)dest.Scan0 + y * dest.Stride);
                if (format == 87)
                    Buffer.MemoryCopy(src, dst, w * 4, w * 4);
                else
                {
                    ushort* p = (ushort*)src;
                    for (int x = 0; x < w; x++, p += 4)
                        dst[x] = 0xff000000u | (uint)(values[p[0]] << 16 | values[p[1]] << 8 | values[p[2]]);
                }
            });
            pic.UnlockBits(dest);
            return pic;
        }
        finally
        {
            if (mapped)
                Fn<Unmap>(ctx, 15)(ctx, tmp, 0);
            if (held)
                Fn<EndFrame>(dup, 14)(dup);
            Release(tmp, tex, res, dup, v);
        }
    }

    Bitmap frame;
    Rectangle box;
    Rectangle area { get; set; }

    bool drag;
    static Snap[] panels;
    static Point anchor;
    static bool selecting, opening, busy, aborted, editKey;
    static NotifyIcon tray;
    static Hot hot;
    static System.Windows.Forms.Timer timer;
    static Editor editor;
    [DllImport("dwmapi")]
    static extern int DwmSetWindowAttribute(P hwnd, int attr, ref int val, int size);
    [DllImport("user32")]
    static extern bool ShowWindow(P h, int mode);
    [DllImport("user32")]
    static extern bool SetForegroundWindow(P h);
    [DllImport("user32")]
    static extern short GetAsyncKeyState(int vk);
    [DllImport("user32")]
    static extern uint GetDpiForWindow(P hwnd);
    static void NoFade(Form f)
    {
        int yes = 1;
        DwmSetWindowAttribute(f.Handle, 3, ref yes, 4);
    }

    Snap(Rectangle r, Bitmap pic)
    {
        area = r;
        frame = pic;
        Text = "SDR Snip Selection";
        AutoScaleMode = AutoScaleMode.None;
        StartPosition = FormStartPosition.Manual;
        FormBorderStyle = FormBorderStyle.None;
        Bounds = r;
        TopMost = true;
        ShowInTaskbar = false;
        Cursor = Cursors.Cross;
        NoFade(this);
        Bounds = r;
        Prepare();
        MouseDown += (o, e) =>
        {
            if (e.Button != MouseButtons.Left)
            {
                Cancel();
                return;
            }

            anchor = PointToScreen(e.Location);
            selecting = true;
            Capture = true;
        };
        MouseMove += (o, e) =>
        {
            if (selecting)
                MoveTo(PointToScreen(e.Location));
        };
        MouseUp += (o, e) =>
        {
            if (!selecting || e.Button != MouseButtons.Left)
                return;
            selecting = false;
            Capture = false;
            var rect = MoveTo(PointToScreen(e.Location));
            if (rect.Width < 2 || rect.Height < 2)
            {
                foreach (var a in panels)
                    a.SelectArea(Rectangle.Empty);
                return;
            }

            Finish(rect, editKey);
        };
        KeyDown += (o, e) =>
        {
            if (e.KeyCode == Keys.Escape)
                Cancel();
        };
    }

    static Rectangle MoveTo(Point p)
    {
        Rectangle r = Rectangle.FromLTRB(Math.Min(anchor.X, p.X), Math.Min(anchor.Y, p.Y), Math.Max(anchor.X, p.X), Math.Max(anchor.Y, p.Y));
        // At a monitor's outer edge the pointer cannot move one pixel past the last column/row.
        foreach (var f in panels)
        {
            if (r.Width > 0 && r.Right == f.area.Right - 1 && (f.area.Contains(anchor) && anchor.X == r.Right || f.area.Contains(p) && p.X == r.Right))
                r.Width++;
            if (r.Height > 0 && r.Bottom == f.area.Bottom - 1 && (f.area.Contains(anchor) && anchor.Y == r.Bottom || f.area.Contains(p) && p.Y == r.Bottom))
                r.Height++;
        }

        foreach (var f in panels)
        {
            Rectangle a = Rectangle.Intersect(f.area, r);
            if (a.Width <= 0 || a.Height <= 0)
                a = Rectangle.Empty;
            else
                a.Offset(-f.area.X, -f.area.Y);
            f.SelectArea(a);
        }

        return r;
    }

    void SelectArea(Rectangle value)
    {
        Rectangle old = box;
        box = value;
        drag = !box.IsEmpty;
        if (old == box)
            return;
        if (old.IsEmpty || box.IsEmpty)
        {
            Invalidate(Rectangle.Inflate(old.IsEmpty ? box : old, 2, 2));
            return;
        }

        Rectangle big = Rectangle.Union(old, box), mid = Rectangle.Intersect(old, box);
        big.Inflate(1, 1);
        mid.Inflate(-1, -1);
        if (mid.Width > 0 && mid.Height > 0)
        {
            if (old.Left == box.Left)
                mid.X = big.Left;
            if (old.Top == box.Top)
                mid.Y = big.Top;
            mid = Rectangle.FromLTRB(mid.Left, mid.Top, old.Right == box.Right ? big.Right : Math.Min(old.Right, box.Right) - 1, old.Bottom == box.Bottom ? big.Bottom : Math.Min(old.Bottom, box.Bottom) - 1);
        }

        if (mid.Width <= 0 || mid.Height <= 0)
            Invalidate(big);
        else
        {
            Invalidate(Rectangle.FromLTRB(big.Left, big.Top, big.Right, mid.Top));
            Invalidate(Rectangle.FromLTRB(big.Left, mid.Bottom, big.Right, big.Bottom));
            Invalidate(Rectangle.FromLTRB(big.Left, mid.Top, mid.Left, mid.Bottom));
            Invalidate(Rectangle.FromLTRB(mid.Right, mid.Top, big.Right, mid.Bottom));
        }
    }

    [DllImport("gdi32")]
    static extern P CreateCompatibleDC(P dc);
    [DllImport("gdi32")]
    static extern P CreateDIBSection(P dc, int* info, int usage, out P bits, P file, int offset);
    [DllImport("gdi32")]
    static extern P SelectObject(P dc, P obj);
    [DllImport("gdi32")]
    static extern bool DeleteObject(P obj);
    [DllImport("gdi32")]
    static extern bool DeleteDC(P dc);
    [DllImport("gdi32")]
    static extern bool BitBlt(P dst, int x, int y, int w, int h, P src, int sx, int sy, int rop);
    [DllImport("gdi32")]
    static extern bool GdiFlush();
    P dc, bmp, prior;
    void Prepare()
    {
        int w = frame.Width, h = frame.Height;
        int* info = stackalloc int[12];
        for (int i = 0; i < 12; i++)
            info[i] = 0;
        info[0] = 40;
        info[1] = w;
        info[2] = -2 * h;
        info[3] = 1 | (32 << 16);
        dc = CreateCompatibleDC(P.Zero);
        P bits;
        bmp = CreateDIBSection(dc, info, 0, out bits, P.Zero, 0);
        if (bmp == P.Zero || dc == P.Zero)
        {
            Free();
            throw new Exception(L("無法分配框選畫面"));
        }

        prior = SelectObject(dc, bmp);
        var d = frame.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, frame.PixelFormat);
        try
        {
            Rows(h, delegate (int y)
            {
                uint* src = (uint*)((byte*)d.Scan0 + y * d.Stride);
                uint* dst = (uint*)bits + y * w;
                uint* dark = dst + w * h;
                Buffer.MemoryCopy(src, dst, w * 4, w * 4);
                for (int x = 0; x < w; x++)
                {
                    uint c = src[x];
                    dark[x] = ((((c & 0xff00ff) * 170) >> 8) & 0xff00ff) | ((((c & 0xff00) * 170) >> 8) & 0xff00);
                }
            });
        }
        finally
        {
            frame.UnlockBits(d);
        }
    }

    static void Rows(int h, Action<int> line)
    {
        int n = Math.Min(Environment.ProcessorCount, 8);
        System.Threading.Tasks.Parallel.For(0, n, i =>
        {
            for (int y = h * i / n; y < h * (i + 1) / n; y++)
                line(y);
        });
    }

    void Free()
    {
        if (dc != P.Zero)
        {
            SelectObject(dc, prior);
            DeleteDC(dc);
            dc = P.Zero;
        }

        if (bmp != P.Zero)
        {
            DeleteObject(bmp);
            bmp = P.Zero;
        }
    }

    protected override void Dispose(bool disposing)
    {
        Free();
        base.Dispose(disposing);
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
    }

    [DllImport("user32")]
    static extern int FrameRect(P dc, int* rect, P brush);
    [DllImport("gdi32")]
    static extern P CreateSolidBrush(uint color);
    void Blit(P target, Rectangle clip, int l, int t, int r, int b, bool dim)
    {
        Rectangle a = Rectangle.Intersect(clip, Rectangle.FromLTRB(l, t, r, b));
        if (a.Width > 0 && a.Height > 0)
            BitBlt(target, a.X, a.Y, a.Width, a.Height, dc, a.X, a.Y + (dim ? frame.Height : 0), 0xCC0020);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        P target = g.GetHdc();
        Rectangle c = e.ClipRectangle;
        try
        {
            int w = frame.Width, h = frame.Height;
            if (!drag)
                Blit(target, c, 0, 0, w, h, true);
            else
            {
                Blit(target, c, 0, 0, w, box.Top, true);
                Blit(target, c, 0, box.Bottom, w, h, true);
                Blit(target, c, 0, box.Top, box.Left, box.Bottom, true);
                Blit(target, c, box.Right, box.Top, w, box.Bottom, true);
                Blit(target, c, box.Left, box.Top, box.Right, box.Bottom, false);
                int* r = stackalloc int[4];
                r[0] = box.Left;
                r[1] = box.Top;
                r[2] = box.Right + 1;
                r[3] = box.Bottom + 1;
                P brush = CreateSolidBrush(0xffbf00);
                FrameRect(target, r, brush);
                DeleteObject(brush);
            }
        }
        finally
        {
            g.ReleaseHdc(target);
        }

        GdiFlush();
    }

    static Bitmap Crop(Rectangle r)
    {
        // Screen rectangles are in physical virtual-desktop pixels, including negative origins.
        // Keep the opaque clipboard fast path when the selection has no uncovered pixels.
        long coverage = 0;
        foreach (var f in panels)
        {
            var a = Rectangle.Intersect(f.area, r);
            coverage += (long)a.Width * a.Height;
        }

        bool gaps = coverage < (long)r.Width * r.Height;
        var b = new Bitmap(r.Width, r.Height, gaps ? PixelFormat.Format32bppArgb : PixelFormat.Format32bppRgb);
        try
        {
            using (var g = Graphics.FromImage(b))
            {
                g.CompositingMode = CompositingMode.SourceCopy;
                if (gaps)
                    g.Clear(Color.FromArgb(0));
                foreach (var f in panels)
                {
                    var a = Rectangle.Intersect(f.area, r);
                    if (a.Width <= 0 || a.Height <= 0)
                        continue;
                    g.DrawImage(f.frame, new Rectangle(a.X - r.X, a.Y - r.Y, a.Width, a.Height), new Rectangle(a.X - f.area.X, a.Y - f.area.Y, a.Width, a.Height), GraphicsUnit.Pixel);
                }
            }

            return b;
        }
        catch
        {
            b.Dispose();
            throw;
        }
    }

    static void CopyPic(Bitmap b)
    {
        if (Image.IsAlphaPixelFormat(b.PixelFormat))
        {
            AlphaClipboard.Write(b, hot.Handle);
            return;
        }

        Clipboard.SetDataObject(new DataObject(DataFormats.Bitmap, b), true, 10, 50);
    }

    // CF_BITMAP discards alpha. Supply PNG first, and a native 32-bit DIBV5 for Windows clients.
    static class AlphaClipboard
    {
        [DllImport("user32", CharSet = CharSet.Unicode)]
        static extern uint RegisterClipboardFormat(string name);
        [DllImport("user32")]
        static extern bool OpenClipboard(P owner);
        [DllImport("user32")]
        static extern bool CloseClipboard();
        [DllImport("user32")]
        static extern bool EmptyClipboard();
        [DllImport("user32")]
        static extern P SetClipboardData(uint format, P handle);
        [DllImport("kernel32")]
        static extern P GlobalAlloc(uint flags, UIntPtr length);
        [DllImport("kernel32")]
        static extern P GlobalLock(P mem);
        [DllImport("kernel32")]
        static extern bool GlobalUnlock(P mem);
        [DllImport("kernel32")]
        static extern P GlobalFree(P mem);
        static P Block(int length, Action<P> write)
        {
            P mem = GlobalAlloc(0x42, (UIntPtr)(uint)length); // movable, zero-filled
            if (mem == P.Zero)
                throw new OutOfMemoryException();
            try
            {
                P ptr = GlobalLock(mem);
                if (ptr == P.Zero)
                    throw new OutOfMemoryException();
                try
                {
                    write(ptr);
                }
                finally
                {
                    GlobalUnlock(mem);
                }

                return mem;
            }
            catch
            {
                GlobalFree(mem);
                throw;
            }
        }

        static P Dib(Bitmap b)
        {
            int stride = checked(4 * b.Width), bytes = checked(stride * b.Height);
            return Block(checked(124 + bytes), delegate (P ptr)
            {
                uint* h = (uint*)ptr;
                h[0] = 124;
                h[1] = (uint)b.Width;
                h[2] = (uint)b.Height;
                h[3] = 0x00200001;
                h[4] = 3;
                h[5] = (uint)bytes;
                h[10] = 0xff0000;
                h[11] = 0xff00;
                h[12] = 0xff;
                h[13] = 0xff000000;
                h[14] = 0x73524742;
                h[27] = 4; // sRGB, images
                var data = b.LockBits(new Rectangle(Point.Empty, b.Size), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
                try
                {
                    byte* first = (byte*)ptr + 124;
                    for (int y = 0; y < b.Height; y++)
                        Buffer.MemoryCopy((byte*)data.Scan0 + y * data.Stride, first + (b.Height - 1 - y) * stride, stride, stride);
                }
                finally
                {
                    b.UnlockBits(data);
                }
            });
        }

        internal static void Write(Bitmap b, P owner)
        {
            uint format = RegisterClipboardFormat("PNG");
            if (format == 0)
                throw new ExternalException(L("無法複製圖片。"));
            P png = P.Zero, dib = P.Zero;
            try
            {
                using (var stream = new MemoryStream())
                {
                    b.Save(stream, ImageFormat.Png);
                    int length = checked((int)stream.Length);
                    png = Block(length, ptr => M.Copy(stream.GetBuffer(), 0, ptr, length));
                }

                dib = Dib(b);
                for (int i = 0; !OpenClipboard(owner); i++)
                {
                    if (i >= 10)
                        throw new ExternalException(L("剪貼簿忙碌，請稍後再試。"));
                    Thread.Sleep(50);
                }

                try
                {
                    if (!EmptyClipboard())
                        throw new ExternalException(L("無法複製圖片。"));
                    if (SetClipboardData(format, png) != P.Zero)
                        png = P.Zero;
                    if (SetClipboardData(17, dib) != P.Zero)
                        dib = P.Zero;
                    if (png != P.Zero && dib != P.Zero)
                        throw new ExternalException(L("無法複製圖片。"));
                }
                finally
                {
                    CloseClipboard();
                }
            }
            finally
            {
                if (png != P.Zero)
                    GlobalFree(png);
                if (dib != P.Zero)
                    GlobalFree(dib);
            }
        }
    }

    [DllImport("user32")]
    static extern P BeginDeferWindowPos(int count);
    [DllImport("user32")]
    static extern P DeferWindowPos(P h, P win, P after, int x, int y, int w, int height, int flags);
    [DllImport("user32")]
    static extern bool EndDeferWindowPos(P h);
    static void HideAll()
    {
        selecting = false;
        if (panels != null)
        {
            var batch = BeginDeferWindowPos(panels.Length);
            foreach (var f in panels)
                if (f != null && !f.IsDisposed && batch != P.Zero)
                    batch = DeferWindowPos(batch, f.Handle, P.Zero, 0, 0, 0, 0, 0x97);
            if (batch == P.Zero || !EndDeferWindowPos(batch))
                foreach (var f in panels)
                    if (f != null && !f.IsDisposed)
                        ShowWindow(f.Handle, 0);
        }

        if (hot != null)
            hot.Watch(false);
    }

    static void Cleanup()
    {
        if (panels != null)
            foreach (var f in panels)
                if (f != null)
                {
                    f.Dispose();
                    f.frame.Dispose();
                }

        panels = null;
        busy = false;
    }

    static bool wasVisible;
    static Editor fromEditor;
    static bool reopen;
    [DllImport("user32")]
    static extern bool IsWindowVisible(P h);
    [DllImport("dwmapi")]
    static extern int DwmFlush();
    [DllImport("user32", CharSet = CharSet.Unicode)]
    static extern P FindWindow(string cls, string name);
    [DllImport("user32")]
    static extern bool PostMessage(P hwnd, int msg, P w, P l);
    const string HostName = "SDRSnip_Studio_UI_57AF821E";
    const int OpenMessage = 0x8097;
    static void Display(Editor page, bool front)
    {
        if (page == null || page.IsDisposed)
            return;
        if (front && page.WindowState == FormWindowState.Minimized)
            ShowWindow(page.Handle, 9);
        if (!page.Visible)
            page.Show();
        if (!IsWindowVisible(page.Handle))
            ShowWindow(page.Handle, front ? 5 : 4);
        if (front)
        {
            if (!Array.Exists(Screen.AllScreens, s => s.WorkingArea.IntersectsWith(page.Bounds)))
            {
                var work = Screen.FromPoint(Cursor.Position).WorkingArea;
                page.Location = new Point(work.X + 16, work.Y + 16);
            }

            page.BringToFront();
            page.Activate();
            SetForegroundWindow(page.Handle);
        }
    }

    static void Present(Bitmap shot, Rectangle work)
    {
        if (editor != null && !editor.IsDisposed)
        {
            if (shot != null)
                editor.LoadShot(shot);
            Display(editor, true);
            return;
        }

        Editor page = null;
        try
        {
            page = new Editor(shot, work);
            page.FormClosed += delegate
            {
                if (editor == page)
                    editor = null;
            };
            editor = page;
            Display(page, true);
            page.BeginInvoke((Action)delegate
            {
                if (!page.IsDisposed && !busy && !IsWindowVisible(page.Handle))
                    Display(page, true);
            });
        }
        catch
        {
            if (page != null)
            {
                page.Dispose();
            }
            else if (shot != null)
                shot.Dispose();
            if (editor == page)
                editor = null;
            throw;
        }
    }

    static void OpenStudio()
    {
        if (preferences != null && !preferences.IsDisposed)
        {
            preferences.Activate();
            return;
        }

        if (busy)
        {
            reopen = true;
            return;
        }

        try
        {
            if (editor != null && editor.IsDisposed)
                editor = null;
            if (recent != null)
            {
                EditNotification();
                return;
            }

            if (editor != null)
                Display(editor, true);
            else
                Present(null, Screen.FromPoint(Cursor.Position).WorkingArea);
        }
        catch (Exception ex)
        {
            Error(ex);
        }
    }

    static void RestorePages(bool focus)
    {
        var target = fromEditor;
        fromEditor = null;
        if (wasVisible && target != null && !target.IsDisposed && !IsWindowVisible(target.Handle))
            Display(target, focus);
        wasVisible = false;
        if (reopen)
        {
            reopen = false;
            OpenStudio();
        }
    }

    static void NewCapture(Editor sender)
    {
        if (busy)
            return;
        fromEditor = sender;
        Shoot(true);
    }

    static void Cancel()
    {
        if (!busy)
            return;
        if (opening)
        {
            aborted = true;
            return;
        }

        try
        {
            HideAll();
        }
        finally
        {
            Cleanup();
            RestorePages(true);
        }
    }

    static void Finish(Rectangle r, bool edit)
    {
        HideAll();
        Bitmap shot = null;
        var target = fromEditor;
        var work = Screen.FromPoint(Cursor.Position).WorkingArea;
        try
        {
            try
            {
                shot = Crop(r);
            }
            finally
            {
                Cleanup();
            }

            if (edit)
            {
                ForgetSnip();
                if (target != null)
                    try
                    {
                        CopyPic(shot);
                    }
                    catch (ExternalException)
                    {
                        tray.ShowBalloonTip(2000, L("截圖已開啟"), L("剪貼簿忙碌，請在編輯器按複製。"), ToolTipIcon.Info);
                    }

                var pic = shot;
                shot = null;
                Present(pic, work);
            }
            else
            {
                CopyPic(shot);
                var pending = shot;
                shot = null;
                NotifyCopied(pending);
            }
        }
        catch (Exception ex)
        {
            Error(ex);
        }
        finally
        {
            if (shot != null)
                shot.Dispose();
            RestorePages(false);
        }
    }

    static void Error(Exception e)
    {
        MessageBox.Show(e.GetBaseException().Message, "SDRSnip");
    }

    static System.Windows.Forms.Timer idle;
    static Bitmap recent;
    // The editor owns an already displayed shot. A notification for that shot
    // should only raise its window, never reload the pixels over new annotations.
    static Editor recentPage;
    static bool HasRecent
    {
        get
        {
            return recent != null || (recentPage != null && !recentPage.IsDisposed);
        }
    }

    static System.Windows.Forms.Timer expiry;
    static Windows.UI.Notifications.ToastNotification activeToast;
    static Windows.UI.Notifications.ToastNotifier notifier;
    static int version;
    const int EditMessage = 0x8098;
    const string AppId = "SDRSnip.Studio";
    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    static extern int SetCurrentProcessExplicitAppUserModelID(string appId);
    static void ForgetSnip()
    {
        version++;
        recentPage = null;
        if (expiry != null)
        {
            expiry.Stop();
            expiry.Dispose();
            expiry = null;
        }

        if (recent != null)
        {
            recent.Dispose();
            recent = null;
        }

        if (activeToast != null)
        {
            try
            {
                notifier.Hide(activeToast);
            }
            catch
            {
            }

            activeToast = null;
        }
    }

    static void NotifyCopied(Bitmap pic)
    {
        ForgetSnip();
        if (editor != null && !editor.IsDisposed && editor.Enabled && (editor.Visible || (wasVisible && editor == fromEditor)))
        {
            editor.LoadShot(pic);
            recentPage = editor;
        }
        else
            recent = pic;
        expiry = new System.Windows.Forms.Timer
        {
            Interval = once ? 30000 : 300000
        };
        expiry.Tick += delegate
        {
            ForgetSnip();
        };
        expiry.Start();
        try
        {
            if (notifier == null)
                notifier = Windows.UI.Notifications.ToastNotificationManager.CreateToastNotifier(AppId);
            var xml = new Windows.Data.Xml.Dom.XmlDocument();
            xml.LoadXml("<toast><visual><binding template='ToastGeneric'><text>" + System.Security.SecurityElement.Escape(L("截圖已複製到剪貼簿")) + "</text><text>" + System.Security.SecurityElement.Escape(L("點一下即可編輯與標註。")) + "</text></binding></visual><audio silent='true'/></toast>");
            int id = version;
            P hwnd = hot.Handle;
            activeToast = new Windows.UI.Notifications.ToastNotification(xml);
            activeToast.Tag = "RecentSnip";
            activeToast.ExpirationTime = DateTimeOffset.Now.AddMilliseconds(expiry.Interval);
            activeToast.Activated += delegate
            {
                PostMessage(hwnd, EditMessage, new P(id), P.Zero);
            };
            notifier.Show(activeToast);
        }
        catch
        {
            activeToast = null;
            tray.ShowBalloonTip(5000, L("截圖已複製到剪貼簿"), L("點一下即可編輯與標註。"), ToolTipIcon.None);
        }
    }

    static void EditNotification()
    {
        if (!HasRecent || busy)
            return;
        if (preferences != null && !preferences.IsDisposed)
        {
            preferences.Activate();
            return;
        }

        var pic = recent;
        recent = null;
        ForgetSnip();
        try
        {
            Present(pic, Screen.FromPoint(Cursor.Position).WorkingArea);
        }
        catch (Exception e)
        {
            Error(e);
        }
    }

    static void Shoot(bool forceEdit = false)
    {
        if (busy)
            return;
        bool hasEditor = editor != null && !editor.IsDisposed;
        if (hasEditor)
            editor.ClearPending();
        if (hasEditor && (forceEdit || editor.ContainsFocus))
        {
            if (!editor.Enabled)
                return;
            fromEditor = editor;
            wasVisible = editor.Visible && !editor.IsMinimized;
            if (wasVisible)
            {
                editor.Hide();
                DwmFlush();
            }
        }

        if (idle == null)
        {
            idle = new System.Windows.Forms.Timer
            {
                Interval = 180000
            };
            idle.Tick += delegate
            {
                if (!busy)
                {
                    idle.Stop();
                    ClearDevices();
                }
            };
        }

        idle.Stop();
        idle.Start();
        busy = true;
        opening = true;
        aborted = false;
        editKey = forceEdit;
        selecting = false;
        Screen[] screens = Screen.AllScreens;
        var pics = new Bitmap[screens.Length];
        hot.Watch(true);
        GetAsyncKeyState(27);
        var task = System.Threading.Tasks.Task.Factory.StartNew(() => System.Threading.Tasks.Parallel.For(0, screens.Length, i =>
        {
            pics[i] = Grab(screens[i]);
        }));
        timer = new System.Windows.Forms.Timer
        {
            Interval = 8
        };
        timer.Tick += delegate
        {
            if ((GetAsyncKeyState(27) & 0x8001) != 0)
                aborted = true;
            if (!task.IsCompleted)
                return;
            timer.Stop();
            timer.Dispose();
            opening = false;
            try
            {
                if (task.IsFaulted)
                {
                    var err = task.Exception;
                    if (!aborted)
                        throw err;
                }

                if (aborted)
                {
                    Cancel();
                    return;
                }

                panels = new Snap[screens.Length];
                Snap active = null;
                for (int i = 0; i < screens.Length; i++)
                {
                    var f = panels[i] = new Snap(screens[i].Bounds, pics[i]);
                    pics[i] = null;
                    if (f.area.Contains(Cursor.Position))
                        active = f;
                }

                if ((GetAsyncKeyState(27) & 0x8001) != 0)
                {
                    Cancel();
                    return;
                }

                foreach (var f in panels)
                {
                    f.Show();
                    f.Bounds = f.area;
                }

                SetForegroundWindow((active ?? panels[0]).Handle);
            }
            catch (Exception e)
            {
                Cancel();
                Error(e);
            }
            finally
            {
                foreach (var p in pics)
                    if (p != null)
                        p.Dispose();
            }
        };
        timer.Start();
    }

    [DllImport("user32", SetLastError = true)]
    static extern bool RegisterHotKey(P h, int id, int flags, int key);
    [DllImport("user32")]
    static extern bool UnregisterHotKey(P h, int id);
    class Hot : NativeWindow, IDisposable
    {
        bool watching;
        int active = 1;
        public bool Registered { get; private set; }

        public Hot()
        {
            CreateHandle(new CreateParams { Caption = once ? null : HostName });
            Registered = once || RegisterHotKey(Handle, active, mod | 0x4000, keyCode);
        }

        // Hold the old registration until both the new shortcut and settings are committed.
        public void Change(int flags, int key, Action save)
        {
            if (Registered && flags == mod && key == keyCode)
            {
                save();
                return;
            }

            int next = active == 1 ? 3 : 1; // 2 belongs to Escape during area selection.
            if (!RegisterHotKey(Handle, next, flags | 0x4000, key))
                throw new InvalidOperationException(L("快捷鍵已被占用或無法使用，請在設定中選擇其他組合。"));
            try
            {
                save();
            }
            catch
            {
                UnregisterHotKey(Handle, next);
                throw;
            }

            if (Registered)
                UnregisterHotKey(Handle, active);
            active = next;
            Registered = true;
            mod = flags;
            keyCode = key;
        }

        public void Watch(bool enable)
        {
            if (enable && !watching)
                watching = RegisterHotKey(Handle, 2, 0x4000, 27);
            if (!enable && watching)
            {
                UnregisterHotKey(Handle, 2);
                watching = false;
            }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == EditMessage)
            {
                if (m.WParam.ToInt32() == version)
                    EditNotification();
            }
            else if (m.Msg == OpenMessage)
                OpenStudio();
            else if (m.Msg == 786)
            {
                if (m.WParam.ToInt32() == 2)
                    Cancel();
                else if (m.WParam.ToInt32() == active && preferences == null)
                    Shoot();
            }
            else
                base.WndProc(ref m);
        }

        public void Dispose()
        {
            Watch(false);
            if (Registered)
                UnregisterHotKey(Handle, active);
            DestroyHandle();
        }
    }

    enum Tool
    {
        Move,
        Pen,
        Marker,
        Eraser,
        Line,
        Box,
        Oval,
        Text
    }

    class Mark
    {
        public Tool kind;
        public Color color;
        public float size;
        public string label = "", family = "Microsoft JhengHei UI";
        public bool bold, italic;
        public List<PointF> pts = new List<PointF>();
        public Mark Clone()
        {
            var m = (Mark)MemberwiseClone();
            m.pts = new List<PointF>(pts);
            return m;
        }

        public void Translate(float x, float y)
        {
            for (int i = 0; i < pts.Count; i++)
                pts[i] = new PointF(pts[i].X + x, pts[i].Y + y);
        }

        public GraphicsPath Outline()
        {
            var path = new GraphicsPath();
            var a = pts[0];
            var b = pts[pts.Count - 1];
            var r = new RectangleF(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Max(1, Math.Abs(a.X - b.X)), Math.Max(1, Math.Abs(a.Y - b.Y)));
            switch (kind)
            {
                case Tool.Oval:
                    path.AddEllipse(r);
                    break;
                case Tool.Box:
                    path.AddRectangle(r);
                    break;
                case Tool.Text:
                    if (label.Length == 0)
                        break;
                    try
                    {
                        using (var ff = new FontFamily(family))
                        {
                            FontStyle s = bold ? FontStyle.Bold : FontStyle.Regular;
                            if (!ff.IsStyleAvailable(s))
                                s = FontStyle.Regular;
                            bool shear = italic && !ff.IsStyleAvailable(s | FontStyle.Italic);
                            if (italic && !shear)
                                s |= FontStyle.Italic;
                            path.AddString(label, ff, (int)s, size, a, StringFormat.GenericTypographic);
                            if (bold && (s & FontStyle.Bold) == 0)
                                using (var extra = (GraphicsPath)path.Clone())
                                using (var delta = new Matrix())
                                {
                                    delta.Translate(Math.Max(.5f, size * .028f), 0);
                                    extra.Transform(delta);
                                    path.FillMode = FillMode.Winding;
                                    path.AddPath(extra, false);
                                }

                            if (shear)
                                using (var matrix = new Matrix(1, 0, -.21f, 1, .21f * (a.Y + size * .86f), 0))
                                    path.Transform(matrix);
                        }
                    }
                    catch (ArgumentException)
                    {
                        using (var ff = new FontFamily("Microsoft JhengHei UI"))
                            path.AddString(label, ff, bold ? 1 : 0, size, a, StringFormat.GenericTypographic);
                    }

                    break;
                case Tool.Line:
                    path.AddLine(a, b);
                    break;
                default:
                    if (pts.Count > 1)
                        path.AddLines(pts.ToArray());
                    else
                        path.AddLine(a, new PointF(a.X + .02f, a.Y));
                    break;
            }

            return path;
        }

        public RectangleF Bounds()
        {
            using (var p = Outline())
            {
                RectangleF r = p.GetBounds();
                if (kind != Tool.Text)
                    r.Inflate(size / 2, size / 2);
                return r;
            }
        }

        public void Render(Graphics g)
        {
            using (var p = Outline())
            {
                if (kind == Tool.Text)
                {
                    using (var b = new SolidBrush(color))
                        g.FillPath(b, p);
                    return;
                }

                using (var pen = new Pen(kind == Tool.Marker ? Color.FromArgb(102, color) : color, size))
                {
                    pen.LineJoin = LineJoin.Round;
                    pen.StartCap = pen.EndCap = LineCap.Round;
                    g.DrawPath(pen, p);
                }
            }
        }

        public bool Hit(PointF pos, float reach)
        {
            using (var p = Outline())
            {
                if (kind == Tool.Text)
                {
                    var r = p.GetBounds();
                    r.Inflate(reach / 2, reach / 2);
                    return r.Contains(pos);
                }

                using (var pen = new Pen(Color.Black, size + reach))
                    return p.IsOutlineVisible(pos, pen);
            }
        }
    }

    class Canvas : Panel
    {
        public Canvas()
        {
            DoubleBuffered = true;
            ResizeRedraw = true;
        }
    }

    class Editor : Form
    {
        static Color C(int n)
        {
            return Color.FromArgb(255, n >> 16, (n >> 8) & 255, n & 255);
        }

        static Color bg, panel, top, border, bright, soft, accent, focus;
        static void Colors()
        {
            bg = Tone(0x17191e, 0xe8ecf1);
            panel = Tone(0x22252c, 0xffffff);
            top = Tone(0x1e2127, 0xf8fafc);
            border = Tone(0x343840, 0xd6dce5);
            bright = Tone(0xeff1f5, 0x182334);
            soft = Tone(0xadb4c1, 0x516073);
            accent = Tone(0x69e1c0, 0x175eac);
            focus = Tone(0x224640, 0xd9eaff);
        }

        public void ApplyTheme()
        {
            Colors();
            DropPreview();
            BackColor = pad.BackColor = search.BackColor = bg;
            header.BackColor = foot.BackColor = top;
            rail.BackColor = opts.BackColor = panel;
            input.BackColor = Tone(0x2d333c, 0xeff3f9);
            entry.BackColor = num.BackColor = Tone(0x303640, 0xe8edf5);
            fonts.BackColor = picker.BackColor = Tone(0x30343e, 0xffffff);
            fonts.ForeColor = entry.ForeColor = num.ForeColor = search.ForeColor = bright;
            int dark = light ? 0 : 1;
            DwmSetWindowAttribute(Handle, 20, ref dark, 4);
            Invalidate(true);
        }

        static readonly Color[] palette =
        {
            C(0xff505e),
            C(0xff993e),
            C(0xffdf44),
            C(0x42d99a),
            C(0x4ea3ff),
            C(0xaa87ff),
            Color.White,
            C(0x121417)
        };
        static readonly string[] names =
        {
            "移動",
            "畫筆",
            "螢光筆",
            "橡皮擦",
            "直線",
            "矩形",
            "橢圓",
            "文字"
        };
        static readonly string[] icons =
        {
            "hand",
            "pen",
            "marker",
            "eraser",
            "line",
            "box",
            "oval",
            "type"
        };
        static readonly string[] keys =
        {
            "V",
            "P",
            "H",
            "E",
            "L",
            "R",
            "O",
            "T"
        };
        const int RailWidth = 42;
        static readonly int[] ypos =
        {
            8,
            53,
            89,
            125,
            170,
            206,
            242,
            287
        };
        Bitmap src;
        Canvas pad = new Canvas(), header = new Canvas(), rail = new Canvas(), opts = new Canvas(), foot = new Canvas(), input = new Canvas();
        ToolTip tips = new ToolTip
        {
            InitialDelay = 300,
            ReshowDelay = 100
        };
        List<Mark> marks = new List<Mark>();
        Stack<List<Mark>> undo = new Stack<List<Mark>>(), redo = new Stack<List<Mark>>();
        Tool mode = Tool.Pen;
        Mark current, typing, origin;
        int selected = -1, editing = -1, thick = 4, marker = 24, pointSize = 36;
        string face = "Microsoft JhengHei UI";
        bool bold, italic, changing, erasing, changed, panning, fit = true, dragging;
        float z = 1, dx, dy, k = 1;
        Point prev;
        PointF initial;
        Color ink = palette[0], high = palette[2];
        TextBox entry = new TextBox(), num = new TextBox();
        ListBox fonts = new ListBox();
        Canvas picker = new Canvas();
        TextBox search = new TextBox();
        Tile faceButton;
        List<string> fontNames = new List<string>();
        Tile[] tools = new Tile[8], colors = new Tile[8];
        Tile back, forward, save, copy, plus, minus, percent, fitButton, custom, bi, it, remove, ok, cancel, less, more;
        Font small, normal, title;
        int S(float v)
        {
            return (int)Math.Round(v * k);
        }

        Mark Selected
        {
            get
            {
                return selected >= 0 && selected < marks.Count ? marks[selected] : null;
            }
        }

        Tool Context
        {
            get
            {
                return typing != null ? Tool.Text : Selected != null ? Selected.kind : mode;
            }
        }

        bool IsText
        {
            get
            {
                return Context == Tool.Text;
            }
        }

        Color Ink
        {
            get
            {
                return Context == Tool.Marker ? high : ink;
            }
        }

        int Amount
        {
            get
            {
                return IsText ? pointSize : Context == Tool.Marker ? marker : thick;
            }
        }

        static GraphicsPath Round(RectangleF r, float radius)
        {
            var path = new GraphicsPath();
            float d = radius * 2;
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        static void Fill(Graphics g, Color c, Rectangle r, int radius)
        {
            using (var p = Round(r, radius))
            using (var b = new SolidBrush(c))
                g.FillPath(b, p);
        }

        static void LabelAt(Graphics g, string text, Font font, Color c, Rectangle r, bool center)
        {
            TextRenderer.DrawText(g, text, font, r, c, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | (center ? TextFormatFlags.HorizontalCenter : TextFormatFlags.Left));
        }

        class Tile : Control
        {
            public Editor host;
            public bool on, hover, primary, subtle;
            public string icon = "", caption = "";
            public Color dot = Color.Empty;
            public Action action;
            public Tile()
            {
                DoubleBuffered = true;
                Cursor = Cursors.Hand;
                TabStop = false;
                SetStyle(ControlStyles.Selectable, false);
            }

            protected override void OnMouseEnter(EventArgs e)
            {
                hover = true;
                Invalidate();
            }

            protected override void OnMouseLeave(EventArgs e)
            {
                hover = false;
                Invalidate();
            }

            protected override void OnClick(EventArgs e)
            {
                if (Enabled)
                    action();
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                Color fg = !Enabled ? Tone(0x656b76, 0xa3adbb) : primary ? Tone(0x102822, 0xffffff) : on ? accent : bright;
                var rect = ClientRectangle;
                if (primary || subtle || (on && dot.IsEmpty) || hover)
                    Fill(g, primary ? (hover ? Tone(0x8befd2, 0x124c8d) : accent) : on ? focus : hover ? Tone(0x3a404b, 0xdbe4ef) : Tone(0x30343e, 0xe9eef5), rect, host.S(7));
                if (!dot.IsEmpty)
                {
                    float rad = host.S(8), x = Width / 2f, y = Height / 2f;
                    using (var b = new SolidBrush(dot))
                        g.FillEllipse(b, x - rad, y - rad, 2 * rad, 2 * rad);
                    if (dot.GetBrightness() < .12 || (light && dot.GetBrightness() > .94))
                        g.DrawEllipse(Pens.DimGray, x - rad, y - rad, 2 * rad, 2 * rad);
                    if (on)
                        using (var p = new Pen(bright, 1.5f * host.k))
                            g.DrawEllipse(p, x - rad - 3 * host.k, y - rad - 3 * host.k, 2 * rad + 6 * host.k, 2 * rad + 6 * host.k);
                    return;
                }

                if (icon == "font")
                {
                    LabelAt(g, caption, host.normal, fg, new Rectangle(host.S(10), 0, Width - host.S(35), Height), false);
                    int x = Width - host.S(16), y = Height / 2;
                    using (var p = new Pen(soft, 1.5f * host.k))
                    {
                        g.DrawLines(p, new[] { new Point(x - host.S(4), y - host.S(2)), new Point(x, y + host.S(2)), new Point(x + host.S(4), y - host.S(2)) });
                    }

                    return;
                }

                if (icon != "")
                {
                    float d = host.k * (Parent == host.rail ? .84f : 1f);
                    var state = g.Save();
                    g.TranslateTransform(caption == "" ? (Width - 24 * d) / 2 : host.S(10), (Height - 24 * d) / 2);
                    g.ScaleTransform(d, d);
                    DrawIcon(g, icon, fg);
                    g.Restore(state);
                    if (caption != "")
                    {
                        rect.X += host.S(31);
                        rect.Width -= host.S(38);
                    }
                }

                if (caption != "")
                    LabelAt(g, L(caption), host.normal, fg, rect, true);
            }
        }

        void UpdateHints(Control parent)
        {
            foreach (Control c in parent.Controls)
            {
                if (c is Tile && c.Tag is string)
                {
                    c.AccessibleName = Hint((string)c.Tag);
                    tips.SetToolTip(c, c.AccessibleName);
                }

                if (c.HasChildren)
                    UpdateHints(c);
            }
        }

        public void Translate()
        {
            if (Text.StartsWith("SDRSnip  ·  "))
                Text = "SDRSnip  ·  " + L("截圖標註");
            UpdateHints(this);
            num.AccessibleName = L("大小（像素）");
            entry.AccessibleName = L("輸入標註文字");
            search.AccessibleName = L("搜尋字型");
            fonts.AccessibleName = L("選擇字型");
            Invalidate(true);
        }

        Tile Btn(Control parent, string name, string key, Action action)
        {
            var b = new Tile
            {
                host = this,
                icon = key,
                action = action,
                Tag = name,
                AccessibleName = Hint(name)
            };
            parent.Controls.Add(b);
            tips.SetToolTip(b, Hint(name));
            return b;
        }

        static void DrawIcon(Graphics g, string id, Color fg)
        {
            using (var p = new Pen(fg, 1.65f))
            {
                p.StartCap = p.EndCap = LineCap.Round;
                p.LineJoin = LineJoin.Round;
                Action<int[]> line = v =>
                {
                    var a = new Point[v.Length / 2];
                    for (int i = 0; i < a.Length; i++)
                        a[i] = new Point(v[2 * i], v[2 * i + 1]);
                    g.DrawLines(p, a);
                };
                switch (id)
                {
                    case "hand":
                        g.DrawBezier(p, 8, 13, 8, 9, 7, 3, 9, 3);
                        g.DrawBezier(p, 9, 3, 11, 3, 11, 4, 11, 10);
                        g.DrawBezier(p, 11, 9, 11, 0, 14, 1, 14, 5);
                        g.DrawLine(p, 14, 5, 14, 10);
                        g.DrawBezier(p, 14, 7, 14, 4, 17, 4, 17, 7);
                        g.DrawLine(p, 17, 7, 17, 11);
                        g.DrawBezier(p, 17, 10, 17, 7, 20, 7, 20, 10);
                        g.DrawBezier(p, 20, 10, 20, 16, 20, 20, 16, 21);
                        line(new[] { 16, 21, 11, 21, 8, 19, 3, 12 });
                        g.DrawBezier(p, 3, 12, 3, 9, 5, 10, 8, 13);
                        break;
                    case "pen":
                        line(new[] { 3, 21, 4, 16, 16, 4, 20, 8, 8, 20, 3, 21 });
                        g.DrawLine(p, 13, 7, 17, 11);
                        break;
                    case "marker":
                        line(new[] { 5, 12, 14, 3, 21, 10, 12, 19, 5, 12, 4, 16, 8, 20, 12, 19 });
                        g.DrawLine(p, 5, 18, 3, 20);
                        g.DrawLine(p, 10, 7, 17, 14);
                        break;
                    case "eraser":
                        line(new[] { 8, 20, 3, 15, 14, 4, 21, 11, 12, 20, 8, 20, 21, 20 });
                        g.DrawLine(p, 8, 10, 15, 17);
                        break;
                    case "line":
                        g.DrawLine(p, 5, 19, 19, 5);
                        g.DrawEllipse(p, 3, 17, 4, 4);
                        g.DrawEllipse(p, 17, 3, 4, 4);
                        break;
                    case "box":
                        g.DrawRectangle(p, 3, 5, 18, 14);
                        break;
                    case "oval":
                        g.DrawEllipse(p, 2.5f, 5, 19, 14);
                        break;
                    case "type":
                        line(new[] { 4, 8, 4, 5, 20, 5, 20, 8 });
                        g.DrawLine(p, 12, 5, 12, 20);
                        g.DrawLine(p, 9, 20, 15, 20);
                        break;
                    case "back":
                    case "forward":
                        if (id == "forward")
                        {
                            g.TranslateTransform(24, 0);
                            g.ScaleTransform(-1, 1);
                        }

                        line(new[] { 9, 5, 4, 10, 9, 15 });
                        g.DrawBezier(p, 4, 10, 14, 10, 19, 9, 20, 19);
                        break;
                    case "copy":
                        g.DrawRectangle(p, 8, 8, 12, 13);
                        line(new[] { 5, 16, 4, 16, 4, 4, 15, 4, 15, 5 });
                        break;
                    case "settings":
                        g.DrawEllipse(p, 5, 5, 14, 14);
                        g.DrawEllipse(p, 9, 9, 6, 6);
                        for (int i = 0; i < 8; i++)
                        {
                            double a = i * Math.PI / 4;
                            float x = (float)Math.Cos(a), y = (float)Math.Sin(a);
                            g.DrawLine(p, 12 + 7 * x, 12 + 7 * y, 12 + 10 * x, 12 + 10 * y);
                        }

                        break;
                    case "save":
                        line(new[] { 4, 15, 4, 20, 20, 20, 20, 15 });
                        g.DrawLine(p, 12, 3, 12, 15);
                        line(new[] { 7, 10, 12, 15, 17, 10 });
                        break;
                    case "check":
                        line(new[] { 4, 13, 9, 18, 20, 6 });
                        break;
                    case "close":
                        g.DrawLine(p, 6, 6, 18, 18);
                        g.DrawLine(p, 6, 18, 18, 6);
                        break;
                    case "delete":
                        line(new[] { 6, 9, 7, 20, 17, 20, 18, 9 });
                        g.DrawLine(p, 4, 6, 20, 6);
                        g.DrawLine(p, 10, 3, 14, 3);
                        g.DrawLine(p, 10, 10, 10, 16);
                        g.DrawLine(p, 14, 10, 14, 16);
                        break;
                    case "plus":
                    case "minus":
                        g.DrawLine(p, 6, 12, 18, 12);
                        if (id == "plus")
                            g.DrawLine(p, 12, 6, 12, 18);
                        break;
                    case "fit":
                        line(new[] { 4, 10, 4, 5, 10, 5 });
                        line(new[] { 14, 5, 20, 5, 20, 10 });
                        line(new[] { 4, 14, 4, 19, 10, 19 });
                        line(new[] { 14, 19, 20, 19, 20, 14 });
                        break;
                    case "bold":
                        p.Width = 2.5f;
                        g.DrawLine(p, 7, 5, 7, 19);
                        g.DrawBezier(p, 7, 5, 20, 3, 19, 13, 7, 12);
                        g.DrawBezier(p, 7, 12, 21, 10, 21, 21, 7, 19);
                        break;
                    case "italic":
                        g.DrawLine(p, 11, 5, 19, 5);
                        g.DrawLine(p, 5, 19, 13, 19);
                        g.DrawLine(p, 15, 5, 9, 19);
                        break;
                    case "custom":
                        using (var a = new LinearGradientBrush(new Point(4, 4), new Point(20, 20), Color.Red, Color.Blue))
                        {
                            a.InterpolationColors = new ColorBlend
                            {
                                Colors = new[]
                                {
                                    Color.DeepPink,
                                    Color.Gold,
                                    Color.SpringGreen,
                                    Color.DeepSkyBlue,
                                    Color.MediumPurple
                                },
                                Positions = new[]
                                {
                                    0f,
                                    .26f,
                                    .5f,
                                    .73f,
                                    1f
                                }
                            };
                            g.FillEllipse(a, 4, 4, 16, 16);
                        }

                        break;
                }
            }
        }

        public bool Empty { get; private set; }

        Tile add, begin, gear;
        public void LoadShot(Bitmap b)
        {
            if (b == null)
                throw new ArgumentNullException("b");
            if (pictureMenu != null)
                pictureMenu.Close();
            ClearPending();
            statusDelay.Stop();
            copyStatus = null;
            draftCopied = false;
            // Drop all references to the previous document before rendering the next one.
            typing = current = origin = null;
            selected = editing = -1;
            dragging = erasing = panning = changed = false;
            marks.Clear();
            undo.Clear();
            redo.Clear();
            entry.Clear();
            input.Visible = false;
            picker.Visible = false;
            Text = "SDRSnip  ·  " + L("截圖標註");
            fit = true;
            DropPreview();
            src.Dispose();
            src = b;
            Empty = false;
            begin.Visible = false;
            opts.Visible = rail.Visible = foot.Visible = save.Visible = copy.Visible = back.Visible = forward.Visible = true;
            add.primary = false;
            add.subtle = true;
            Arrange();
            Choose(Tool.Pen, ContainsFocus);
            Fit();
            Invalidate(true);
        }

        void StartShot()
        {
            if (busy || dragging || current != null || erasing || panning)
                return;
            HideFonts();
            NewCapture(this);
        }

        void Blank(Graphics g)
        {
            int x = pad.Width / 2, y = pad.Height / 2 - S(46);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var pen = new Pen(accent, 2.3f * k))
            {
                pen.LineJoin = LineJoin.Round;
                pen.StartCap = pen.EndCap = LineCap.Round;
                foreach (int sx in new[]
                {
                    -1,
                    1
                }

                )
                    foreach (int sy in new[]
                    {
                        -1,
                        1
                    }

                    )
                        g.DrawLines(pen, new[] { new Point(x + sx * S(12), y + sy * S(17)), new Point(x + sx * S(22), y + sy * S(17)), new Point(x + sx * S(22), y + sy * S(8)) });
                g.DrawLine(pen, x - S(6), y, x + S(6), y);
                g.DrawLine(pen, x, y - S(6), x, y + S(6));
            }

            LabelAt(g, L("拖曳框選畫面，放開後開始標註"), normal, bright, new Rectangle(0, y + S(30), pad.Width, S(30)), true);
            LabelAt(g, Shortcut, small, soft, new Rectangle(0, y + S(126), pad.Width, S(24)), true);
        }

        public bool IsMinimized
        {
            get
            {
                return WindowState == FormWindowState.Minimized;
            }
        }

        public Editor(Bitmap b, Rectangle work)
        {
            Colors();
            Icon = Brand.Window;
            Empty = b == null;
            src = b ?? new Bitmap(1, 1);
            Text = "SDRSnip  ·  " + L("截圖標註");
            BackColor = bg;
            KeyPreview = true;
            AutoScaleMode = AutoScaleMode.None;
            StartPosition = FormStartPosition.Manual;
            Bounds = new Rectangle(work.X + 32, work.Y + 32, 800, 500);
            int dark = light ? 0 : 1;
            DwmSetWindowAttribute(Handle, 20, ref dark, 4);
            k = Math.Max(1, GetDpiForWindow(Handle) / 96f);
            int w = Math.Min(work.Width, S(1180)), h = Math.Min(work.Height, S(790));
            Bounds = new Rectangle(work.Left + (work.Width - w) / 2, work.Top + (work.Height - h) / 2, w, h);
            MinimumSize = new Size(Math.Min(work.Width, S(816)), Math.Min(work.Height, S(536)));
            small = new Font("Microsoft JhengHei UI", S(12), GraphicsUnit.Pixel);
            normal = new Font("Microsoft JhengHei UI", S(13), GraphicsUnit.Pixel);
            title = new Font("Segoe UI", S(17), FontStyle.Bold, GraphicsUnit.Pixel);
            Font = normal;
            Controls.AddRange(new Control[] { input, pad, header, rail, opts, foot });
            header.BackColor = top;
            rail.BackColor = opts.BackColor = panel;
            foot.BackColor = top;
            pad.BackColor = bg;
            input.BackColor = C(0x2d333c);
            header.Paint += Header;
            opts.Paint += Options;
            rail.Paint += Rail;
            foot.Paint += Footer;
            pad.Paint += PaintPad;
            textDelay.Tick += delegate
            {
                SendImage(false);
            };
            statusDelay.Tick += delegate
            {
                statusDelay.Stop();
                copyStatus = null;
                foot.Invalidate();
            };
            FormClosing += delegate (object sender, FormClosingEventArgs e)
            {
                if (!once && e.CloseReason == CloseReason.UserClosing)
                {
                    e.Cancel = true;
                    if (textDelay.Enabled)
                        SendImage(false);
                    HideFonts();
                    Hide();
                }
            };
            leaveFull = Btn(header, "離開全螢幕  F11", "fit", FullScreen);
            leaveFull.Visible = false;
            gear = Btn(header, "設定", "settings", ShowSettings);
            gear.caption = "設定";
            gear.subtle = true;
            add = Btn(header, "新增截圖  Ctrl+N", "plus", StartShot);
            add.caption = "新增截圖";
            add.subtle = true;
            begin = Btn(pad, "新增截圖  Ctrl+N", "plus", StartShot);
            begin.primary = true;
            begin.caption = "新增截圖";
            begin.Visible = Empty;
            back = Btn(header, "復原  Ctrl+Z", "back", Undo);
            forward = Btn(header, "重做  Ctrl+Y", "forward", Redo);
            save = Btn(header, "另存新檔  Ctrl+S", "save", SaveAs);
            save.subtle = true;
            save.caption = "儲存";
            copy = Btn(header, "複製  Ctrl+C", "copy", Done);
            copy.primary = true;
            copy.caption = "複製";
            for (int i = 0; i < 8; i++)
            {
                int n = i;
                tools[i] = Btn(rail, names[i] + "  " + keys[i], icons[i], () => Choose((Tool)n));
            }

            for (int i = 0; i < 8; i++)
            {
                int n = i;
                colors[i] = Btn(opts, "選取顏色", "", () =>
                {
                    SetColor(palette[n]);
                });
                colors[i].dot = palette[i];
            }

            custom = Btn(opts, "自訂顏色", "custom", Palette);
            bi = Btn(opts, "粗體  Ctrl+B", "bold", () =>
            {
                bold = !bold;
                ApplyStyle();
            });
            it = Btn(opts, "斜體  Ctrl+I", "italic", () =>
            {
                italic = !italic;
                ApplyStyle();
            });
            remove = Btn(opts, "刪除標註  Delete", "delete", Delete);
            less = Btn(opts, "減小", "minus", () => SetAmount(Amount - (IsText ? 2 : 1)));
            more = Btn(opts, "增大", "plus", () => SetAmount(Amount + (IsText ? 2 : 1)));
            InitFonts();
            opts.Controls.Add(num);
            num.AccessibleName = L("大小（像素）");
            num.TextAlign = HorizontalAlignment.Center;
            num.MaxLength = 3;
            num.KeyPress += (s, e) =>
            {
                if (!char.IsControl(e.KeyChar) && !char.IsDigit(e.KeyChar))
                    e.Handled = true;
            };
            num.Leave += delegate
            {
                if (!changing)
                    ReadAmount();
            };
            entry.AccessibleName = L("輸入標註文字");
            entry.Multiline = true;
            entry.ScrollBars = ScrollBars.None;
            entry.AcceptsReturn = true;
            entry.MaxLength = 8192;
            foreach (var t in new[]
            {
                entry,
                num
            }

            )
            {
                t.BorderStyle = BorderStyle.None;
                t.Font = normal;
                t.BackColor = C(0x303640);
                t.ForeColor = bright;
            }

            input.Controls.Add(entry);
            input.Visible = false;
            input.Paint += (s, e) =>
            {
                Fill(e.Graphics, entry.BackColor, Rect(86, 6, (int)(input.Width / k) - 276, 46), S(5));
                LabelAt(e.Graphics, L("文字"), normal, bright, Rect(16, 0, 77, 58), false);
            };
            entry.TextChanged += delegate
            {
                if (typing != null && typing.label != entry.Text)
                {
                    typing.label = entry.Text;
                    pad.Invalidate();
                    Edited(true);
                }
            };
            ok = Btn(input, "完成  Enter", "check", Commit);
            ok.primary = true;
            ok.caption = "完成";
            cancel = Btn(input, "取消  Esc", "close", CancelText);
            minus = Btn(foot, "縮小", "minus", () => ScaleView(z / 1.2f));
            plus = Btn(foot, "放大", "plus", () => ScaleView(z * 1.2f));
            percent = Btn(foot, "原始大小", "", () => ScaleView(1));
            fitButton = Btn(foot, "符合視窗  0", "fit", Fit);
            ApplyTheme();
            VisibleChanged += delegate
            {
                if (!Visible)
                    DropPreview();
            };
            pad.MouseCaptureChanged += delegate
            {
                if (panning && !pad.Capture)
                    EndPan();
            };
            pad.MouseDown += Down;
            pad.MouseMove += MovePen;
            pad.MouseUp += Up;
            pad.MouseWheel += (o, e) => Zoom(z * (e.Delta > 0 ? 1.2f : 1 / 1.2f), e.Location);
            Resize += delegate
            {
                Arrange();
            };
            Shown += delegate
            {
                Arrange();
                Fit();
                pad.Focus();
            };
            Arrange();
            Choose(Tool.Pen);
            if (Empty)
            {
                opts.Visible = rail.Visible = foot.Visible = save.Visible = copy.Visible = back.Visible = forward.Visible = false;
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && src != null)
            {
                if (pictureMenu != null)
                    pictureMenu.Dispose();
                DropPreview();
                textDelay.Dispose();
                statusDelay.Dispose();
                tips.Dispose();
                src.Dispose();
                src = null;
                small.Dispose();
                normal.Dispose();
                title.Dispose();
            }

            base.Dispose(disposing);
        }

        Rectangle Rect(int x, int y, int w, int h)
        {
            return new Rectangle(S(x), S(y), S(w), S(h));
        }

        void Place(Control c, int x, int y, int w, int h)
        {
            c.Bounds = Rect(x, y, w, h);
        }

        void Arrange()
        {
            if (src == null || WindowState == FormWindowState.Minimized)
                return;
            int W = ClientSize.Width, H = ClientSize.Height, right = (int)(W / k), start = S(106), left = S(RailWidth), bottom = H - S(37);
            header.Bounds = new Rectangle(0, 0, W, S(56));
            rail.Bounds = new Rectangle(0, S(56), left, bottom - S(56));
            Place(leaveFull, right - 48, 10, 36, 36);
            if (fullscreen)
                right -= 45;
            Place(add, 156, 10, 118, 36);
            Place(gear, Empty ? right - 141 : right - 411, 10, 125, 36);
            if (Empty)
            {
                pad.Bounds = new Rectangle(0, header.Height, W, Math.Max(1, H - header.Height));
                begin.Bounds = new Rectangle((pad.Width - S(152)) / 2, pad.Height / 2 + S(25), S(152), S(42));
                pad.Invalidate();
                return;
            }

            opts.Bounds = new Rectangle(left, S(56), W - left, S(50));
            foot.Bounds = new Rectangle(0, bottom, W, H - bottom);
            input.Bounds = new Rectangle(left, start, W - left, S(58));
            int py = start + (typing == null ? 0 : input.Height);
            pad.Bounds = new Rectangle(left, py, W - left, Math.Max(1, bottom - py));
            Place(back, 287, 10, 36, 36);
            Place(forward, 326, 10, 36, 36);
            Place(copy, right - 125, 10, 109, 36);
            Place(save, right - 278, 10, 145, 36);
            for (int i = 0; i < 8; i++)
                Place(tools[i], 5, ypos[i], 32, 32);
            if (fullscreen)
                right += 45;
            Place(minus, right - 187, 3, 31, 30);
            Place(percent, right - 155, 3, 61, 30);
            Place(plus, right - 94, 3, 31, 30);
            Place(fitButton, right - 49, 3, 36, 30);
            int iw = (int)(input.Width / k);
            Place(entry, 94, 10, iw - 292, 38);
            Place(ok, iw - 105, 11, 84, 36);
            Place(cancel, iw - 150, 11, 34, 36);
            ArrangeOptions();
            if (fit)
                Fit();
            else
                pad.Invalidate();
        }

        void HideFonts()
        {
            if (!picker.Visible)
                return;
            picker.Visible = false;
            if (typing != null)
                entry.Focus();
            else
                pad.Focus();
        }

        void AcceptFont()
        {
            if (fonts.SelectedItem == null)
                return;
            face = (string)fonts.SelectedItem;
            HideFonts();
            ApplyStyle();
        }

        void FilterFonts()
        {
            string query = search.Text.Trim();
            fonts.BeginUpdate();
            fonts.Items.Clear();
            foreach (string f in fontNames)
                if (f.IndexOf(query, StringComparison.CurrentCultureIgnoreCase) >= 0)
                    fonts.Items.Add(f);
            if (fonts.Items.Contains(face))
                fonts.SelectedItem = face;
            else if (fonts.Items.Count > 0)
                fonts.SelectedIndex = 0;
            fonts.EndUpdate();
            fonts.Visible = fonts.Items.Count > 0;
            picker.Invalidate();
        }

        void ToggleFonts()
        {
            if (picker.Visible)
            {
                HideFonts();
                return;
            }

            if (fontNames.Count == 0)
            {
                using (var set = new System.Drawing.Text.InstalledFontCollection())
                {
                    foreach (var ff in set.Families)
                        using (ff)
                        {
                            if (!ff.IsStyleAvailable(FontStyle.Regular) || ff.Name.StartsWith("@"))
                                continue;
                            string local = ff.GetName(1028);
                            if (!fontNames.Contains(local))
                                fontNames.Add(local);
                        }
                }

                if (!fontNames.Contains(face))
                    fontNames.Add(face);
                fontNames.Sort(StringComparer.CurrentCultureIgnoreCase);
            }

            search.Clear();
            FilterFonts();
            picker.Show();
            picker.BringToFront();
            search.Focus();
        }

        void InitFonts()
        {
            faceButton = Btn(opts, "搜尋字型", "font", ToggleFonts);
            faceButton.subtle = true;
            picker.Visible = false;
            picker.BackColor = C(0x30343e);
            Controls.Add(picker);
            picker.BringToFront();
            picker.Paint += (o, e) =>
            {
                var g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                Fill(g, bg, Rect(8, 8, 294, 34), S(6));
                LabelAt(g, L("搜尋"), small, soft, Rect(18, 8, 40, 34), false);
                if (fonts.Items.Count == 0)
                    LabelAt(g, L("找不到字型"), normal, soft, Rect(10, 60, 290, 36), true);
            };
            search.ForeColor = bright;
            search.BackColor = bg;
            search.BorderStyle = BorderStyle.None;
            search.Font = normal;
            search.AccessibleName = L("搜尋字型");
            search.TextChanged += delegate
            {
                FilterFonts();
            };
            fonts.DrawMode = DrawMode.OwnerDrawFixed;
            fonts.ItemHeight = S(30);
            fonts.BorderStyle = BorderStyle.None;
            fonts.IntegralHeight = false;
            fonts.BackColor = picker.BackColor;
            fonts.ForeColor = bright;
            fonts.AccessibleName = L("選擇字型");
            fonts.DrawItem += (o, e) =>
            {
                if (e.Index < 0 || e.Index >= fonts.Items.Count)
                    return;
                bool active = e.Index == fonts.SelectedIndex;
                using (var brush = new SolidBrush(active ? focus : picker.BackColor))
                    e.Graphics.FillRectangle(brush, e.Bounds);
                LabelAt(e.Graphics, fonts.Items[e.Index].ToString(), normal, active ? accent : bright, Rectangle.Inflate(e.Bounds, -S(10), 0), false);
            };
            fonts.MouseUp += (o, e) =>
            {
                if (fonts.IndexFromPoint(e.Location) >= 0)
                    AcceptFont();
            };
            picker.Controls.AddRange(new Control[] { search, fonts });
            Place(search, 61, 16, 228, 22);
            Place(fonts, 7, 49, 296, 300);
            picker.Leave += delegate
            {
                picker.Visible = false;
            };
        }

        void ArrangeOptions()
        {
            int w = (int)(opts.Width / k);
            bool compact = w < 842;
            bool style = Context != Tool.Move && Context != Tool.Eraser;
            int faceWidth = compact ? 148 : 212;
            int start = IsText ? 96 + faceWidth : 94;
            faceButton.Visible = bi.Visible = it.Visible = IsText;
            if (IsText)
            {
                faceButton.caption = face;
                Place(faceButton, 82, 10, faceWidth, 30);
                Place(picker, RailWidth + 82, 100, 310, 356);
                Place(bi, start + 124, 9, 32, 32);
                Place(it, start + 160, 9, 32, 32);
                bi.on = bold;
                it.on = italic;
            }

            less.Visible = more.Visible = num.Visible = style;
            Place(less, start, 10, 28, 30);
            Place(more, start + 80, 10, 28, 30);
            num.Width = S(44);
            num.Location = new Point(S(start + 32), (opts.Height - num.Height) / 2);
            if (!num.Focused)
                num.Text = Amount.ToString();
            int step = compact ? 27 : 31;
            int r = w - (Selected == null ? 14 : 55);
            for (int i = 0; i < 8; i++)
            {
                Place(colors[i], r - step * (9 - i), 10, step, 30);
                colors[i].Visible = style;
                colors[i].on = Ink.ToArgb() == palette[i].ToArgb();
            }

            Place(custom, r - step, 10, step, 30);
            custom.Visible = style;
            Place(remove, w - 43, 9, 32, 32);
            remove.Visible = Selected != null && typing == null;
            opts.Invalidate(true);
        }

        void Rule(Graphics g, int x, int y, int a, int b)
        {
            using (var p = new Pen(border, Math.Max(1, k * .7f)))
                g.DrawLine(p, S(x), S(y), S(a), S(b));
        }

        void Header(object o, PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.DrawIcon(Brand.Window, Rect(12, 11, 34, 34));
            LabelAt(g, "SDRSnip", title, bright, Rect(52, 0, 89, 56), false);
            Rule(g, 141, 17, 141, 39);
            Rule(g, 0, 55, 20000, 55);
        }

        void Rail(object o, PaintEventArgs e)
        {
            var g = e.Graphics;
            Rule(g, RailWidth - 1, 0, RailWidth - 1, 15000);
            foreach (int y in new[]
            {
                46,
                163,
                280
            }

            )
                Rule(g, 10, y, 32, y);
            int y0 = ypos[(int)mode] + 7;
            using (var brush = new SolidBrush(accent))
                g.FillRectangle(brush, 0, S(y0), S(2), S(18));
        }

        void Options(object o, PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            LabelAt(g, L(names[(int)Context]), normal, bright, Rect(20, 0, 56, 50), false);
            Rule(g, 72, 14, 72, 36);
            Rule(g, 0, 49, 20000, 49);
            if (Context == Tool.Move || Context == Tool.Eraser)
            {
                LabelAt(g, Context == Tool.Move ? L("拖曳圖片平移，拖曳標註移動，雙擊文字編輯") : L("點選或拖過標註即可擦除"), normal, soft, Rect(92, 0, 520, 50), false);
                return;
            }

            int start = IsText ? 96 + ((int)(opts.Width / k) < 842 ? 148 : 212) : 94;
            Fill(g, num.BackColor, Rect(start + 29, 11, 50, 28), S(5));
            if (!IsText)
            {
                LabelAt(g, "px", small, soft, Rect(208, 0, 32, 50), false);
                using (var p = new Pen(Ink, S(Math.Min(22, Amount))))
                {
                    p.StartCap = p.EndCap = LineCap.Round;
                    g.DrawLine(p, S(255), S(25), S(316), S(25));
                }
            }
        }

        void Footer(object o, PaintEventArgs e)
        {
            var g = e.Graphics;
            Rule(g, 0, 0, 20000, 0);
            Rule(g, 202, 11, 202, 26);
            LabelAt(g, src.Width + " × " + src.Height + " px", small, bright, Rect(20, 0, 130, 37), false);
            LabelAt(g, "sRGB", small, soft, Rect(155, 0, 46, 37), false);
            if (copyStatus != null)
            {
                LabelAt(g, copyStatus, small, accent, Rect(222, 0, 365, 37), false);
                return;
            }

            LabelAt(g, typing == null ? L("滾輪縮放   ·   中鍵平移   ·   右鍵選單   ·   F11 全螢幕") : L("Enter 完成    ·    Shift + Enter 換行    ·    Esc 取消文字"), small, soft, Rect(222, 0, 365, 37), false);
        }

        void Sync()
        {
            changing = true;
            try
            {
                back.Enabled = undo.Count > 0;
                forward.Enabled = redo.Count > 0;
                for (int i = 0; i < tools.Length; i++)
                {
                    tools[i].on = (int)mode == i;
                    tools[i].Invalidate();
                }

                rail.Invalidate();
                ArrangeOptions();
                pad.Invalidate();
                foot.Invalidate();
                header.Invalidate(true);
                pad.Cursor = mode == Tool.Text ? Cursors.IBeam : mode == Tool.Move ? Cursors.Hand : Cursors.Cross;
            }
            finally
            {
                changing = false;
            }
        }

        void Choose(Tool t, bool focusPad = true)
        {
            HideFonts();
            Commit();
            selected = -1;
            mode = t;
            Sync();
            if (focusPad)
                pad.Focus();
        }

        void Pick(Mark m)
        {
            if (m.kind == Tool.Marker)
            {
                high = m.color;
                marker = (int)m.size;
            }
            else
            {
                ink = m.color;
                if (m.kind == Tool.Text)
                {
                    face = m.family;
                    pointSize = (int)m.size;
                    bold = m.bold;
                    italic = m.italic;
                }
                else
                    thick = (int)m.size;
            }
        }

        void SetColor(Color col)
        {
            if (Context == Tool.Marker)
                high = col;
            else
                ink = col;
            ApplyStyle();
        }

        void Palette()
        {
            using (var dlg = new ColorDialog
            {
                Color = Ink,
                FullOpen = true
            }

            )
                if (dlg.ShowDialog(this) == DialogResult.OK)
                    SetColor(dlg.Color);
        }

        void SetAmount(int n)
        {
            int old = Amount;
            if (IsText)
                pointSize = Math.Max(6, Math.Min(512, n));
            else if (Context == Tool.Marker)
                marker = Math.Max(1, Math.Min(150, n));
            else
                thick = Math.Max(1, Math.Min(100, n));
            num.Text = Amount.ToString();
            if (old != Amount)
                ApplyStyle();
        }

        void ReadAmount()
        {
            int n;
            if (int.TryParse(num.Text, out n))
                SetAmount(n);
            else
                num.Text = Amount.ToString();
        }

        void Style(Mark m)
        {
            m.family = face;
            m.bold = bold;
            m.italic = italic;
            m.color = Ink;
            m.size = Amount;
        }

        void ApplyStyle()
        {
            if (typing != null)
                Style(typing);
            else if (Selected != null)
            {
                SaveState();
                var m = Selected.Clone();
                Style(m);
                marks[selected] = m;
            }

            Sync();
            if (typing != null || Selected != null)
                Edited();
            if (typing != null)
                entry.Focus();
            else
                pad.Focus();
        }

        void BeginText(PointF pos, int idx)
        {
            editing = idx;
            selected = -1;
            mode = Tool.Text;
            if (idx >= 0)
            {
                typing = marks[idx].Clone();
                Pick(typing);
            }
            else
            {
                typing = new Mark
                {
                    kind = Tool.Text
                };
                typing.pts.Add(pos);
                Style(typing);
            }

            draftCopied = false;
            entry.Text = typing.label;
            input.Visible = true;
            Arrange();
            Sync();
            entry.Focus();
            entry.SelectAll();
        }

        void EndText()
        {
            typing = null;
            editing = -1;
            input.Visible = false;
            mode = Tool.Move;
            Arrange();
            Sync();
            pad.Focus();
        }

        void CancelText()
        {
            ClearPending();
            selected = editing;
            EndText();
            if (draftCopied)
                Edited();
            draftCopied = false;
        }

        void Commit()
        {
            if (typing == null)
                return;
            if (string.IsNullOrWhiteSpace(typing.label))
            {
                CancelText();
                return;
            }

            SaveState();
            if (editing < 0)
            {
                selected = marks.Count;
                marks.Add(typing);
            }
            else
            {
                selected = editing;
                marks[editing] = typing;
            }

            EndText();
            Edited();
            draftCopied = false;
        }

        void SaveState()
        {
            undo.Push(new List<Mark>(marks));
            redo.Clear();
            if (undo.Count > 120)
            {
                var a = undo.ToArray();
                undo.Clear();
                for (int i = 119; i >= 0; i--)
                    undo.Push(a[i]);
            }
        }

        void Undo()
        {
            Commit();
            if (undo.Count == 0)
                return;
            redo.Push(marks);
            marks = undo.Pop();
            selected = -1;
            Sync();
            Edited();
        }

        void Redo()
        {
            if (typing != null || redo.Count == 0)
                return;
            undo.Push(marks);
            marks = redo.Pop();
            selected = -1;
            Sync();
            Edited();
        }

        void Delete()
        {
            if (Selected == null)
                return;
            SaveState();
            marks.RemoveAt(selected);
            selected = -1;
            Sync();
            Edited();
        }

        void UpdateZoom()
        {
            percent.caption = Math.Round(z * 100) + "%";
            percent.Invalidate();
            pad.Invalidate();
        }

        void Fit()
        {
            fit = true;
            z = Math.Max(.01f, Math.Min(2, Math.Min((pad.Width - 48 * k) / src.Width, (pad.Height - 48 * k) / src.Height)));
            dx = (pad.Width - src.Width * z) / 2;
            dy = (pad.Height - src.Height * z) / 2;
            UpdateZoom();
        }

        void ScaleView(float next)
        {
            Zoom(next, new Point(pad.Width / 2, pad.Height / 2));
        }

        void Zoom(float value, Point at)
        {
            fit = false;
            float next = Math.Min(12, Math.Max(.02f, value));
            dx = at.X - (at.X - dx) * next / z;
            dy = at.Y - (at.Y - dy) * next / z;
            z = next;
            UpdateZoom();
        }

        PointF Local(Point p)
        {
            return new PointF(Math.Max(0, Math.Min(src.Width - 1, (p.X - dx) / z)), Math.Max(0, Math.Min(src.Height - 1, (p.Y - dy) / z)));
        }

        // Cache only display pixels. Marks and exports always use original image coordinates.
        Bitmap preview;
        Rectangle previewRegion;
        float previewScale;
        void DropPreview()
        {
            if (preview != null)
            {
                preview.Dispose();
                preview = null;
            }
        }

        void DrawSource(Graphics g, Rectangle region)
        {
            if (Image.IsAlphaPixelFormat(src.PixelFormat))
            {
                int cell = Math.Max(6, S(9));
                using (var tile = new Bitmap(cell * 2, cell * 2))
                {
                    using (var squares = Graphics.FromImage(tile))
                    using (var shade = new SolidBrush(Tone(0x525864, 0xd1d7de)))
                    {
                        squares.Clear(Tone(0x40454f, 0xf0f3f6));
                        squares.FillRectangle(shade, 0, 0, cell, cell);
                        squares.FillRectangle(shade, cell, cell, cell, cell);
                    }

                    using (var pattern = new TextureBrush(tile, WrapMode.Tile))
                    {
                        pattern.TranslateTransform(-region.X, -region.Y);
                        g.FillRectangle(pattern, 0, 0, region.Width, region.Height);
                    }
                }
            }

            g.InterpolationMode = z >= 1 ? InterpolationMode.NearestNeighbor : InterpolationMode.Bilinear;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.TranslateTransform(-region.X, -region.Y);
            g.ScaleTransform(z, z);
            g.DrawImage(src, new Rectangle(Point.Empty, src.Size));
        }

        void PaintSource(Graphics g, int x, int y)
        {
            var imageRect = new Rectangle(0, 0, Math.Max(1, (int)Math.Round(src.Width * z)), Math.Max(1, (int)Math.Round(src.Height * z)));
            var visible = Rectangle.Intersect(imageRect, new Rectangle(-x, -y, pad.Width, pad.Height));
            if (visible.Width < 1 || visible.Height < 1)
                return;
            if (preview == null || previewScale != z || !previewRegion.Contains(visible))
            {
                DropPreview();
                var region = Rectangle.Intersect(imageRect, Rectangle.Inflate(visible, 480, 360));
                if ((long)region.Width * region.Height > 16000000)
                    region = visible;
                if ((long)region.Width * region.Height > 16000000)
                {
                    var state = g.Save();
                    g.TranslateTransform(x + visible.X, y + visible.Y);
                    DrawSource(g, visible);
                    g.Restore(state);
                    return;
                }

                var next = new Bitmap(region.Width, region.Height, PixelFormat.Format32bppPArgb);
                try
                {
                    using (var buffer = Graphics.FromImage(next))
                        DrawSource(buffer, region);
                    preview = next;
                    previewRegion = region;
                    previewScale = z;
                }
                catch
                {
                    next.Dispose();
                    throw;
                }
            }

            g.DrawImageUnscaled(preview, x + previewRegion.X, y + previewRegion.Y);
        }

        void PaintPad(object o, PaintEventArgs e)
        {
            if (src == null)
                return;
            var g = e.Graphics;
            if (Empty)
            {
                Blank(g);
                return;
            }

            int x = (int)Math.Round(dx), y = (int)Math.Round(dy);
            PaintSource(g, x, y);
            var state = g.Save();
            g.TranslateTransform(x, y);
            g.ScaleTransform(z, z);
            g.SetClip(new Rectangle(0, 0, src.Width, src.Height), CombineMode.Intersect);
            g.PixelOffsetMode = PixelOffsetMode.Half;
            DrawMarks(g);
            g.Restore(state);
            Mark m = typing ?? Selected;
            if (m != null)
            {
                RectangleF a = m.Bounds();
                if (a.Width <= 0)
                {
                    a = new RectangleF(m.pts[0].X, m.pts[0].Y, 1, m.size);
                }

                var bounds = new RectangleF(dx + a.X * z, dy + a.Y * z, a.Width * z, a.Height * z);
                bounds.Inflate(5 * k, 5 * k);
                using (var dark = new Pen(Color.FromArgb(85, 0, 0, 0), 2 * k))
                    g.DrawRectangle(dark, bounds.X, bounds.Y, bounds.Width, bounds.Height);
                using (var p = new Pen(accent, 1.15f * k))
                {
                    p.DashStyle = DashStyle.Dash;
                    g.DrawRectangle(p, bounds.X, bounds.Y, bounds.Width, bounds.Height);
                }
            }
        }

        void DrawMarks(Graphics g)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            for (int i = 0; i < marks.Count; i++)
            {
                if (i == editing)
                    typing.Render(g);
                else
                    marks[i].Render(g);
            }

            if (typing != null && editing < 0)
                typing.Render(g);
            if (current != null)
                current.Render(g);
        }

        int Hit(PointF p)
        {
            for (int i = marks.Count - 1; i >= 0; i--)
                if (marks[i].Hit(p, 9 * k / z))
                    return i;
            return -1;
        }

        void Erase(PointF p)
        {
            int i = Hit(p);
            if (i < 0)
                return;
            if (!changed)
                SaveState();
            changed = true;
            marks.RemoveAt(i);
            Sync();
        }

        ContextMenuStrip pictureMenu;
        [DllImport("user32", EntryPoint = "GetWindowLongW")]
        static extern int GetStyle(P handle, int index);
        [DllImport("user32", EntryPoint = "SetWindowLongW")]
        static extern int SetStyleBits(P handle, int index, int style);
        [DllImport("user32")]
        static extern bool SetWindowPos(P h, P after, int x, int y, int w, int height, uint flags);
        const int Chrome = 0x00c40000;
        bool fullscreen, wasMaximized;
        // On mixed DPI desktops WinForms may add the primary screen's nonclient
        // margins a second time while restoring a window on the other monitor.
        Rectangle lastNormal;
        bool wasZoomed, checkingBounds;
        protected override void WndProc(ref Message message)
        {
            if (message.Msg != 0x47 || checkingBounds)
            {
                base.WndProc(ref message);
                return;
            }

            checkingBounds = true;
            try
            {
                base.WndProc(ref message);
                if (fullscreen || !Visible)
                    return;
                if (WindowState != FormWindowState.Normal)
                {
                    wasZoomed = true;
                    return;
                }

                if (wasZoomed && !lastNormal.IsEmpty && Bounds.Location == lastNormal.Location && Math.Abs(Width - lastNormal.Width) <= 32 && Math.Abs(Height - lastNormal.Height) <= 64 && Bounds.Size != lastNormal.Size)
                    Size = lastNormal.Size;
                wasZoomed = false;
                lastNormal = Bounds;
            }
            finally
            {
                checkingBounds = false;
            }
        }

        Rectangle normalBounds, zoomBounds;
        Tile leaveFull;
        void FullScreen()
        {
            if (dragging || erasing || current != null || panning)
                return;
            HideFonts();
            SuspendLayout();
            try
            {
                if (!fullscreen)
                {
                    wasMaximized = WindowState == FormWindowState.Maximized;
                    zoomBounds = Bounds;
                    normalBounds = wasMaximized ? RestoreBounds : Bounds;
                    fullscreen = true;
                    var screen = Screen.FromControl(this).Bounds;
                    SetStyleBits(Handle, -16, GetStyle(Handle, -16) & ~Chrome);
                    MaximizedBounds = new Rectangle(Point.Empty, screen.Size);
                    if (!wasMaximized)
                        ShowWindow(Handle, 3);
                    SetWindowPos(Handle, P.Zero, screen.Left, screen.Top, screen.Width, screen.Height, 0x24);
                }
                else
                {
                    fullscreen = false;
                    MaximizedBounds = Rectangle.Empty;
                    SetStyleBits(Handle, -16, GetStyle(Handle, -16) | Chrome);
                    if (wasMaximized && zoomBounds.IntersectsWith(Screen.FromControl(this).Bounds))
                    {
                        SetWindowPos(Handle, P.Zero, zoomBounds.X, zoomBounds.Y, zoomBounds.Width, zoomBounds.Height, 0x24);
                    }
                    else
                    {
                        ShowWindow(Handle, 9);
                        if (!Array.Exists(Screen.AllScreens, s => s.WorkingArea.IntersectsWith(normalBounds)))
                            normalBounds.Location = Screen.FromControl(this).WorkingArea.Location;
                        SetWindowPos(Handle, P.Zero, normalBounds.X, normalBounds.Y, normalBounds.Width, normalBounds.Height, 0x24);
                    }
                }

                leaveFull.Visible = fullscreen;
            }
            finally
            {
                ResumeLayout(true);
            }

            Arrange();
        }

        void Item(string label, string hint, Action action, bool enabled = true)
        {
            var item = new ToolStripMenuItem(label)
            {
                ShortcutKeyDisplayString = hint,
                Enabled = enabled,
                Padding = new Padding(S(10), S(6), S(10), S(6))
            };
            item.Click += delegate
            {
                action();
            };
            pictureMenu.Items.Add(item);
        }

        void PictureMenu(Point point)
        {
            if (Empty || busy || panning || dragging || erasing || current != null)
                return;
            if (pictureMenu != null)
                pictureMenu.Dispose();
            pictureMenu = new ContextMenuStrip
            {
                ShowImageMargin = false,
                ShowCheckMargin = false,
                Font = normal,
                Renderer = new Snap.Options.MenuStyle(),
                BackColor = panel,
                ForeColor = bright
            };
            int idx = point.X >= dx && point.X < dx + src.Width * z && point.Y >= dy && point.Y < dy + src.Height * z ? Hit(Local(point)) : -1;
            if (typing == null && idx >= 0)
            {
                selected = idx;
                Pick(Selected);
                Sync();
                if (Selected.kind == Tool.Text)
                    Item(L("編輯文字"), "", () => BeginText(marks[idx].pts[0], idx));
                Item(L("移動標註"), "V", () =>
                {
                    mode = Tool.Move;
                    Sync();
                });
                Item(L("刪除標註"), "Del", Delete);
                pictureMenu.Items.Add(new ToolStripSeparator());
            }

            Item(L("複製圖片"), "Ctrl+C", Done);
            Item(L("另存新檔"), "Ctrl+S", SaveAs);
            pictureMenu.Items.Add(new ToolStripSeparator());
            Item(L("復原"), "Ctrl+Z", Undo, typing == null && undo.Count > 0);
            Item(L("重做"), "Ctrl+Y", Redo, typing == null && redo.Count > 0);
            pictureMenu.Items.Add(new ToolStripSeparator());
            Item(L("放大"), "", () => Zoom(z * 1.2f, point));
            Item(L("縮小"), "", () => Zoom(z / 1.2f, point));
            Item(L("原始大小"), "100%", () => ScaleView(1));
            Item(L("符合視窗"), "0", Fit);
            Item(fullscreen ? L("離開全螢幕") : L("全螢幕"), "F11", FullScreen);
            pictureMenu.Items.Add(new ToolStripSeparator());
            Item(L("設定"), "", ShowSettings);
            pictureMenu.Show(pad, point);
        }

        void Pan(Point p)
        {
            panning = true;
            prev = p;
            pad.Capture = true;
            pad.Cursor = Cursors.SizeAll;
        }

        void EndPan()
        {
            panning = false;
            pad.Cursor = mode == Tool.Text ? Cursors.IBeam : mode == Tool.Move ? Cursors.Hand : Cursors.Cross;
        }

        void Down(object sender, MouseEventArgs e)
        {
            if (Empty || panning || dragging || erasing || current != null)
                return;
            prev = e.Location;
            if (picker.Visible)
            {
                HideFonts();
                return;
            }

            if (e.Button == MouseButtons.Middle)
            {
                Pan(e.Location);
                return;
            }

            if (e.Button != MouseButtons.Left)
                return;
            if (typing != null)
            {
                Commit();
                return;
            }

            pad.Focus();
            if (mode == Tool.Move && (e.X < dx || e.Y < dy || e.X >= dx + z * src.Width || e.Y >= dy + z * src.Height))
            {
                selected = -1;
                Sync();
                Pan(e.Location);
                return;
            }

            if (e.X < dx || e.Y < dy || e.X >= dx + z * src.Width || e.Y >= dy + z * src.Height)
            {
                selected = -1;
                Sync();
                return;
            }

            var a = Local(e.Location);
            int idx = Hit(a);
            if (mode == Tool.Text || (e.Clicks > 1 && idx >= 0 && marks[idx].kind == Tool.Text))
            {
                BeginText(a, idx >= 0 && marks[idx].kind == Tool.Text ? idx : -1);
                return;
            }

            if (mode == Tool.Move)
            {
                selected = idx;
                dragging = selected >= 0;
                changed = false;
                initial = a;
                origin = Selected;
                if (dragging)
                    Pick(origin);
                Sync();
                if (!dragging)
                    Pan(e.Location);
                return;
            }

            if (mode == Tool.Eraser)
            {
                changed = false;
                erasing = true;
                Erase(a);
                return;
            }

            current = new Mark
            {
                kind = mode
            };
            Style(current);
            current.pts.Add(a);
            pad.Invalidate();
        }

        void MovePen(object sender, MouseEventArgs e)
        {
            if (panning)
            {
                if (prev == e.Location)
                    return;
                fit = false;
                dx += e.X - prev.X;
                dy += e.Y - prev.Y;
                prev = e.Location;
                pad.Invalidate();
                return;
            }

            if (!dragging && !erasing && current == null)
                return;
            var p = Local(e.Location);
            if (dragging)
            {
                float x = p.X - initial.X, y = p.Y - initial.Y;
                if (!changed && Math.Abs(x) + Math.Abs(y) < 2 / z)
                    return;
                if (!changed)
                    SaveState();
                changed = true;
                var m = origin.Clone();
                m.Translate(x, y);
                marks[selected] = m;
                pad.Invalidate();
                return;
            }

            if (erasing)
            {
                Erase(p);
                return;
            }

            if (current.kind != Tool.Pen && current.kind != Tool.Marker && current.pts.Count > 1)
                current.pts.RemoveAt(1);
            if (current.pts[current.pts.Count - 1] != p)
                current.pts.Add(p);
            pad.Invalidate();
        }

        void Up(object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Right)
            {
                PictureMenu(e.Location);
                return;
            }

            if (panning)
            {
                MovePen(sender, e);
                EndPan();
                return;
            }

            MovePen(sender, e);
            bool modified = (dragging || erasing) && changed;
            panning = erasing = false;
            if (dragging)
            {
                dragging = false;
                origin = null;
                Sync();
            }

            if (current != null)
            {
                if (current.pts.Count > 1 || mode == Tool.Pen || mode == Tool.Marker)
                {
                    SaveState();
                    marks.Add(current);
                    modified = true;
                }

                current = null;
                Sync();
            }

            if (modified)
                Edited();
        }

        Bitmap Export(bool flatten = false)
        {
            if (flatten && Image.IsAlphaPixelFormat(src.PixelFormat))
            {
                var flat = new Bitmap(src.Width, src.Height, PixelFormat.Format32bppRgb);
                using (var g = Graphics.FromImage(flat))
                {
                    g.Clear(Color.White);
                    g.DrawImageUnscaled(src, 0, 0);
                    DrawMarks(g);
                }

                return flat;
            }

            var b = src.Clone(new Rectangle(Point.Empty, src.Size), src.PixelFormat);
            using (var g = Graphics.FromImage(b))
                DrawMarks(g);
            return b;
        }

        readonly System.Windows.Forms.Timer textDelay = new System.Windows.Forms.Timer
        {
            Interval = 190
        };
        readonly System.Windows.Forms.Timer statusDelay = new System.Windows.Forms.Timer
        {
            Interval = 1550
        };
        string copyStatus;
        bool draftCopied;
        public void ClearPending()
        {
            textDelay.Stop();
        }

        void Report(string s)
        {
            copyStatus = s;
            statusDelay.Stop();
            statusDelay.Start();
            foot.Invalidate();
        }

        void SendImage(bool manual)
        {
            textDelay.Stop();
            if (Empty || src == null || (!manual && !autoCopy))
                return;
            try
            {
                using (var b = Export())
                    CopyPic(b);
                if (typing != null)
                    draftCopied = true;
                Report(manual ? L("已複製圖片") : L("已自動複製"));
            }
            catch (Exception ex)
            {
                Report(L("複製失敗，請按 Ctrl+C 重試"));
                if (manual)
                    Error(ex);
            }
        }

        void Edited(bool wait = false)
        {
            if (!autoCopy || Empty)
                return;
            textDelay.Stop();
            if (wait)
                textDelay.Start();
            else
                SendImage(false);
        }

        void Done()
        {
            SendImage(true);
        }

        static ImageFormat FormatOf(string name)
        {
            switch (System.IO.Path.GetExtension(name).ToLowerInvariant())
            {
                case ".jpg":
                case ".jpeg":
                    return ImageFormat.Jpeg;
                case ".png":
                    return ImageFormat.Png;
                case ".tif":
                case ".tiff":
                    return ImageFormat.Tiff;
                case ".bmp":
                    return ImageFormat.Bmp;
                case ".gif":
                    return ImageFormat.Gif;
                default:
                    throw new ArgumentException(L("請使用 PNG、JPEG、BMP、TIFF 或 GIF 副檔名。"));
            }
        }

        void SaveImage(string name)
        {
            var fmt = FormatOf(name);
            bool flatten = fmt.Guid == ImageFormat.Jpeg.Guid || fmt.Guid == ImageFormat.Bmp.Guid || fmt.Guid == ImageFormat.Gif.Guid;
            using (var b = Export(flatten))
            using (var data = new MemoryStream())
            {
                if (fmt.Guid == ImageFormat.Jpeg.Guid)
                {
                    var encoder = Array.Find(ImageCodecInfo.GetImageEncoders(), a => a.FormatID == fmt.Guid);
                    using (var options = new EncoderParameters(1))
                    {
                        options.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, (long)jpeg);
                        b.Save(data, encoder, options);
                    }
                }
                else
                    b.Save(data, fmt);
                using (var file = new FileStream(name, FileMode.Create, FileAccess.Write, FileShare.None))
                    data.WriteTo(file);
            }
        }

        void SaveAs()
        {
            HideFonts();
            Commit();
            using (var dlg = new SaveFileDialog
            {
                Title = L("另存新檔"),
                FileName = "SDRSnip_" + DateTime.Now.ToString("yyyyMMdd_HHmmss"),
                Filter = "PNG|*.png|JPEG|*.jpg;*.jpeg|BMP|*.bmp|TIFF|*.tif;*.tiff|GIF|*.gif",
                FilterIndex = format,
                AddExtension = true,
                OverwritePrompt = true,
                RestoreDirectory = true
            }

            )
            {
                if (dlg.ShowDialog(this) != DialogResult.OK)
                    return;
                try
                {
                    SaveImage(dlg.FileName);
                    Text = L("已儲存") + "    " + System.IO.Path.GetFileName(dlg.FileName) + "    ·    SDRSnip";
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, ex.Message, L("無法儲存圖片"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys key)
        {
            if (!Empty && key == (Keys.Control | Keys.C))
            {
                Done();
                return true;
            }

            if (dragging || current != null || erasing || panning)
                return base.ProcessCmdKey(ref msg, key);
            if (picker.Visible)
            {
                if (key == Keys.Escape)
                {
                    HideFonts();
                    return true;
                }

                if (key == Keys.Enter)
                {
                    AcceptFont();
                    return true;
                }

                if (key == Keys.Down || key == Keys.Up)
                {
                    if (fonts.Items.Count > 0)
                        fonts.SelectedIndex = Math.Max(0, Math.Min(fonts.Items.Count - 1, fonts.SelectedIndex + (key == Keys.Up ? -1 : 1)));
                    return true;
                }

                return base.ProcessCmdKey(ref msg, key);
            }

            if (key == Keys.F11 || (fullscreen && key == Keys.Escape && typing == null))
            {
                FullScreen();
                return true;
            }

            if (!Empty && (key == Keys.Apps || key == (Keys.Shift | Keys.F10)))
            {
                PictureMenu(new Point(pad.Width / 2, pad.Height / 2));
                return true;
            }

            if (key == (Keys.Control | Keys.N))
            {
                StartShot();
                return true;
            }

            if (Empty)
            {
                if (key == Keys.Escape)
                {
                    Close();
                    return true;
                }

                return base.ProcessCmdKey(ref msg, key);
            }

            if (key == (Keys.Control | Keys.S) || key == (Keys.Control | Keys.Shift | Keys.S))
            {
                SaveAs();
                return true;
            }

            if (num.Focused)
            {
                if (key == Keys.Enter || key == Keys.Escape)
                {
                    if (key == Keys.Escape)
                        num.Text = Amount.ToString();
                    if (typing != null)
                        entry.Focus();
                    else
                        pad.Focus();
                    return true;
                }

                return base.ProcessCmdKey(ref msg, key);
            }

            if (IsText && key == (Keys.Control | Keys.B))
            {
                bold = !bold;
                ApplyStyle();
                return true;
            }

            if (IsText && key == (Keys.Control | Keys.I))
            {
                italic = !italic;
                ApplyStyle();
                return true;
            }

            if (typing != null)
            {
                if (key == Keys.Escape)
                {
                    CancelText();
                    return true;
                }

                if (key == Keys.Enter)
                {
                    Commit();
                    return true;
                }

                if (key == (Keys.Shift | Keys.Enter))
                {
                    entry.SelectedText = Environment.NewLine;
                    return true;
                }

                return base.ProcessCmdKey(ref msg, key);
            }

            if (key == Keys.Escape)
            {
                Close();
                return true;
            }

            if (key == Keys.Delete)
            {
                Delete();
                return true;
            }

            if (key == (Keys.Control | Keys.Z))
            {
                Undo();
                return true;
            }

            if (key == (Keys.Control | Keys.Y))
            {
                Redo();
                return true;
            }

            if (key == Keys.Enter)
            {
                Done();
                return true;
            }

            if (key == Keys.D0)
            {
                Fit();
                return true;
            }

            for (int i = 0; i < keys.Length; i++)
                if (key == (Keys)keys[i][0])
                {
                    Choose((Tool)i);
                    return true;
                }

            return base.ProcessCmdKey(ref msg, key);
        }
    }

    static readonly string[] codes =
    {
        "auto",
        "zh-TW",
        "zh-CN",
        "en",
        "ja",
        "ko",
        "fr",
        "de",
        "es",
        "pt",
        "it",
        "ru"
    };
    static readonly string[] languageNames =
    {
        "跟隨 Windows",
        "繁體中文",
        "简体中文",
        "English",
        "日本語",
        "한국어",
        "Français",
        "Deutsch",
        "Español",
        "Português",
        "Italiano",
        "Русский"
    };
    static int language, locale;
    static readonly Dictionary<string, string[]> phrases = new Dictionary<string, string[]>();
    static Snap()
    {
        foreach (string line in translations.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var row = line.Split('|');
            phrases.Add(row[0], row);
        }
    }

    static int LocaleFor(string code)
    {
        string name = code.ToLowerInvariant();
        if (name.StartsWith("zh"))
            return name.Contains("hant") || name.Contains("-tw") || name.Contains("-hk") || name.Contains("-mo") || name == "zh-cht" ? 0 : 1;
        int index = Array.IndexOf(codes, name.Split('-')[0]);
        return index > 0 ? index - 1 : 2;
    }

    static void SelectLanguage(int choice)
    {
        language = choice;
        locale = choice == 0 ? LocaleFor(System.Globalization.CultureInfo.CurrentUICulture.Name) : choice - 1;
    }

    static string L(string key)
    {
        string[] options;
        return phrases.TryGetValue(key, out options) ? options[locale] : key;
    }

    static string Hint(string text)
    {
        int p = text.IndexOf("  ", StringComparison.Ordinal);
        return p < 0 ? L(text) : L(text.Substring(0, p)) + text.Substring(p);
    }

    static readonly int[] modifierValues =
    {
        12,
        3,
        6,
        5,
        10,
        9,
        14,
        7,
        13,
        11,
        15
    };
    static readonly string[] modifiers =
    {
        "Win + Shift",
        "Ctrl + Alt",
        "Ctrl + Shift",
        "Alt + Shift",
        "Win + Ctrl",
        "Win + Alt",
        "Win + Ctrl + Shift",
        "Ctrl + Alt + Shift",
        "Win + Alt + Shift",
        "Win + Ctrl + Alt",
        "Win + Ctrl + Alt + Shift"
    };
    static readonly string[] shortcuts = "A B C D E F G H I J K L M N O P Q R S T U V W X Y Z 0 1 2 3 4 5 6 7 8 9 F1 F2 F3 F4 F5 F6 F7 F8 F9 F10 F11".Split(' ');
    const int DefaultMod = 12, DefaultKey = 68;
    static int mod = DefaultMod, keyCode = DefaultKey;
    static int KeyValue(string key)
    {
        return key.Length == 1 ? key[0] : 111 + int.Parse(key.Substring(1));
    }

    static string KeyLabel(int v)
    {
        return v >= 112 ? "F" + (v - 111) : ((char)v).ToString();
    }

    static string Shortcut
    {
        get
        {
            return modifiers[Array.IndexOf(modifierValues, mod)] + " + " + KeyLabel(keyCode);
        }
    }

    static void RefreshUI()
    {
        if (tray != null && tray.ContextMenu != null)
        {
            tray.Text = "SDRSnip  ·  " + Shortcut;
            string[] labels =
            {
                "開啟截圖編輯器",
                "框選截圖",
                "框選並標註",
                "標註最近的截圖",
                "-",
                "設定",
                "結束"
            };
            for (int n = 0; n < labels.Length; n++)
                tray.ContextMenu.MenuItems[n].Text = L(labels[n]) + (n == 1 ? "    " + Shortcut : "");
        }

        if (editor != null && !editor.IsDisposed)
            editor.Translate();
    }

    const string translations = @"移動|移动|Move|移動|이동|Déplacer|Bewegen|Mover|Mover|Sposta|Сдвиг
畫筆|画笔|Pen|ペン|펜|Stylo|Stift|Lápiz|Caneta|Penna|Перо
螢光筆|荧光笔|Marker|蛍光ペン|형광펜|Surligneur|Marker|Marcador|Marcador|Evidenzia|Маркер
橡皮擦|橡皮擦|Eraser|消しゴム|지우개|Gomme|Radierer|Borrador|Borracha|Gomma|Ластик
直線|直线|Line|直線|직선|Ligne|Linie|Línea|Linha|Linea|Линия
矩形|矩形|Box|四角形|사각형|Rectangle|Rechteck|Rectángulo|Retângulo|Rettangolo|Рамка
橢圓|椭圆|Oval|楕円|타원|Ovale|Ellipse|Óvalo|Elipse|Ovale|Овал
文字|文字|Text|文字|텍스트|Texte|Text|Texto|Texto|Testo|Текст
截圖標註|截图标注|Annotate|注釈|주석|Annotation|Bearbeiten|Anotar|Anotar|Annota|Разметка
拖曳框選畫面，放開後開始標註|拖动框选画面，松开后开始标注|Drag to select an area, then release to annotate|範囲をドラッグして離すと注釈を追加できます|드래그하여 영역을 선택한 후 놓으면 편집할 수 있습니다|Délimitez la zone à annoter en faisant glisser la souris|Bereich ziehen und zum Bearbeiten loslassen|Arrastra para seleccionar y suelta para anotar|Arraste para selecionar e solte para anotar|Trascina per selezionare, rilascia per annotare|Выделите область и отпустите кнопку мыши для разметки
離開全螢幕|退出全屏|Exit full screen|全画面を終了|전체 화면 종료|Quitter le plein écran|Vollbild beenden|Salir de pantalla completa|Sair da tela cheia|Esci da schermo intero|Выйти из полноэкранного режима
全螢幕|全屏|Full screen|全画面|전체 화면|Plein écran|Vollbild|Pantalla completa|Tela cheia|Schermo intero|На весь экран
設定|设置|Settings|設定|설정|Options|Optionen|Ajustes|Ajustes|Opzioni|Настройки
新增截圖|新建截图|New snip|新規撮影|새 캡처|Capturer|Neu|Capturar|Capturar|Cattura|Снимок
復原|撤销|Undo|元に戻す|실행 취소|Annuler|Rückgängig|Deshacer|Desfazer|Annulla|Отменить
重做|重做|Redo|やり直す|다시 실행|Rétablir|Wiederholen|Rehacer|Refazer|Ripeti|Повторить
另存新檔|另存为|Save as|名前を付けて保存|다른 이름으로 저장|Enregistrer sous|Speichern unter|Guardar como|Salvar como|Salva con nome|Сохранить как
複製|复制|Copy|コピー|복사|Copier|Kopieren|Copiar|Copiar|Copia|Копия
選取顏色|选择颜色|Pick color|色を選択|색 선택|Choisir la couleur|Farbe wählen|Elegir color|Escolher cor|Scegli colore|Выбрать цвет
自訂顏色|自定义颜色|Custom color|色の設定|사용자 지정 색|Couleur personnalisée|Eigene Farbe|Color personalizado|Cor personalizada|Colore personalizzato|Свой цвет
粗體|粗体|Bold|太字|굵게|Gras|Fett|Negrita|Negrito|Grassetto|Полужирный
斜體|斜体|Italic|斜体|기울임꼴|Italique|Kursiv|Cursiva|Itálico|Corsivo|Курсив
刪除標註|删除标注|Delete annotation|注釈を削除|주석 삭제|Supprimer l’annotation|Anmerkung löschen|Eliminar anotación|Excluir anotação|Elimina nota|Удалить пометку
減小|减小|Decrease|小さく|줄이기|Réduire|Verkleinern|Reducir|Diminuir|Riduci|Уменьшить
增大|增大|Increase|大きく|늘리기|Agrandir|Vergrößern|Aumentar|Aumentar|Aumenta|Увеличить
大小（像素）|大小（像素）|Size in pixels|サイズ（ピクセル）|크기(픽셀)|Taille en pixels|Größe in Pixeln|Tamaño en píxeles|Tamanho em pixels|Dimensione in pixel|Размер в пикселях
輸入標註文字|输入标注文字|Type annotation|注釈を入力|주석 입력|Saisir du texte|Text eingeben|Escribir texto|Inserir texto|Inserisci testo|Введите текст
完成|完成|Done|完了|완료|OK|Fertig|Listo|Pronto|Fatto|Готово
取消|取消|Cancel|キャンセル|취소|Annuler|Abbrechen|Cancelar|Cancelar|Annulla|Отмена
縮小|缩小|Zoom out|縮小|축소|Zoom arrière|Verkleinern|Alejar|Reduzir|Riduci zoom|Отдалить
放大|放大|Zoom in|拡大|확대|Zoom avant|Vergrößern|Acercar|Ampliar|Ingrandisci|Приблизить
原始大小|原始大小|Actual size|実際のサイズ|실제 크기|Taille réelle|Originalgröße|Tamaño real|Tamanho real|Dimensioni reali|Исходный размер
符合視窗|适应窗口|Fit to window|画面に合わせる|창에 맞춤|Ajuster à la fenêtre|An Fenster anpassen|Ajustar a ventana|Ajustar à janela|Adatta alla finestra|По размеру окна
搜尋字型|搜索字体|Find font|フォントを検索|글꼴 검색|Chercher une police|Schrift suchen|Buscar fuente|Buscar fonte|Cerca carattere|Поиск шрифта
搜尋|搜索|Find|検索|검색|Filtre|Suche|Filtro|Filtro|Cerca|Поиск
找不到字型|找不到字体|No fonts found|フォントが見つかりません|글꼴을 찾을 수 없습니다|Aucune police|Keine Schrift gefunden|No hay fuentes|Nenhuma fonte|Nessun carattere|Шрифты не найдены
選擇字型|选择字体|Choose font|フォントを選択|글꼴 선택|Choisir une police|Schrift wählen|Elegir fuente|Escolher fonte|Scegli carattere|Выбрать шрифт
拖曳圖片平移，拖曳標註移動，雙擊文字編輯|拖动图片平移，拖动标注移动，双击文字编辑|Drag to pan or move annotations. Double-click text to edit.|ドラッグで画像や注釈を移動、文字をダブルクリックで編集|이미지나 주석을 드래그하고 텍스트를 더블 클릭하여 편집|Glisser pour déplacer, double-cliquer pour modifier le texte|Bild oder Markierung ziehen, Text per Doppelklick bearbeiten|Arrastra para mover. Doble clic para editar texto.|Arraste para mover. Clique duas vezes para editar o texto.|Trascina per spostare. Doppio clic per modificare il testo.|Перетаскивайте снимок или пометки. Двойной щелчок по тексту для правки.
點選或拖過標註即可擦除|单击或拖过标注即可擦除|Click or drag across annotations to erase|クリックまたはドラッグで注釈を消去|클릭하거나 드래그하여 주석 지우기|Cliquer ou faire glisser pour effacer|Zum Löschen klicken oder ziehen|Haz clic o arrastra para borrar|Clique ou arraste para apagar|Fai clic o trascina per cancellare|Щёлкните или проведите по пометкам, чтобы стереть
滾輪縮放   ·   中鍵平移   ·   右鍵選單   ·   F11 全螢幕|滚轮缩放 · 中键平移 · 右键菜单 · F11 全屏|Wheel to zoom · Middle drag to pan · Right-click for menu|ホイールで拡大縮小 · 中ボタンで移動 · 右クリックでメニュー|휠 확대 · 가운데 버튼 이동 · 우클릭 메뉴|Molette · Déplacer au clic central · Menu au clic droit|Mausrad zoomt · Mitteltaste bewegt · Rechtsklick für Menü|Rueda para zoom · Botón central para mover · Clic derecho|Roda para zoom · Botão central move · Botão direito abre menu|Rotella zoom · Tasto centrale sposta · Tasto destro menu|Колесо — масштаб · Средняя кнопка — сдвиг · Правая — меню
Enter 完成    ·    Shift + Enter 換行    ·    Esc 取消文字|Enter 完成 · Shift + Enter 换行 · Esc 取消|Enter to apply · Shift + Enter for new line · Esc to cancel|Enter 確定 · Shift + Enter 改行 · Esc キャンセル|Enter 완료 · Shift + Enter 줄 바꿈 · Esc 취소|Entrée valider · Maj + Entrée à la ligne · Échap annuler|Enter fertig · Shift + Enter neue Zeile · Esc abbrechen|Enter aceptar · Shift + Enter nueva línea · Esc cancelar|Enter aplicar · Shift + Enter nova linha · Esc cancelar|Invio fine · Maiusc + Invio a capo · Esc annulla|Enter готово · Shift + Enter новая строка · Esc отмена
編輯文字|编辑文字|Edit text|文字を編集|텍스트 편집|Modifier le texte|Text bearbeiten|Editar texto|Editar texto|Modifica testo|Изменить текст
移動標註|移动标注|Move annotation|注釈を移動|주석 이동|Déplacer l’annotation|Anmerkung bewegen|Mover anotación|Mover anotação|Sposta nota|Переместить пометку
複製圖片|复制图片|Copy image|画像をコピー|이미지 복사|Copier l’image|Bild kopieren|Copiar imagen|Copiar imagem|Copia immagine|Копировать изображение
已複製圖片|已复制图片|Image copied|コピーしました|이미지 복사됨|Image copiée|Bild kopiert|Imagen copiada|Imagem copiada|Immagine copiata|Изображение скопировано
已自動複製|已自动复制|Copied automatically|自動コピーしました|자동 복사됨|Copie automatique|Automatisch kopiert|Copia automática|Cópia automática|Copia automatica|Скопировано автоматически
複製失敗，請按 Ctrl+C 重試|复制失败，请按 Ctrl+C 重试|Copy failed. Retry with Ctrl+C.|コピー失敗。Ctrl+C で再試行|복사 실패. Ctrl+C로 재시도|Échec de copie. Réessayez avec Ctrl+C.|Kopieren fehlgeschlagen. Erneut mit Ctrl+C.|Error al copiar. Reintenta con Ctrl+C.|Falha ao copiar. Tente Ctrl+C.|Copia non riuscita. Riprova con Ctrl+C.|Ошибка копирования. Повторите с Ctrl+C.
已儲存|已保存|Saved|保存済み|저장됨|Enregistré|Gespeichert|Guardado|Salvo|Salvato|Сохранено
無法儲存圖片|无法保存图片|Cannot save image|画像を保存できません|이미지 저장 실패|Échec de l’enregistrement|Speichern fehlgeschlagen|Error al guardar|Erro ao salvar|Salvataggio non riuscito|Не удалось сохранить изображение
深色|深色|Dark|ダーク|어둡게|Sombre|Dunkel|Oscuro|Escuro|Scuro|Тёмная
淺色|浅色|Light|ライト|밝게|Clair|Hell|Claro|Claro|Chiaro|Светлая
開啟|开启|On|オン|켬|Oui|Ein|Sí|Sim|Sì|Вкл.
關閉|关闭|Off|オフ|끔|Non|Aus|No|Não|No|Выкл.
預設圖片格式|默认图片格式|Default format|既定の画像形式|기본 이미지 형식|Format par défaut|Standardformat|Formato predeterminado|Formato padrão|Formato predefinito|Формат по умолчанию
JPEG 品質|JPEG 质量|JPEG quality|JPEG 品質|JPEG 품질|Qualité JPEG|JPEG-Qualität|Calidad JPEG|Qualidade JPEG|Qualità JPEG|Качество JPEG
一般|常规|General|一般|일반|Général|Allgemein|General|Geral|Generale|Общие
登入時啟動|登录时启动|Start at sign-in|ログイン時に起動|로그인 시 시작|Lancer à la connexion|Bei Anmeldung starten|Iniciar al iniciar sesión|Iniciar ao entrar|Avvia all’accesso|Запуск при входе
登入 Windows 後在背景執行 SDRSnip|登录 Windows 后在后台运行 SDRSnip|Run SDRSnip in the background when you sign in|Windows へのサインイン時にバックグラウンドで実行|Windows 로그인 시 백그라운드에서 실행|Exécuter SDRSnip en arrière-plan dès la connexion|SDRSnip nach der Anmeldung im Hintergrund starten|Ejecutar SDRSnip en segundo plano al entrar en Windows|Executar SDRSnip em segundo plano ao entrar no Windows|Esegui SDRSnip in background all’accesso a Windows|Запускать SDRSnip в фоне при входе в Windows
自動複製|自动复制|Auto-copy|自動コピー|자동 복사|Copie automatique|Automatisch kopieren|Copia automática|Cópia automática|Copia automatica|Автокопирование
每次標註後，將整張圖片複製到剪貼簿|每次标注后将整张图片复制到剪贴板|Copy the full image after each edit|編集するたびに画像全体をコピー|편집할 때마다 전체 이미지 복사|Copier toute l’image après chaque modification|Nach jeder Änderung das ganze Bild kopieren|Copiar toda la imagen después de cada cambio|Copiar a imagem inteira após cada alteração|Copia l’intera immagine dopo ogni modifica|Копировать всё изображение после каждой правки
外觀模式|外观模式|Theme|テーマ|테마|Thème|Design|Tema|Tema|Tema|Оформление
1 到 100，數值越高，畫質越好。|1 到 100，数值越高，画质越好。|1–100. Higher values give better image quality.|1～100。大きいほど高画質になります。|1~100. 값이 높을수록 화질이 좋습니다.|De 1 à 100. Plus la valeur est élevée, meilleure est la qualité.|1–100. Höhere Werte ergeben eine bessere Bildqualität.|De 1 a 100. Un valor más alto mejora la calidad.|De 1 a 100. Valores maiores melhoram a qualidade.|Da 1 a 100. Valori più alti migliorano la qualità.|От 1 до 100. Чем больше значение, тем выше качество.
儲存|保存|Save|保存|저장|Enregistrer|Speichern|Guardar|Salvar|Salva|Сохранить
無法儲存設定|无法保存设置|Could not save settings|設定を保存できません|설정 저장 실패|Échec de l’enregistrement des options|Optionen konnten nicht gespeichert werden|No se pudieron guardar los ajustes|Falha ao salvar ajustes|Impossibile salvare le opzioni|Не удалось сохранить настройки
語言|语言|Language|言語|언어|Langue|Sprache|Idioma|Idioma|Lingua|Язык
跟隨 Windows|跟随 Windows|Use Windows language|Windows に合わせる|Windows 언어 사용|Langue de Windows|Windows-Sprache|Idioma de Windows|Idioma do Windows|Lingua di Windows|Язык Windows
截圖快捷鍵|截图快捷键|Capture shortcut|撮影キー|캡처 단축키|Raccourci|Tastenkürzel|Atajo de captura|Atalho de captura|Scorciatoia|Клавиши снимка
還原預設|还原默认|Reset|既定に戻す|기본값|Réinitialiser|Standard|Restablecer|Restaurar|Ripristina|Сбросить
快捷鍵已被占用或無法使用，請在設定中選擇其他組合。|快捷键已被占用或不可用，请在设置中选择其他组合。|Shortcut unavailable. Choose another combination in Settings.|使用できないキーです。設定で別の組み合わせを選んでください。|사용할 수 없는 단축키입니다. 설정에서 다른 조합을 선택하세요.|Raccourci indisponible. Choisissez-en un autre dans les options.|Kürzel nicht verfügbar. Bitte in den Optionen ein anderes wählen.|Atajo no disponible. Elige otra combinación en Ajustes.|Atalho indisponível. Selecione outro nos ajustes.|Scorciatoia non disponibile. Scegline un’altra nelle opzioni.|Сочетание недоступно. Выберите другое в настройках.
開啟截圖編輯器|打开截图编辑器|Open editor|エディターを開く|편집기 열기|Ouvrir l’éditeur|Editor öffnen|Abrir editor|Abrir editor|Apri editor|Открыть редактор
框選截圖|框选截图|Capture area|範囲を撮影|영역 캡처|Capturer une zone|Bereich aufnehmen|Capturar área|Capturar área|Cattura area|Снимок области
框選並標註|框选并标注|Capture and annotate|撮影して編集|캡처 및 편집|Capturer et annoter|Aufnehmen und bearbeiten|Capturar y anotar|Capturar e anotar|Cattura e annota|Снимок с разметкой
標註最近的截圖|标注最近的截图|Annotate last snip|直前の画像を編集|최근 캡처 편집|Annoter la dernière capture|Letzten Ausschnitt bearbeiten|Anotar última captura|Anotar última captura|Annota ultima cattura|Разметить последний снимок
結束|退出|Exit|終了|종료|Quitter|Beenden|Salir|Sair|Esci|Выход
截圖已開啟|截图已打开|Snip opened|画像を開きました|캡처 열림|Capture ouverte|Ausschnitt geöffnet|Captura abierta|Captura aberta|Cattura aperta|Снимок открыт
截圖已複製到剪貼簿|截图已复制到剪贴板|Snip copied to the clipboard|クリップボードにコピーしました|클립보드에 캡처 복사됨|Capture copiée dans le presse-papiers|Ausschnitt in die Zwischenablage kopiert|Captura copiada al portapapeles|Captura copiada para a área de transferência|Cattura copiata negli appunti|Снимок скопирован в буфер обмена
點一下即可編輯與標註。|点击即可编辑与标注。|Click to edit and annotate.|クリックして編集・注釈を追加。|클릭하여 편집하고 주석을 추가하세요.|Cliquez pour modifier et annoter.|Zum Bearbeiten anklicken.|Haz clic para editar y anotar.|Clique para editar e anotar.|Fai clic per modificare e annotare.|Нажмите для редактирования и разметки.
剪貼簿忙碌，請在編輯器按複製。|剪贴板忙，请在编辑器中点击复制。|Clipboard busy. Click Copy in the editor.|クリップボードは使用中です。編集画面でコピーしてください。|클립보드 사용 중. 편집기에서 복사를 누르세요.|Presse-papiers occupé. Cliquez sur Copier dans l’éditeur.|Zwischenablage belegt. Im Editor auf Kopieren klicken.|Portapapeles ocupado. Pulsa Copiar en el editor.|Área de transferência ocupada. Use Copiar no editor.|Appunti occupati. Premi Copia nell’editor.|Буфер занят. Нажмите «Копия» в редакторе.
剪貼簿忙碌，請稍後再試。|剪贴板忙，请稍后重试。|Clipboard busy. Try again.|クリップボードは使用中です。再試行してください。|클립보드 사용 중. 다시 시도하세요.|Presse-papiers occupé. Réessayez.|Zwischenablage belegt. Erneut versuchen.|Portapapeles ocupado. Reintenta.|Área de transferência ocupada. Tente novamente.|Appunti occupati. Riprova.|Буфер занят. Повторите попытку.
無法複製圖片。|无法复制图片。|Could not copy image.|画像をコピーできません。|이미지 복사 실패|Impossible de copier l’image.|Bild konnte nicht kopiert werden.|No se pudo copiar la imagen.|Falha ao copiar a imagem.|Impossibile copiare l’immagine.|Не удалось скопировать изображение.
找不到顯示器|找不到显示器|Display not found|画面が見つかりません|디스플레이를 찾을 수 없음|Écran introuvable|Bildschirm nicht gefunden|Pantalla no encontrada|Tela não encontrada|Schermo non trovato|Экран не найден
畫面擷取逾時|屏幕捕获超时|Capture timed out|キャプチャがタイムアウトしました|캡처 시간 초과|Délai de capture dépassé|Zeitüberschreitung bei Aufnahme|Tiempo de captura agotado|Tempo de captura esgotado|Tempo di cattura scaduto|Время захвата истекло
目前不支援旋轉的畫面|暂不支持旋转的屏幕|Rotated screens are unsupported|回転画面は非対応です|회전된 화면은 지원되지 않습니다|Écrans pivotés non pris en charge|Gedrehte Anzeigen nicht unterstützt|Pantallas giradas no admitidas|Telas giradas não são compatíveis|Schermi ruotati non supportati|Поворот экрана не поддерживается
無法讀取 SDR 白點|无法读取 SDR 白点|Cannot read SDR white level|SDR 白レベルを取得できません|SDR 흰색 수준 읽기 실패|Niveau de blanc SDR inaccessible|SDR-Weißpegel nicht verfügbar|Nivel de blanco SDR no disponible|Nível de branco SDR indisponível|Livello di bianco SDR non disponibile|Не удалось прочитать уровень белого SDR
未取得可用的高精度畫面|未能取得高精度画面|High-precision capture unavailable|高精度キャプチャ不可|고정밀 캡처 불가|Capture haute précision indisponible|Präzise Aufnahme nicht verfügbar|Captura de alta precisión no disponible|Captura de alta precisão indisponível|Acquisizione ad alta precisione non disponibile|Высокоточный захват недоступен
無法分配框選畫面|无法分配截图内存|Cannot allocate capture buffer|キャプチャ用メモリ不足|캡처 메모리 할당 실패|Mémoire de capture insuffisante|Kein Speicher für Aufnahme|Memoria insuficiente para capturar|Memória insuficiente para captura|Memoria insufficiente per la cattura|Нехватка памяти для захвата
請使用 PNG、JPEG、BMP、TIFF 或 GIF 副檔名。|请使用 PNG、JPEG、BMP、TIFF 或 GIF 扩展名。|Use PNG, JPEG, BMP, TIFF or GIF.|PNG、JPEG、BMP、TIFF、GIF を選択してください。|PNG, JPEG, BMP, TIFF, GIF 중 선택하세요.|Utilisez PNG, JPEG, BMP, TIFF ou GIF.|PNG, JPEG, BMP, TIFF oder GIF verwenden.|Usa PNG, JPEG, BMP, TIFF o GIF.|Use PNG, JPEG, BMP, TIFF ou GIF.|Usa PNG, JPEG, BMP, TIFF o GIF.|Выберите PNG, JPEG, BMP, TIFF или GIF.";
    static bool light;
    static Color Tone(int night, int day)
    {
        int c = light ? day : night;
        return Color.FromArgb(c >> 16, (c >> 8) & 255, c & 255);
    }

    static bool autoCopy = true;
    static int format = 1, jpeg = 95;
    static string settingsFile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SDRSnip", "preferences.ini");
    static string startupLink = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), "SDRSnip.lnk");
    static void ReadSettings()
    {
        SelectLanguage(0);
        try
        {
            if (!File.Exists(settingsFile))
                return;
            foreach (string line in File.ReadAllLines(settingsFile))
            {
                var pair = line.Split('=');
                int x;
                if (pair.Length != 2)
                    continue;
                if (pair[0] == "Language")
                {
                    SelectLanguage(Math.Max(0, Array.IndexOf(codes, pair[1])));
                    continue;
                }

                if (!int.TryParse(pair[1], out x))
                    continue;
                switch (pair[0])
                {
                    case "Modifiers":
                        if (Array.IndexOf(modifierValues, x) >= 0)
                            mod = x;
                        break;
                    case "Key":
                        if (x >= 48 && x <= 57 || x >= 65 && x <= 90 || x >= 112 && x <= 122)
                            keyCode = x;
                        break;
                    case "Format":
                        if (x >= 1 && x <= 5)
                            format = x;
                        break;
                    case "Quality":
                        if (x >= 1 && x <= 100)
                            jpeg = x;
                        break;
                    case "LightTheme":
                        light = x == 1;
                        break;
                    case "AutoCopy":
                        autoCopy = x != 0;
                        break;
                }
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    static void SetStartup(bool enable)
    {
        if (enable == File.Exists(startupLink))
            return;
        if (!enable)
        {
            File.Delete(startupLink);
            return;
        }

        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
        try
        {
            dynamic shortcut = shell.CreateShortcut(startupLink);
            try
            {
                shortcut.TargetPath = Application.ExecutablePath;
                shortcut.Arguments = "startup";
                shortcut.WorkingDirectory = Path.GetDirectoryName(Application.ExecutablePath);
                shortcut.IconLocation = Application.ExecutablePath + ",0";
                shortcut.Save();
            }
            finally
            {
                M.FinalReleaseComObject(shortcut);
            }
        }
        finally
        {
            M.FinalReleaseComObject(shell);
        }
    }

    static void StoreSettings(int f, int q, bool ac, bool start, int lang, int flags, int vk)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(settingsFile));
        string tmp = settingsFile + ".new";
        bool original = File.Exists(startupLink);
        try
        {
            File.WriteAllLines(tmp, new[] { "Language=" + codes[lang], "Modifiers=" + flags, "Key=" + vk, "Format=" + f, "Quality=" + q, "AutoCopy=" + (ac ? 1 : 0), "LightTheme=" + (light ? 1 : 0) });
            SetStartup(start);
            if (File.Exists(settingsFile))
                File.Replace(tmp, settingsFile, null);
            else
                File.Move(tmp, settingsFile);
        }
        catch
        {
            if (original != File.Exists(startupLink))
                SetStartup(original);
            throw;
        }

        format = f;
        jpeg = q;
        autoCopy = ac;
        SelectLanguage(lang);
        if (editor != null && !editor.IsDisposed)
            editor.ClearPending();
    }

    static Options preferences;
    static void ShowSettings()
    {
        if (busy)
            return;
        if (preferences != null && !preferences.IsDisposed)
        {
            preferences.Activate();
            return;
        }

        try
        {
            var owner = editor != null && !editor.IsDisposed && editor.Visible && !editor.IsMinimized ? editor : null;
            var work = owner == null ? Screen.FromPoint(Cursor.Position).WorkingArea : Screen.FromControl(owner).WorkingArea;
            using (preferences = new Options(work, owner == null ? work : owner.Bounds))
            {
                if (owner == null)
                    preferences.ShowDialog();
                else
                    preferences.ShowDialog(owner);
            }
        }
        catch (Exception e)
        {
            Error(e);
        }
        finally
        {
            preferences = null;
        }
    }

    sealed class Options : Form
    {
        [DllImport("user32")]
        static extern P MonitorFromRect(ref Edges r, uint flags);
        [DllImport("shcore")]
        static extern int GetDpiForMonitor(P monitor, int type, out uint x, out uint y);
        [DllImport("user32")]
        static extern bool AdjustWindowRectExForDpi(ref Edges r, int style, bool menu, int exStyle, uint dpi);
        [StructLayout(LayoutKind.Sequential)]
        struct Edges
        {
            public int l, t, r, b;
        }

        static Color C(int c)
        {
            return Color.FromArgb(c >> 16, (c >> 8) & 255, c & 255);
        }

        static Color bg
        {
            get
            {
                return Tone(0x202020, 0xf3f5f8);
            }
        }

        static Color card
        {
            get
            {
                return Tone(0x2c2c2c, 0xffffff);
            }
        }

        static Color ink
        {
            get
            {
                return Tone(0xf6f6f6, 0x1a2535);
            }
        }

        static Color muted
        {
            get
            {
                return Tone(0xbdbdbd, 0x516073);
            }
        }

        static Color blue
        {
            get
            {
                return Tone(0x76bdff, 0x175eac);
            }
        }

        static Color field
        {
            get
            {
                return Tone(0x383838, 0xf5f7fb);
            }
        }

        readonly bool originalTheme = light;
        readonly string[] themes =
        {
            L("深色"),
            L("淺色")
        };
        Choice theme, langButton, modsButton, keyButton, reset;
        int pendingLang = language, pendingMod = Array.IndexOf(modifierValues, mod), pendingKey = Array.IndexOf(shortcuts, KeyLabel(keyCode));
        void BuildShortcuts()
        {
            var langs = (string[])languageNames.Clone();
            langs[0] = L(langs[0]);
            langButton = new Choice(this, langs[pendingLang], false, true)
            {
                AccessibleName = L("語言")
            };
            langButton.Click += delegate
            {
                ShowList(langButton, langs, pendingLang, n =>
                {
                    pendingLang = n;
                    langButton.Text = langs[n];
                });
            };
            modsButton = new Choice(this, modifiers[pendingMod], false, true)
            {
                AccessibleName = L("截圖快捷鍵")
            };
            modsButton.Click += delegate
            {
                ShowList(modsButton, modifiers, pendingMod, n =>
                {
                    pendingMod = n;
                    modsButton.Text = modifiers[n];
                });
            };
            keyButton = new Choice(this, shortcuts[pendingKey], false, true)
            {
                AccessibleName = L("截圖快捷鍵")
            };
            keyButton.Click += delegate
            {
                ShowList(keyButton, shortcuts, pendingKey, n =>
                {
                    pendingKey = n;
                    keyButton.Text = shortcuts[n];
                });
            };
            reset = new Choice(this, L("還原預設"))
            {
                BackColor = card
            };
            reset.Click += delegate
            {
                pendingMod = Array.IndexOf(modifierValues, DefaultMod);
                pendingKey = Array.IndexOf(shortcuts, KeyLabel(DefaultKey));
                modsButton.Text = modifiers[pendingMod];
                keyButton.Text = shortcuts[pendingKey];
            };
        }

        float ScaleFor(uint dpi, Rectangle area)
        {
            return Math.Min(dpi / 96f, Math.Min((area.Width - 32) / 612f, (area.Height - 64 * dpi / 96f) / 616f));
        }

        void PreviewTheme(bool value)
        {
            light = value;
            theme.Text = themes[light ? 1 : 0];
            BackColor = bg;
            ForeColor = ink;
            start.BackColor = automatic.BackColor = slider.BackColor = type.BackColor = theme.BackColor = modsButton.BackColor = keyButton.BackColor = langButton.BackColor = reset.BackColor = card;
            apply.BackColor = cancel.BackColor = Tone(0x191919, 0xe9eef4);
            quality.BackColor = field;
            quality.ForeColor = ink;
            int dark = light ? 0 : 1;
            DwmSetWindowAttribute(Handle, 20, ref dark, 4);
            if (editor != null && !editor.IsDisposed)
                editor.ApplyTheme();
            Invalidate(true);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            if (DialogResult != DialogResult.OK && light != originalTheme)
            {
                light = originalTheme;
                if (editor != null && !editor.IsDisposed)
                    editor.ApplyTheme();
            }

            base.OnFormClosed(e);
        }

        float scale;
        int U(float n)
        {
            return (int)Math.Round(n * scale);
        }

        Rectangle R(int x, int y, int w, int h)
        {
            return new Rectangle(U(x), U(y), U(w), U(h));
        }

        Font regular, small, section, icons;
        Switch start, automatic;
        Choice type, apply, cancel;
        Level slider;
        Number quality;
        ContextMenuStrip menu;
        int index;
        static readonly string[] formats =
        {
            "PNG",
            "JPEG",
            "BMP",
            "TIFF",
            "GIF"
        };
        static void Box(Graphics g, Rectangle r, int arc, Color c, Color? line = null)
        {
            int d = Math.Min(arc * 2, Math.Min(r.Width - 1, r.Height - 1));
            if (d < 1)
                return;
            using (var p = new GraphicsPath())
            {
                p.AddArc(r.X, r.Y, d, d, 180, 90);
                p.AddArc(r.Right - d - 1, r.Y, d, d, 270, 90);
                p.AddArc(r.Right - d - 1, r.Bottom - d - 1, d, d, 0, 90);
                p.AddArc(r.X, r.Bottom - d - 1, d, d, 90, 90);
                p.CloseFigure();
                using (var b = new SolidBrush(c))
                    g.FillPath(b, p);
                if (line.HasValue)
                    using (var pen = new Pen(line.Value))
                        g.DrawPath(pen, p);
            }
        }

        static void Word(Graphics g, string text, Font f, Color c, Rectangle area, bool center = false)
        {
            TextRenderer.DrawText(g, text, f, area, c, TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | (center ? TextFormatFlags.HorizontalCenter : TextFormatFlags.Left));
        }

        static void Disk(Graphics g, Color c, int x, int y, int radius)
        {
            using (var b = new SolidBrush(c))
                g.FillEllipse(b, x - radius, y - radius, 2 * radius, 2 * radius);
        }

        void FocusLine(Control ctl, Graphics g)
        {
            if (ctl.Focused)
            {
                var r = ctl.ClientRectangle;
                r.Inflate(-1, -1);
                using (var p = new Pen(ink, 1))
                    g.DrawRectangle(p, r.X, r.Y, r.Width - 1, r.Height - 1);
            }
        }

        class Switch : CheckBox
        {
            Options o;
            bool hover;
            public Switch(Options owner, string name, bool initial)
            {
                o = owner;
                AccessibleName = name;
                Checked = initial;
                BackColor = card;
                Cursor = Cursors.Hand;
                AutoSize = false;
                SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            }

            protected override void OnMouseEnter(EventArgs e)
            {
                base.OnMouseEnter(e);
                hover = true;
                Invalidate();
            }

            protected override void OnMouseLeave(EventArgs e)
            {
                base.OnMouseLeave(e);
                hover = false;
                Invalidate();
            }

            protected override void OnCheckedChanged(EventArgs e)
            {
                base.OnCheckedChanged(e);
                Invalidate();
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(card);
                Word(g, Checked ? L("開啟") : L("關閉"), o.small, muted, o.R(0, 0, 42, 32), true);
                Box(g, o.R(48, 6, 41, 21), o.U(10), Checked ? (hover ? Tone(0x95ceff, 0x2469ba) : blue) : (hover ? Tone(0x484848, 0xced9e7) : Tone(0x363636, 0xe0e5ec)), Checked ? (Color? )null : muted);
                Disk(g, Checked ? bg : ink, o.U(Checked ? 78 : 58), o.U(16), o.U(hover ? 7 : 6));
                if (Focused && ShowFocusCues)
                    o.FocusLine(this, g);
            }
        }

        class Choice : Button
        {
            Options o;
            bool main, list, hover, down;
            public Choice(Options owner, string text, bool primary = false, bool dropdown = false)
            {
                o = owner;
                main = primary;
                list = dropdown;
                Text = text;
                AccessibleName = dropdown ? L("預設圖片格式") : text;
                Cursor = Cursors.Hand;
                BackColor = list ? card : Tone(0x191919, 0xe9eef4);
                FlatStyle = FlatStyle.Flat;
                FlatAppearance.BorderSize = 0;
                SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            }

            protected override void OnMouseEnter(EventArgs e)
            {
                base.OnMouseEnter(e);
                hover = true;
                Invalidate();
            }

            protected override void OnMouseLeave(EventArgs e)
            {
                base.OnMouseLeave(e);
                hover = down = false;
                Invalidate();
            }

            protected override void OnMouseDown(MouseEventArgs e)
            {
                down = true;
                base.OnMouseDown(e);
                Invalidate();
            }

            protected override void OnMouseUp(MouseEventArgs e)
            {
                down = false;
                base.OnMouseUp(e);
                Invalidate();
            }

            protected override bool ProcessCmdKey(ref Message m, Keys key)
            {
                if (list && (key == Keys.Down || key == Keys.Up || key == Keys.F4 || key == (Keys.Alt | Keys.Down)))
                {
                    PerformClick();
                    return true;
                }

                return base.ProcessCmdKey(ref m, key);
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(BackColor);
                Color surface = main ? (down ? Tone(0x5ca4e4, 0x0c477f) : hover ? Tone(0x92cbff, 0x2469ba) : blue) : (down ? Tone(0x303030, 0xffffff) : hover ? Tone(0x434343, 0xe3ebf6) : field);
                Box(g, ClientRectangle, o.U(5), surface, Focused && ShowFocusCues ? ink : main ? surface : Tone(0x494949, 0xd2d9e3));
                if (list)
                {
                    Word(g, Text, o.regular, ink, new Rectangle(o.U(10), 0, Width - o.U(40), Height));
                    Word(g, "\uE70D", o.icons, ink, new Rectangle(Width - o.U(32), 0, o.U(30), Height), true);
                }
                else
                    Word(g, Text, o.regular, main ? bg : ink, ClientRectangle, true);
            }
        }

        class Number : TextBox
        {
            public Action<int> Step;
            public Number()
            {
                BorderStyle = BorderStyle.None;
                BackColor = field;
                ForeColor = ink;
                TextAlign = HorizontalAlignment.Center;
                MaxLength = 3;
                AccessibleName = L("JPEG 品質");
            }

            protected override void OnKeyPress(KeyPressEventArgs e)
            {
                if (!char.IsControl(e.KeyChar) && !char.IsDigit(e.KeyChar))
                    e.Handled = true;
                base.OnKeyPress(e);
            }

            protected override void OnKeyDown(KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Up || e.KeyCode == Keys.Down)
                {
                    Step(e.KeyCode == Keys.Up ? 1 : -1);
                    e.SuppressKeyPress = true;
                    return;
                }

                base.OnKeyDown(e);
            }

            protected override void OnMouseWheel(MouseEventArgs e)
            {
                Step(Math.Sign(e.Delta));
            }
        }

        class Level : Control
        {
            Options o;
            public int Value;
            public Level(Options owner)
            {
                o = owner;
                Value = jpeg;
                Cursor = Cursors.Hand;
                BackColor = card;
                DoubleBuffered = true;
                TabStop = true;
                AccessibleName = L("JPEG 品質");
                AccessibleRole = AccessibleRole.Slider;
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                int left = o.U(11), right = Width - left, mid = Height / 2, x = left + (int)Math.Round((right - left) * (Value - 1) / 99f);
                using (var p = new Pen(Tone(0x909090, 0xb6c1ce), o.U(4)))
                {
                    p.StartCap = p.EndCap = LineCap.Round;
                    g.DrawLine(p, left, mid, right, mid);
                    p.Color = blue;
                    g.DrawLine(p, left, mid, x, mid);
                }

                Disk(g, Tone(0x525252, 0xaebccc), x, mid, o.U(10));
                Disk(g, field, x, mid, o.U(9));
                Disk(g, blue, x, mid, o.U(Capture ? 5 : 6));
                if (Focused && ShowFocusCues)
                    o.FocusLine(this, g);
            }

            void Track(int x)
            {
                o.SetValue(1 + (int)Math.Round(99d * (x - o.U(11)) / (Width - 2 * o.U(11))));
            }

            protected override void OnMouseDown(MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left)
                {
                    Focus();
                    Capture = true;
                    Track(e.X);
                }
            }

            protected override void OnMouseMove(MouseEventArgs e)
            {
                if (Capture)
                    Track(e.X);
            }

            protected override void OnMouseUp(MouseEventArgs e)
            {
                Capture = false;
                Invalidate();
            }

            protected override void OnMouseWheel(MouseEventArgs e)
            {
                o.SetValue(Value + Math.Sign(e.Delta));
            }

            protected override bool IsInputKey(Keys k)
            {
                return k == Keys.Left || k == Keys.Right || k == Keys.Up || k == Keys.Down || base.IsInputKey(k);
            }

            protected override void OnKeyDown(KeyEventArgs e)
            {
                switch (e.KeyCode)
                {
                    case Keys.Right:
                    case Keys.Up:
                        o.SetValue(Value + 1);
                        break;
                    case Keys.Left:
                    case Keys.Down:
                        o.SetValue(Value - 1);
                        break;
                    case Keys.Home:
                        o.SetValue(1);
                        break;
                    case Keys.End:
                        o.SetValue(100);
                        break;
                    default:
                        base.OnKeyDown(e);
                        return;
                }

                e.Handled = true;
            }
        }

        public class MenuStyle : ToolStripProfessionalRenderer
        {
            public MenuStyle()
            {
                RoundedEdges = false;
            }

            protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
            {
                e.Graphics.Clear(Tone(0x303030, 0xffffff));
            }

            protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
            {
                using (var p = new Pen(Tone(0x525252, 0xaebccc)))
                    e.Graphics.DrawRectangle(p, 0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
            }

            protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
            {
                var r = new Rectangle(Point.Empty, e.Item.Size);
                r.Inflate(-3, -1);
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                if (e.Item.Selected)
                    Box(e.Graphics, r, 4, Tone(0x474747, 0xe1ecfa));
                if (e.Item is ToolStripMenuItem && ((ToolStripMenuItem)e.Item).Checked)
                    Box(e.Graphics, new Rectangle(4, r.Height / 4, 4, r.Height / 2 + 1), 2, blue);
            }

            protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
            {
                using (var p = new Pen(Tone(0x474747, 0xdce3ec)))
                    e.Graphics.DrawLine(p, 6, e.Item.Height / 2, e.Item.Width - 6, e.Item.Height / 2);
            }

            protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
            {
                e.TextColor = e.Item.Enabled ? ink : Tone(0x838383, 0x919ba9);
                base.OnRenderItemText(e);
            }
        }

        void SetValue(int value)
        {
            value = Math.Min(100, Math.Max(1, value));
            slider.Value = value;
            slider.Invalidate();
            if (quality.Text != value.ToString())
                quality.Text = value.ToString();
        }

        void CommitValue()
        {
            int v;
            SetValue(int.TryParse(quality.Text, out v) ? v : slider.Value);
        }

        void ShowList(Choice button, string[] items, int selected, Action<int> choose)
        {
            if (menu != null)
                menu.Dispose();
            menu = new ContextMenuStrip
            {
                ShowImageMargin = false,
                ShowCheckMargin = false,
                Font = regular,
                Renderer = new MenuStyle(),
                BackColor = card,
                ForeColor = ink
            };
            for (int i = 0; i < items.Length; i++)
            {
                int n = i;
                var item = new ToolStripMenuItem(items[i])
                {
                    Checked = i == selected,
                    AutoSize = false,
                    Width = button.Width - 2,
                    Height = U(34),
                    TextAlign = ContentAlignment.MiddleLeft,
                    Padding = new Padding(U(12), 0, 0, 0)
                };
                item.Click += delegate
                {
                    choose(n);
                };
                menu.Items.Add(item);
            }

            menu.Show(button, new Point(0, button.Height + U(3)));
            menu.Items[selected].Select();
        }

        void Row(Graphics g, string icon, string title, string info, int y, int h, int width)
        {
            Word(g, icon, icons, ink, R(36, y, 26, h), true);
            Word(g, title, regular, ink, R(74, info == null ? y : y + 10, width, info == null ? h : 22));
            if (info != null)
                Word(g, info, small, muted, R(74, y + 33, width, 20));
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(bg);
            if (section == null)
                return;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Word(g, L("一般"), section, ink, R(22, 12, 420, 27));
            Box(g, R(20, 46, 572, 296), U(7), card, Tone(0x363636, 0xe0e5ec));
            Box(g, R(20, 389, 572, 128), U(7), card, Tone(0x363636, 0xe0e5ec));
            using (var pen = new Pen(Tone(0x404040, 0xe1e6ec)))
            {
                g.DrawLine(pen, U(21), U(110), U(590), U(110));
                g.DrawLine(pen, U(21), U(174), U(590), U(174));
                foreach (int y in new[]
                {
                    230,
                    286,
                    445
                }

                )
                    g.DrawLine(pen, U(21), U(y), U(590), U(y));
            }

            Row(g, "\uE7E8", L("登入時啟動"), L("登入 Windows 後在背景執行 SDRSnip"), 46, 64, 396);
            Row(g, "\uE8C8", L("自動複製"), L("每次標註後，將整張圖片複製到剪貼簿"), 110, 64, 396);
            Row(g, "\uE790", L("外觀模式"), null, 174, 56, 220);
            Row(g, "\uE774", L("語言"), null, 230, 56, 220);
            Row(g, "\uE765", L("截圖快捷鍵"), null, 286, 56, 122);
            Word(g, L("另存新檔"), section, ink, R(22, 355, 420, 27));
            Row(g, "\uE74E", L("預設圖片格式"), null, 389, 56, 230);
            Row(g, "\uE91B", L("JPEG 品質"), null, 445, 54, 152);
            Word(g, L("1 到 100，數值越高，畫質越好。"), small, muted, R(74, 485, 495, 24));
            Box(g, R(514, 454, 60, 33), U(5), field, Tone(0x494949, 0xd2d9e3));
            using (var p = new Pen(quality.Focused ? blue : Tone(0x919191, 0x9aa7b6), quality.Focused ? U(2) : 1))
                g.DrawLine(p, U(518), U(486), U(570), U(486));
            using (var b = new SolidBrush(Tone(0x191919, 0xe9eef4)))
                g.FillRectangle(b, 0, U(542), Width, Height);
            using (var p = new Pen(Tone(0x353535, 0xd7dfe8)))
                g.DrawLine(p, 0, U(542), Width, U(542));
        }

        Size WindowSize(uint dpi)
        {
            Edges r = new Edges
            {
                r = U(612),
                b = U(616)
            };
            var cp = CreateParams;
            if (AdjustWindowRectExForDpi(ref r, cp.Style, false, cp.ExStyle, dpi))
                return new Size(r.r - r.l, r.b - r.t);
            return SizeFromClientSize(new Size(U(612), U(616)));
        }

        void Place()
        {
            var old = new[]
            {
                regular,
                small,
                section,
                icons
            };
            regular = new Font("Microsoft JhengHei UI", 14 * scale, GraphicsUnit.Pixel);
            small = new Font("Microsoft JhengHei UI", 12.5f * scale, GraphicsUnit.Pixel);
            section = new Font("Microsoft JhengHei UI", 14 * scale, FontStyle.Bold, GraphicsUnit.Pixel);
            icons = new Font("Segoe Fluent Icons", 16 * scale, GraphicsUnit.Pixel);
            Font = regular;
            start.Bounds = R(485, 62, 92, 32);
            automatic.Bounds = R(485, 126, 92, 32);
            theme.Bounds = R(348, 185, 226, 34);
            langButton.Bounds = R(348, 241, 226, 34);
            modsButton.Bounds = R(200, 297, 193, 34);
            keyButton.Bounds = R(400, 297, 66, 34);
            reset.Bounds = R(473, 297, 101, 34);
            type.Bounds = R(348, 400, 226, 34);
            slider.Bounds = R(235, 453, 264, 35);
            quality.Bounds = R(518, 460, 52, 22);
            quality.Top = U(470) - quality.Height / 2;
            apply.Bounds = R(20, 562, 281, 34);
            cancel.Bounds = R(311, 562, 281, 34);
            foreach (var font in old)
                if (font != null)
                    font.Dispose();
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x02E0 && Visible && regular != null)
            {
                uint dpi = (uint)(m.WParam.ToInt64() & 65535);
                var target = (Edges)M.PtrToStructure(m.LParam, typeof(Edges));
                SuspendLayout();
                try
                {
                    scale = ScaleFor(dpi, Screen.FromPoint(new Point(target.l, target.t)).WorkingArea);
                    Bounds = new Rectangle(new Point(target.l, target.t), WindowSize(dpi));
                    Place();
                }
                finally
                {
                    ResumeLayout(true);
                }

                Invalidate(true);
                m.Result = P.Zero;
                return;
            }

            base.WndProc(ref m);
        }

        // Keep native dialog ownership without the WinForms off-screen owner, which
        // forces a second DPI switch to the primary display on mixed-scale desktops.
        protected override CreateParams CreateParams
        {
            get
            {
                var p = base.CreateParams;
                p.ExStyle &= ~0x40000;
                return p;
            }
        }

        public Options(Rectangle work) : this(work, work)
        {
        }

        public Options(Rectangle work, Rectangle center)
        {
            SuspendLayout();
            DoubleBuffered = true;
            AutoScaleMode = AutoScaleMode.None;
            StartPosition = FormStartPosition.Manual;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MinimizeBox = false;
            MaximizeBox = false;
            ShowInTaskbar = true;
            BackColor = bg;
            ForeColor = ink;
            Text = "SDRSnip  ·  " + L("設定");
            Icon = Brand.Window;
            Edges bounds = new Edges
            {
                l = work.Left,
                t = work.Top,
                r = work.Right,
                b = work.Bottom
            };
            uint dpi, dy;
            if (GetDpiForMonitor(MonitorFromRect(ref bounds, 2), 0, out dpi, out dy) != 0 || dpi == 0)
                dpi = 96;
            scale = ScaleFor(dpi, work);
            Size target = WindowSize(dpi);
            int x = Math.Max(work.Left, Math.Min(work.Right - target.Width, center.Left + (center.Width - target.Width) / 2));
            int y = Math.Max(work.Top, Math.Min(work.Bottom - target.Height, center.Top + (center.Height - target.Height) / 2));
            Bounds = new Rectangle(new Point(x, y), target);
            start = new Switch(this, L("登入時啟動"), File.Exists(startupLink));
            automatic = new Switch(this, L("自動複製"), autoCopy);
            index = format - 1;
            type = new Choice(this, formats[index], false, true);
            type.Click += delegate
            {
                ShowList(type, formats, index, n =>
                {
                    index = n;
                    type.Text = formats[n];
                });
            };
            theme = new Choice(this, themes[light ? 1 : 0], false, true)
            {
                AccessibleName = L("外觀模式")
            };
            theme.Click += delegate
            {
                ShowList(theme, themes, light ? 1 : 0, n => PreviewTheme(n == 1));
            };
            BuildShortcuts();
            slider = new Level(this);
            quality = new Number
            {
                Text = jpeg.ToString()
            };
            quality.Step = delegate (int change)
            {
                SetValue(slider.Value + change);
            };
            quality.GotFocus += delegate
            {
                quality.SelectAll();
                Invalidate(R(514, 454, 60, 34));
            };
            quality.LostFocus += delegate
            {
                CommitValue();
                Invalidate(R(514, 454, 60, 34));
            };
            quality.TextChanged += delegate
            {
                int v;
                if (int.TryParse(quality.Text, out v) && v >= 1 && v <= 100)
                {
                    slider.Value = v;
                    slider.Invalidate();
                }
            };
            cancel = new Choice(this, L("取消"))
            {
                DialogResult = DialogResult.Cancel
            };
            apply = new Choice(this, L("儲存"), true);
            apply.Click += delegate
            {
                try
                {
                    CommitValue();
                    int flags = modifierValues[pendingMod], vk = KeyValue(shortcuts[pendingKey]);
                    hot.Change(flags, vk, () => StoreSettings(index + 1, slider.Value, automatic.Checked, start.Checked, pendingLang, flags, vk));
                    RefreshUI();
                    DialogResult = DialogResult.OK;
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, ex.Message, L("無法儲存設定"));
                }
            };
            Controls.AddRange(new Control[] { start, automatic, theme, langButton, modsButton, keyButton, reset, type, slider, quality, apply, cancel });
            AcceptButton = apply;
            CancelButton = cancel;
            Place();
            ResumeLayout(true);
            // Create the HWND at its final DPI and position. Leave desktop animations enabled.
            int dark = light ? 0 : 1, rounded = 2;
            DwmSetWindowAttribute(Handle, 20, ref dark, 4);
            DwmSetWindowAttribute(Handle, 33, ref rounded, 4);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && menu != null)
            {
                menu.Dispose();
                menu = null;
            }

            base.Dispose(disposing);
            if (disposing && regular != null)
            {
                regular.Dispose();
                small.Dispose();
                section.Dispose();
                icons.Dispose();
                regular = null;
            }
        }
    }

    static bool once;
    [STAThread]
    static int Main(string[] args)
    {
        // Use the same identity for the taskbar, Start shortcut, and notifications.
        SetCurrentProcessExplicitAppUserModelID(AppId);
        SetProcessDpiAwarenessContext(new P(-4));
        Application.EnableVisualStyles();
        ReadSettings();
        once = (args.Length > 0 && args[0] == "once") || Path.GetFileNameWithoutExtension(Application.ExecutablePath).Contains("Once");
        bool first;
        using (Mutex instance = new Mutex(false, once ? null : "Local\\SDRSnipStudioV2", out first))
        {
            bool interactive = !once && (args.Length == 0 || args[0] != "startup");
            if (!first)
            {
                if (interactive)
                    for (int i = 0; i < 30; i++)
                    {
                        P h = FindWindow(null, HostName);
                        if (h != P.Zero && PostMessage(h, OpenMessage, P.Zero, P.Zero))
                            break;
                        Thread.Sleep(50);
                    }

                return 0;
            }

            EnsureNotifier();
            try
            {
                using (hot = new Hot())
                using (tray = new NotifyIcon())
                {
                    tray.Icon = Brand.Small;
                    tray.Text = "SDRSnip";
                    tray.BalloonTipClicked += delegate
                    {
                        if (activeToast == null)
                            EditNotification();
                    };
                    tray.Visible = true;
                    if (once)
                    {
                        var quit = new System.Windows.Forms.Timer
                        {
                            Interval = 60
                        };
                        quit.Tick += delegate
                        {
                            if (!busy && recent == null && (editor == null || editor.IsDisposed))
                                Application.Exit();
                        };
                        quit.Start();
                        Shoot();
                        Application.Run();
                        return 0;
                    }

                    tray.Icon = Brand.Small;
                    tray.Text = "SDRSnip  ·  " + Shortcut;
                    tray.ContextMenu = new ContextMenu();
                    tray.ContextMenu.MenuItems.Add("開啟截圖編輯器", delegate
                    {
                        OpenStudio();
                    });
                    tray.ContextMenu.MenuItems.Add("框選截圖", delegate
                    {
                        Shoot();
                    });
                    tray.ContextMenu.MenuItems.Add("框選並標註", delegate
                    {
                        Shoot(true);
                    });
                    var latest = tray.ContextMenu.MenuItems.Add("標註最近的截圖", delegate
                    {
                        EditNotification();
                    });
                    tray.ContextMenu.Popup += delegate
                    {
                        latest.Enabled = HasRecent;
                    };
                    tray.ContextMenu.MenuItems.Add("-");
                    tray.ContextMenu.MenuItems.Add("設定", delegate
                    {
                        ShowSettings();
                    });
                    tray.ContextMenu.MenuItems.Add("結束", delegate
                    {
                        Application.Exit();
                    });
                    RefreshUI();
                    if (!hot.Registered)
                        tray.ShowBalloonTip(5000, "SDRSnip · " + Shortcut, L("快捷鍵已被占用或無法使用，請在設定中選擇其他組合。"), ToolTipIcon.Warning);
                    tray.MouseClick += (sender, e) =>
                    {
                        if (e.Button == MouseButtons.Left)
                            OpenStudio();
                    };
                    tray.Visible = true;
                    using (EventWaitHandle ready = new EventWaitHandle(false, EventResetMode.ManualReset, "Local\\SDRSnipStudioReadyV2"))
                    {
                        ready.Set();
                        if (interactive)
                            OpenStudio();
                        try
                        {
                            Application.Run();
                        }
                        finally
                        {
                            ForgetSnip();
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Error(ex);
                return 1;
            }

            return 0;
        }
    }
}
