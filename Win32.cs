using System.Runtime.InteropServices;
using System.Text;

// Chamadas do Windows usadas pelo dock e pelos widgets.
static class W
{
    public delegate bool EnumProc(nint h, nint l);
    public delegate nint WndProcD(nint h, uint m, nint w, nint l);
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
    [StructLayout(LayoutKind.Sequential)] public struct APPBARDATA { public int cbSize; public nint hWnd; public uint uCallbackMessage, uEdge; public RECT rc; public nint lParam; }
    [StructLayout(LayoutKind.Sequential)] public struct MEMSTATUS { public uint len, load; public ulong total, livre, a, b, c, d, e; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] public struct WNDCLASS { public uint style; public nint proc; public int ce, we; public nint inst, icon, cursor, brush; public string menu, nome; }
    [StructLayout(LayoutKind.Sequential, Pack = 1)] public struct BLEND { public byte Op, Flags, Alpha, Format; }
    [StructLayout(LayoutKind.Sequential)] public struct ACCENT { public int Estado, Flags, Cor, Anim; }
    [StructLayout(LayoutKind.Sequential)] public struct WCAD { public int Attr; public nint Data; public int Size; }
    [StructLayout(LayoutKind.Sequential)] public struct LASTINPUT { public uint cb, tempo; }

    [DllImport("user32")] public static extern nint FindWindow(string c, string w);
    [DllImport("user32", CharSet = CharSet.Unicode)] public static extern nint FindWindowEx(nint pai, nint depois, string c, string w);
    [DllImport("user32")] public static extern bool ShowWindow(nint h, int c);
    [DllImport("user32")] public static extern bool IsWindow(nint h);
    [DllImport("user32")] public static extern bool IsWindowVisible(nint h);
    [DllImport("user32")] public static extern bool IsIconic(nint h);
    [DllImport("user32")] public static extern bool IsZoomed(nint h);
    [DllImport("user32")] public static extern bool SetForegroundWindow(nint h);
    [DllImport("user32")] public static extern nint GetForegroundWindow();
    [DllImport("user32")] public static extern nint GetShellWindow();
    [DllImport("user32")] public static extern bool EnumWindows(EnumProc f, nint l);
    [DllImport("user32")] public static extern nint GetWindow(nint h, uint c);
    [DllImport("user32")] public static extern int GetWindowLong(nint h, int i);
    [DllImport("user32", CharSet = CharSet.Unicode)] public static extern int GetWindowText(nint h, StringBuilder s, int n);
    [DllImport("user32")] public static extern uint GetWindowThreadProcessId(nint h, out uint pid);
    [DllImport("user32")] public static extern int RegisterWindowMessage(string s);
    [DllImport("user32")] public static extern void keybd_event(byte vk, byte sc, uint f, nint x);
    [DllImport("user32")] public static extern bool SetWindowPos(nint h, nint depois, int x, int y, int w, int c, uint f);
    [DllImport("user32")] public static extern bool PostMessage(nint h, int m, nint w, nint l);
    [DllImport("user32")] public static extern bool SendNotifyMessage(nint h, int m, nint w, nint l);
    [DllImport("user32")] public static extern nint SendMessageTimeout(nint h, int m, nint w, nint l, uint f, uint t, out nint r);
    [DllImport("user32")] public static extern bool AllowSetForegroundWindow(uint pid);
    [DllImport("user32", CharSet = CharSet.Unicode)] public static extern ushort RegisterClass(ref WNDCLASS c);
    [DllImport("user32", CharSet = CharSet.Unicode)] public static extern nint CreateWindowEx(int ex, string cls, string nome, uint st, int x, int y, int w, int h, nint pai, nint menu, nint inst, nint p);
    [DllImport("user32", CharSet = CharSet.Unicode)] public static extern nint DefWindowProc(nint h, uint m, nint w, nint l);
    [DllImport("user32")] public static extern bool DestroyWindow(nint h);
    [DllImport("user32")] public static extern bool UpdateLayeredWindow(nint h, nint dst, ref Point pt, ref Size sz, nint src, ref Point spt, int key, ref BLEND b, int f);
    [DllImport("user32")] public static extern nint GetDC(nint h);
    [DllImport("user32")] public static extern int ReleaseDC(nint h, nint dc);
    [DllImport("user32")] public static extern int SetWindowCompositionAttribute(nint h, ref WCAD d);
    [DllImport("user32")] public static extern bool GetLastInputInfo(ref LASTINPUT l);
    [DllImport("user32")] public static extern nint GetKeyboardLayout(uint thread);
    [DllImport("gdi32")] public static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32")] public static extern nint SelectObject(nint dc, nint o);
    [DllImport("gdi32")] public static extern bool DeleteObject(nint o);
    [DllImport("gdi32")] public static extern bool DeleteDC(nint dc);
    [DllImport("dwmapi")] public static extern int DwmGetWindowAttribute(nint h, int a, out int v, int s);
    [DllImport("dwmapi")] public static extern int DwmSetWindowAttribute(nint h, int a, ref int v, int s);
    [DllImport("kernel32")] public static extern nint OpenProcess(uint a, bool i, uint pid);
    [DllImport("kernel32")] public static extern bool CloseHandle(nint h);
    [DllImport("kernel32", CharSet = CharSet.Unicode)] public static extern bool QueryFullProcessImageName(nint h, int f, StringBuilder s, ref int n);
    [DllImport("kernel32")] public static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
    [DllImport("kernel32")] public static extern bool GlobalMemoryStatusEx(ref MEMSTATUS m);
    [DllImport("shell32")] public static extern nint SHAppBarMessage(uint m, ref APPBARDATA d);
    [DllImport("kernel32")] public static extern bool SetProcessWorkingSetSize(nint p, nint min, nint max);
    [DllImport("user32")] public static extern bool RegisterShellHookWindow(nint h);
    [DllImport("kernel32")] public static extern bool TerminateProcess(nint p, uint codigo);

    // Miniatura ao vivo de uma janela, desenhada pelo próprio Windows (DWM) — não gasta memória no dock.
    [StructLayout(LayoutKind.Sequential)] public struct THUMB { public uint flags; public RECT dest, src; public byte opacidade; public int visivel, soCliente; }
    [DllImport("dwmapi")] public static extern int DwmRegisterThumbnail(nint destino, nint origem, out nint id);
    [DllImport("dwmapi")] public static extern int DwmUnregisterThumbnail(nint id);
    [DllImport("dwmapi")] public static extern int DwmUpdateThumbnailProperties(nint id, ref THUMB p);
    [DllImport("dwmapi")] public static extern int DwmQueryThumbnailSourceSize(nint id, out Size s);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] public struct SHFILEINFO { public nint icone; public int i; public uint attr; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string nome; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string tipo; }
    [DllImport("shell32", CharSet = CharSet.Unicode)] public static extern nint SHGetFileInfo(string p, uint attr, ref SHFILEINFO i, int tam, uint f);
    [DllImport("user32")] public static extern bool DestroyIcon(nint h);
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] public struct SHFILEOP { public nint hwnd; public uint func; public string de, para; public ushort flags; public int abortado; public nint mapas; public string titulo; }
    [DllImport("shell32", CharSet = CharSet.Unicode)] public static extern int SHFileOperation(ref SHFILEOP op);

    // Ícone de qualquer arquivo, pasta ou atalho (o mesmo do Explorador).
    public static Bitmap IconeDe(string p)
    {
        var i = new SHFILEINFO(); W.SHGetFileInfo(p, 0, ref i, Marshal.SizeOf<SHFILEINFO>(), 0x100);   // SHGFI_ICON, grande
        if (i.icone == 0) return null;
        using var ic = Icon.FromHandle(i.icone); var b = ic.ToBitmap(); DestroyIcon(i.icone); return b;
    }

    // Manda arquivos para a Lixeira (dá para desfazer).
    public static void Reciclar(string[] arquivos)
    {
        var op = new SHFILEOP { func = 3, de = string.Join("\0", arquivos) + "\0\0", flags = 0x40 };   // FO_DELETE + FOF_ALLOWUNDO
        SHFileOperation(ref op);
    }

    public static readonly int TaskbarCreated = RegisterWindowMessage("TaskbarCreated");

    // Pressiona e solta uma combinação de teclas (ex.: Tecla(0x5B, 0x4E) = Win+N).
    public static void Tecla(params byte[] ks)
    {
        foreach (var k in ks) keybd_event(k, 0, 0, 0);
        for (int i = ks.Length - 1; i >= 0; i--) keybd_event(ks[i], 0, 2, 0);
    }

    // Abre arquivo, programa, pasta ou URI (ms-settings:..., https://...).
    public static void Abrir(string p, string args = null)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(p, args ?? "") { UseShellExecute = true }); } catch { }
    }

    public static string Caminho(uint pid)
    {
        var h = OpenProcess(0x1000, false, pid); if (h == 0) return "";
        var sb = new StringBuilder(1024); int n = 1024;
        QueryFullProcessImageName(h, 0, sb, ref n); CloseHandle(h);
        return sb.ToString();
    }

    // Segundos sem mexer no mouse/teclado.
    public static double Ocioso() { var l = new LASTINPUT { cb = 8 }; GetLastInputInfo(ref l); return (Environment.TickCount - (int)l.tempo) / 1000.0; }
}
