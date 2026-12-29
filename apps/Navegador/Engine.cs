using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using Windows.Storage;
using Windows.System;

namespace Navegador
{
    // The Chromium engine of venetium-w10m (GPL-3.0, github.com/Computershik73/venetium-w10m), used unchanged through its C interface
    // (capi/venetium_w10m_capi.h). This app is its shell, so it is GPL-3.0 as well.
    internal static class Engine
    {
        private const string Dll = "venetium_engine.dll";

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern void venetium_w10m_set_logger(IntPtr fn);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern void venetium_w10m_set_event_sink(IntPtr sink);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern void venetium_w10m_set_panel(IntPtr panel);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern void venetium_w10m_set_search_url(byte[] url);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern void venetium_w10m_set_desktop_mode(int desktop);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern void venetium_w10m_set_screen(int width, int height);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern void venetium_w10m_set_dpi(int dpi);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern void venetium_w10m_resize(int width, int height);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern void venetium_w10m_set_keyboard_inset(int pixels);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern void venetium_w10m_app_state(int suspended);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern void venetium_w10m_memory_pressure(int level);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern void venetium_w10m_memory_status(int largestFree, int free, int app, int limit);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int venetium_w10m_presenting();
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern ulong venetium_w10m_presented_frames();
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern void venetium_w10m_input_touch(int id, int state, int x, int y, long timeQpc);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern void venetium_w10m_input_mouse(int message, int x, int y);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern void venetium_w10m_input_wheel(int x, int y, double dx, double dy);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern void venetium_w10m_input_key(int vkey, int down, uint modifiers);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)] public static extern void venetium_w10m_input_text(string text, int length);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern uint venetium_w10m_text_input_state();
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int venetium_w10m_tab_create(byte[] url, int select);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern void venetium_w10m_tab_close(int tab);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern void venetium_w10m_tab_select(int tab);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern void venetium_w10m_tab_navigate(int tab, byte[] text);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern void venetium_w10m_tab_forward(int tab);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern void venetium_w10m_tab_reload(int tab);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int venetium_w10m_back_button();
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int venetium_w10m_open_url(byte[] url);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern void venetium_w10m_dialog_reply(int id, int accepted, byte[] text);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern void venetium_w10m_permission_reply(int id, int granted);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern void venetium_w10m_file_reply(int id, byte[] paths);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern void venetium_w10m_clipboard_phone_text(byte[] text);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern void venetium_w10m_device_access_reply(int kind, int allowed);

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern void venetium_w10m_tab_stop(int tab);

        [DllImport("api-ms-win-core-synch-l1-1-0.dll")] private static extern uint WaitForSingleObjectEx(IntPtr handle, uint ms, bool alertable);
        [DllImport("api-ms-win-core-memory-l1-1-3.dll", SetLastError = true)] private static extern IntPtr VirtualAllocFromApp(IntPtr at, UIntPtr size, uint type, uint protection);
        [DllImport("api-ms-win-core-memory-l1-1-3.dll", SetLastError = true)] private static extern bool VirtualProtectFromApp(IntPtr at, UIntPtr size, uint protection, out uint old);
        [DllImport("api-ms-win-core-libraryloader-l2-1-0.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern IntPtr LoadPackagedLibrary(string name, int reserved);
        [DllImport("api-ms-win-core-libraryloader-l1-2-0.dll", CharSet = CharSet.Ansi, SetLastError = true)] private static extern IntPtr GetProcAddress(IntPtr module, string name);
        [DllImport("api-ms-win-core-processthreads-l1-1-0.dll", SetLastError = true)] private static extern IntPtr CreateThread(IntPtr attributes, UIntPtr stack, IntPtr start, IntPtr parameter, uint flags, IntPtr id);
        [DllImport("api-ms-win-core-handle-l1-1-0.dll")] private static extern bool CloseHandle(IntPtr handle);
        [DllImport("api-ms-win-core-memory-l1-1-0.dll")] private static extern UIntPtr VirtualQuery(IntPtr address, out MemoryInfo info, UIntPtr length);

        [StructLayout(LayoutKind.Sequential)]
        private struct MemoryInfo
        {
            public IntPtr BaseAddress;
            public IntPtr AllocationBase;
            public uint AllocationProtect;
            public UIntPtr RegionSize;
            public uint State;
            public uint Protect;
            public uint Type;
        }

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void LogFn(IntPtr line);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void TabStateFn(int tab, IntPtr url, IntPtr title, float progress, int loading, int canBack, int canForward, int secure);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void IntFn(int a);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void Int3Fn(int a, int b, int c);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void StrFn(IntPtr a);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void Str2Fn(IntPtr a, IntPtr b);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void Str3Fn(IntPtr a, IntPtr b, IntPtr c);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void StrIntFn(IntPtr a, int b);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void DialogFn(int id, int kind, IntPtr message, IntPtr text);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void PermissionFn(int id, int kind, IntPtr origin);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void FileFn(int id, IntPtr accept, int multiple, int mode);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void MediaFn(int state, IntPtr title, IntPtr artist, IntPtr album, IntPtr artwork, int buttons);

        // engine threads call these; the page moves them to the UI thread
        public static Action<int, string, string, float, bool, bool, bool> OnTabState;
        public static Action<int> OnTabOpened, OnTabClosed, OnTabSelected;
        public static Action<bool> OnFullscreen;
        public static Action<string> OnLaunchUri, OnClipboard, OnDownloadStarted;
        public static Action<string, string> OnDownloadDone;
        /// <summary>What the engine writes of its downloads: "download: address -> file" and "download: stopped, ...". Its events say neither.</summary>
        public static Action<string> OnLine;
        public static Action<int, int, string, string> OnDialog;
        public static Action<int, string, bool, int> OnFileChooser;

        // what is handed to native code has to outlive the run
        private static readonly List<object> Kept = new List<object>();

        private static IntPtr Pin<T>(T callback)
        {
            Kept.Add(callback);
            return Marshal.GetFunctionPointerForDelegate<T>(callback);
        }

        public static byte[] U8(string s)
        {
            byte[] b = Encoding.UTF8.GetBytes(s ?? string.Empty);
            byte[] z = new byte[b.Length + 1];
            Array.Copy(b, z, b.Length);
            return z;
        }

        public static string Str(IntPtr p)
        {
            if (p == IntPtr.Zero) return string.Empty;
            int n = 0;
            while (Marshal.ReadByte(p, n) != 0) n++;
            byte[] b = new byte[n];
            Marshal.Copy(p, b, 0, n);
            return Encoding.UTF8.GetString(b, 0, n);
        }

        private static IntPtr Wide(string s) { return Marshal.StringToHGlobalUni(s); }

        private static IntPtr Narrow(string s)
        {
            byte[] z = U8(s);
            IntPtr p = Marshal.AllocHGlobal(z.Length);
            Marshal.Copy(z, 0, p, z.Length);
            return p;
        }

        private static IntPtr _run;

        // ---- the language sites are asked for ----
        // The engine asks for the phone's regional language and has no switch for another. It learns it from Windows, so the entries of its
        // import table for those two questions are pointed here. Only when the language wanted is not that one already; anything unexpected leaves it as it was.

        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int LocaleInfoFn(IntPtr name, uint type, IntPtr into, int size);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int LocaleNameFn(IntPtr into, int size);
        [DllImport("api-ms-win-core-localization-l1-2-0.dll", EntryPoint = "GetLocaleInfoEx", SetLastError = true)] private static extern int RealLocaleInfo(IntPtr name, uint type, IntPtr into, int size);

        /// <summary>The language the engine would take by itself, "pt-PT".</summary>
        internal static string Region()
        {
            IntPtr b = Marshal.AllocHGlobal(180);
            try { return RealLocaleInfo(IntPtr.Zero, 0x5C, b, 85) > 0 ? Marshal.PtrToStringUni(b) : string.Empty; }
            catch (Exception) { return string.Empty; }
            finally { Marshal.FreeHGlobal(b); }
        }

        internal static int SpeakTo(IntPtr module, string language)
        {
            int done = 0;
            try
            {
                char[] name = (language + "\0").ToCharArray();
                Func<IntPtr, int, int> give = (into, size) =>
                {
                    if (size == 0) return name.Length;
                    if (into == IntPtr.Zero || size < name.Length) return 0;
                    Marshal.Copy(name, 0, into, name.Length);
                    return name.Length;
                };
                IntPtr info = Pin<LocaleInfoFn>((n, type, into, size) => n == IntPtr.Zero && type == 0x5C ? give(into, size) : RealLocaleInfo(n, type, into, size));
                IntPtr user = Pin<LocaleNameFn>((into, size) => give(into, size));
                IntPtr head = module + Marshal.ReadInt32(module, 60) + 24;
                int row = Marshal.ReadInt32(head, (Marshal.ReadInt16(head) == 0x20B ? 112 : 96) + 8);
                for (; row != 0 && Marshal.ReadInt32(module, row + 12) != 0; row += 20)
                {
                    int names = Marshal.ReadInt32(module, row), slots = Marshal.ReadInt32(module, row + 16);
                    if (names == 0) continue;
                    for (int i = 0; ; i++)
                    {
                        long n = IntPtr.Size == 8 ? Marshal.ReadInt64(module, names + i * 8) : Marshal.ReadInt32(module, names + i * 4);
                        if (n == 0) break;
                        if (n < 0) continue;   // asked for by number
                        string f = Str(module + (int)n + 2);
                        IntPtr to = f == "GetLocaleInfoEx" ? info : f == "GetUserDefaultLocaleName" ? user : IntPtr.Zero;
                        if (to == IntPtr.Zero) continue;
                        IntPtr slot = module + slots + i * IntPtr.Size;
                        uint was;
                        if (!VirtualProtectFromApp(slot, (UIntPtr)(uint)IntPtr.Size, 4, out was)) continue;   // PAGE_READWRITE
                        Marshal.WriteIntPtr(slot, to);
                        VirtualProtectFromApp(slot, (UIntPtr)(uint)IntPtr.Size, was, out was);
                        done++;
                    }
                }
            }
            catch (Exception ex) { Log.Write("lingua dos sites: " + ex.Message); }
            return done;
        }

        // the DLL is 180 MB: this takes seconds, so it runs off the UI thread
        public static string Load()
        {
            IntPtr module = LoadPackagedLibrary(Dll, 0);
            if (module == IntPtr.Zero) return "LoadPackagedLibrary falhou: " + Marshal.GetLastWin32Error();
            string want = Browser.WantedLanguage();
            if (want.Length > 0) Log.Write("lingua dos sites: " + want + ", " + SpeakTo(module, want));
            _run = GetProcAddress(module, "venetium_w10m_run");
            if (_run == IntPtr.Zero) return "o motor não tem venetium_w10m_run";
            venetium_w10m_set_logger(Pin<LogFn>(line => { string s = Str(line); if (OnLine != null && s.StartsWith("download: ", StringComparison.Ordinal)) OnLine(s); if (s.IndexOf("127.0.0.1:53682", StringComparison.Ordinal) >= 0 || s.IndexOf("accounts.google.com", StringComparison.Ordinal) >= 0) return; if (SiteConfig.Name != "Galeria" || s.StartsWith("download: ", StringComparison.Ordinal) || s.IndexOf("http", StringComparison.OrdinalIgnoreCase) < 0) Log.Write(s.StartsWith("download: ", StringComparison.Ordinal) && s.IndexOf(" -> ", StringComparison.Ordinal) > 0 ? "download: " + s.Substring(s.LastIndexOf(" -> ", StringComparison.Ordinal) + 4) : s); }));

            IntPtr[] sink =
            {
                Pin<TabStateFn>((t, u, ti, p, l, b, f, s) => { if (OnTabState != null) OnTabState(t, Str(u), Str(ti), p, l != 0, b != 0, f != 0); }),
                Pin<Int3Fn>((t, o, s) => { if (OnTabOpened != null) OnTabOpened(t); }),
                Pin<IntFn>(t => { if (OnTabClosed != null) OnTabClosed(t); }),
                Pin<IntFn>(t => { if (OnTabSelected != null) OnTabSelected(t); }),
                Pin<IntFn>(on => { if (OnFullscreen != null) OnFullscreen(on != 0); }),
                Pin<StrFn>(u => { if (OnLaunchUri != null) OnLaunchUri(Str(u)); }),
                Pin<Str2Fn>((p, m) => { if (OnDownloadDone != null) OnDownloadDone(Str(p), Str(m)); }),
                Pin<DialogFn>((id, k, m, d) => { if (OnDialog != null) OnDialog(id, k, Str(m), Str(d)); }),
                Pin<PermissionFn>((id, k, o) => venetium_w10m_permission_reply(id, 0)),
                Pin<FileFn>((id, a, m, mode) => { if (OnFileChooser != null) OnFileChooser(id, Str(a), m != 0, mode); }),
                Pin<StrFn>(t => { if (OnClipboard != null) OnClipboard(Str(t)); }),
                Pin<IntFn>(c => { }),
                Pin<StrIntFn>((p, f) => { }),
                Pin<StrFn>(n => { if (OnDownloadStarted != null) OnDownloadStarted(Str(n)); }),
                Pin<Str3Fn>((a, b, c) => { }),
                Pin<IntFn>(c => { }),
                Pin<MediaFn>((s, a, b, c, d, e) => { }),
                Pin<IntFn>(k => venetium_w10m_device_access_reply(k, 0))
            };
            IntPtr block = Marshal.AllocHGlobal(sink.Length * IntPtr.Size);
            for (int i = 0; i < sink.Length; i++) Marshal.WriteIntPtr(block, i * IntPtr.Size, sink[i]);
            venetium_w10m_set_event_sink(block);
            return null;
        }

        // venetium_w10m_config for 32-bit ARM: the double sits at offset 24, the struct is 48 bytes
        public static bool Start(string install, string profile, string cache, string temp, int width, int height, double scale, bool jit, string switches, string url)
        {
            IntPtr c = Marshal.AllocHGlobal(48);
            Marshal.WriteIntPtr(c, 0, Wide(install));
            Marshal.WriteIntPtr(c, 4, Wide(profile));
            Marshal.WriteIntPtr(c, 8, Wide(cache));
            Marshal.WriteIntPtr(c, 12, Wide(temp));
            Marshal.WriteInt32(c, 16, width);
            Marshal.WriteInt32(c, 20, height);
            Marshal.WriteInt64(c, 24, BitConverter.DoubleToInt64Bits(scale));
            Marshal.WriteInt32(c, 32, jit ? 1 : 0);
            Marshal.WriteIntPtr(c, 36, Narrow(switches));
            Marshal.WriteIntPtr(c, 40, Narrow(url));
            // venetium_w10m_run is the thread's own entry: 8 MB of stack (reserved) that a managed thread cannot ask for
            const uint StackIsReservation = 0x00010000;
            IntPtr thread = CreateThread(IntPtr.Zero, (UIntPtr)(8u * 1024 * 1024), _run, c, StackIsReservation, IntPtr.Zero);
            if (thread == IntPtr.Zero) return false;
            _thread = thread;   // kept open: it is how the page knows the engine is still there
            return true;
        }

        private static IntPtr _thread;

        private static volatile bool _gone;

        /// <summary>The engine's own thread came to its end: it closed itself, or never got going.</summary>
        public static bool Stopped()
        {
            try { if (_thread == IntPtr.Zero || WaitForSingleObjectEx(_thread, 0, false) != 0) return false; }
            catch (Exception ex) { Log.Write("motor: " + ex.Message); _thread = IntPtr.Zero; return false; }   // never in the way of the page's own work
            CloseHandle(_thread);
            _thread = IntPtr.Zero;
            _gone = true;
            return true;
        }

        /// <summary>
        /// Whether the phone lets the app make code run from memory, which the fast JavaScript needs. Without interop unlock it may not,
        /// and the engine would close at the first page: then it is started without it, slower but working.
        /// </summary>
        public static bool CanJit()
        {
            try
            {
                UIntPtr size = (UIntPtr)65536u;
                IntPtr at = VirtualAllocFromApp(IntPtr.Zero, size, 0x3000, 0x04);   // reserve and commit, read and write
                if (at == IntPtr.Zero) return true;   // nothing learned: as before
                uint old;
                bool ok = VirtualProtectFromApp(at, size, 0x20, out old);   // read and execute
                if (!ok) Log.Write("javascript rapido: o telemovel nao deixa (" + Marshal.GetLastWin32Error() + ")");
                return ok;   // 64 KB kept: once a run
            }
            catch (Exception ex) { Log.Write("javascript rapido: " + ex.Message); return true; }
        }

        // The engine unloads the tabs behind (their pages load again when shown) as soon as 64 MB in one piece, 160 in all or a tenth of the
        // phone's limit is what is left. On a phone with memory to spare that is early, and people lose what they were doing in a tab: there
        // it hears of it at 40, 100 and a sixteenth, and until then only lets go of its caches. A small phone needs the engine's own numbers.
        private static int _most;

        private static void Tell(int largest, int free, int app, int limit)
        {
            // behind another app the limit is smaller, and the same numbers would empty every tab: while the app fits in it, the usual one counts
            _most = Math.Max(_most, limit);
            if (app < limit) limit = _most;
            if (limit >= 1300 && largest >= 40 && free >= 100 && limit - app >= Math.Max(limit / 16, 48))
            {
                largest = Math.Max(largest, 97);
                free = Math.Max(free, 241);
                app = Math.Min(app, limit - Math.Max(limit / 10, 64) * 3 / 2 - 1);
            }
            venetium_w10m_memory_status(largest, free, app, limit);
        }

        // every 2 s: a 32-bit process runs out of address space before memory, and the engine unloads background tabs by these numbers
        public static async void WatchMemory()
        {
            int turn = 0;
            Log.Write("memoria: o telemovel da " + (long)(MemoryManager.AppMemoryUsageLimit >> 20) + " MB a esta app");
            while (true)
            {
                await Task.Delay(2000);
                try
                {
                    if (_gone) return;
                    // the walk over the address space is thousands of calls: off the UI thread, which is the one that carries the touches
                    long[] space = await Task.Run(() =>
                    {
                        long big = 0, all = 0;
                        long at = 0x10000;
                        MemoryInfo m;
                        uint size = (uint)Marshal.SizeOf<MemoryInfo>();
                        while (at < 0x7FFF0000L && VirtualQuery(new IntPtr((int)at), out m, (UIntPtr)size) != UIntPtr.Zero)
                        {
                            long region = (long)m.RegionSize.ToUInt32();
                            if (region == 0) break;
                            if (m.State == 0x10000) { all += region; if (region > big) big = region; }
                            at += region;
                        }
                        return new[] { big, all };
                    });
                    long largest = space[0], free = space[1];
                    Tell((int)(largest >> 20), (int)(free >> 20), (int)(MemoryManager.AppMemoryUsage >> 20), (int)(MemoryManager.AppMemoryUsageLimit >> 20));
                    // one line every 20 s, and at once when the phone says memory is short: enough to see how the browser lives on 1 GB
                    string level = MemoryManager.AppMemoryUsageLevel.ToString();
                    if (++turn % 10 == 1 || level != "Low")
                        Log.Write("memoria: app " + (long)(MemoryManager.AppMemoryUsage >> 20) + " de " + (long)(MemoryManager.AppMemoryUsageLimit >> 20) + " MB (" + level + "), maior bloco livre " + (largest >> 20) + " MB, livre " + (free >> 20) + " MB");
                }
                catch (Exception ex) { Log.Write("memoria: " + ex.Message); return; }
            }
        }
    }

    // a line per event, straight to LocalState; copied to Pictures\Navegador logs (readable over USB) only when asked
    internal static class Log
    {
        private static readonly BlockingCollection<string> Lines = new BlockingCollection<string>();
        private static string _path;

        public static async Task StartAsync()
        {
            _path = Path.Combine(ApplicationData.Current.LocalFolder.Path, SiteConfig.Name + ".log");
            // the copies earlier versions made by themselves go once; from now on the log leaves only from the menu
            try
            {
                object done = ApplicationData.Current.LocalSettings.Values["oldLogGone"];
                if (!(done is bool))
                {
                    StorageFolder dir = await KnownFolders.PicturesLibrary.TryGetItemAsync("Navegador logs") as StorageFolder;
                    IStorageItem old = dir == null ? null : await dir.TryGetItemAsync(Path.GetFileName(_path));
                    if (old != null) await old.DeleteAsync(StorageDeleteOption.PermanentDelete);
                    ApplicationData.Current.LocalSettings.Values["oldLogGone"] = true;
                }
            }
            catch (Exception) { }
            // the previous run is kept in the app's folder, so a crash can still be read from the menu
            try { if (File.Exists(_path)) { File.Delete(_path + ".anterior"); File.Move(_path, _path + ".anterior"); } } catch (Exception) { }
            // one open file, flushed whenever the queue runs dry: opening it for every line cost more than the line.
            // Copied to Pictures only from the menu.
            var ignore = Task.Factory.StartNew(() =>
            {
                try
                {
                    using (FileStream file = new FileStream(_path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite))
                    using (StreamWriter writer = new StreamWriter(file))
                    {
                        foreach (string line in Lines.GetConsumingEnumerable())
                        {
                            writer.WriteLine(line);
                            if (Lines.Count == 0) writer.Flush();
                        }
                    }
                }
                catch (Exception) { }
            }, TaskCreationOptions.LongRunning);
        }

        public static void Write(string line)
        {
            Lines.Add(DateTime.Now.ToString("HH:mm:ss.fff") + "  " + line);
        }

        /// <summary>What went wrong, or null when the copy is there.</summary>
        public static async Task<string> CopyToPicturesAsync()
        {
            try
            {
                if (_path == null || !File.Exists(_path)) return "sem registo";
                StorageFolder dir = await KnownFolders.PicturesLibrary.CreateFolderAsync("Navegador logs", CreationCollisionOption.OpenIfExists);
                StorageFile dest = await dir.CreateFileAsync(Path.GetFileName(_path), CreationCollisionOption.ReplaceExisting);
                string text;
                using (FileStream file = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (StreamReader reader = new StreamReader(file)) text = reader.ReadToEnd();
                if (File.Exists(_path + ".anterior")) text = File.ReadAllText(_path + ".anterior") + "\n---- execucao atual ----\n" + text;
                await FileIO.WriteTextAsync(dest, text);
                return null;
            }
            catch (Exception ex) { return ex.GetType().Name + " " + ex.Message; }
        }
    }
}
