using System.Runtime.InteropServices;

// Bandeja (área de notificação): os apps mandam seus ícones (Shell_NotifyIcon) para a primeira janela "Shell_TrayWnd"
// que encontram. Criamos uma janela com esse nome acima da do Windows: recebemos os ícones e repassamos tudo ao Explorer.
static class Bandeja
{
    public class Ic { public nint hwnd; public uint id, cb, ver; public Guid guid; public Bitmap img; public string tip = ""; public bool oculto; }
    public static readonly List<Ic> Icones = new();
    static nint host; static W.WndProcD proc;

    public static nint Real() { var h = W.FindWindow("Shell_TrayWnd", null); return h != 0 && h == host ? W.FindWindowEx(0, h, "Shell_TrayWnd", null) : h; }

    public static void Iniciar(Rectangle area)
    {
        proc = HostProc;
        var wc = new W.WNDCLASS { proc = Marshal.GetFunctionPointerForDelegate(proc), inst = Marshal.GetHINSTANCE(typeof(Bandeja).Module), nome = "Shell_TrayWnd" };
        W.RegisterClass(ref wc);
        host = W.CreateWindowEx(0x88, "Shell_TrayWnd", null, 0x80000000, area.X, area.Y, area.Width, area.Height, 0, 0, wc.inst, 0);
        W.SendNotifyMessage(0xFFFF, W.TaskbarCreated, 0, 0);                    // pede aos apps que reenviem os ícones
    }

    public static void Parar()
    {
        if (host == 0) return;
        W.DestroyWindow(host); host = 0;
        W.SendNotifyMessage(0xFFFF, W.TaskbarCreated, 0, 0);                    // apps reenviam os ícones para a bandeja do Windows
    }

    public static void Manter()                                                  // a cada segundo
    {
        Icones.RemoveAll(b => !W.IsWindow(b.hwnd));                               // app fechou sem tirar o ícone
        if (host != 0 && W.FindWindow("Shell_TrayWnd", null) != host)            // o Explorer passou na frente (ex.: reiniciou)
        {
            W.SetWindowPos(host, -1, 0, 0, 0, 0, 0x13);
            if (W.FindWindow("Shell_TrayWnd", null) == host) W.SendNotifyMessage(0xFFFF, W.TaskbarCreated, 0, 0);
        }
    }

    static nint HostProc(nint h, uint m, nint w, nint l)
    {
        if (m != 0x4A) return W.DefWindowProc(h, m, w, l);                       // só interessa WM_COPYDATA
        try
        {
            W.SendMessageTimeout(Real(), 0x4A, w, l, 2, 3000, out var r);          // repassa ao Explorer (ícones e mensagens de AppBar)
            var dados = Marshal.ReadIntPtr(l, 2 * IntPtr.Size);
            if (Marshal.ReadIntPtr(l) == 1 && Marshal.ReadInt32(dados) == 0x34753423) { Processar(dados); r = 1; }
            return r;
        }
        catch { return 0; }
    }

    static void Processar(nint p)                                                // NOTIFYICONDATA (formato 32 bits) a partir do byte 8
    {
        int msg = Marshal.ReadInt32(p, 4), fl = Marshal.ReadInt32(p, 20);
        nint hwnd = Marshal.ReadInt32(p, 12); uint id = (uint)Marshal.ReadInt32(p, 16);
        var guid = (fl & 0x20) != 0 ? Marshal.PtrToStructure<Guid>(p + 944) : Guid.Empty;
        var ic = Icones.Find(x => guid != Guid.Empty ? x.guid == guid : x.hwnd == hwnd && x.id == id);
        if (msg == 2) { Icones.Remove(ic); return; }                             // NIM_DELETE
        if (ic == null) { if (msg > 1) return; Icones.Add(ic = new Ic { guid = guid }); }
        ic.hwnd = hwnd; ic.id = id;
        if ((fl & 1) != 0) ic.cb = (uint)Marshal.ReadInt32(p, 24);
        if ((fl & 2) != 0) try { using var i = Icon.FromHandle(Marshal.ReadInt32(p, 28)); var b = i.ToBitmap(); ic.img?.Dispose(); ic.img = b; } catch { }
        if ((fl & 4) != 0) ic.tip = Marshal.PtrToStringUni(p + 32);
        if ((fl & 8) != 0 && (Marshal.ReadInt32(p, 292) & 1) != 0) ic.oculto = (Marshal.ReadInt32(p, 288) & 1) != 0;
        if (msg == 4) ic.ver = (uint)Marshal.ReadInt32(p, 808);                 // NIM_SETVERSION
    }

    public static void Enviar(Ic b, params int[] msgs)                           // imita o clique da barra do Windows no ícone
    {
        if (b.cb == 0) return;
        W.GetWindowThreadProcessId(b.hwnd, out uint pid); W.AllowSetForegroundWindow(pid);
        var p = Cursor.Position;
        for (int k = 0; k < (b.ver >= 3 ? msgs.Length : Math.Min(msgs.Length, 2)); k++)
            W.PostMessage(b.hwnd, (int)b.cb, b.ver >= 4 ? (p.Y << 16) | (p.X & 0xFFFF) : (nint)b.id, b.ver >= 4 ? (nint)((b.id << 16) | (uint)msgs[k]) : msgs[k]);
    }
}
