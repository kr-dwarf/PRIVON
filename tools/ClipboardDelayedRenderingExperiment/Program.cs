// Delayed rendering experiment (docs/app-connections.md §6). QA account only. Synthetic text only.
//
// It puts CF_UNICODETEXT on the clipboard with no data (delayed rendering) and writes one line each time Windows asks for it: the time and the
// process that had the clipboard open. The question for each supported app: is the request made only at paste, or does something read at copy time?
//
//   dotnet run --project tools/ClipboardDelayedRenderingExperiment -- <log file>
//   then, for each app: press Enter here to place the text, wait 10 seconds without touching anything, paste once in the app, press Enter again.

using System.Diagnostics;
using System.Runtime.InteropServices;

internal static class Program
{
    private const string Synthetic = "PRIVON-EXPERIMENT synthetic text 010-0000-0000";

    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length != 1)
        {
            Console.Error.WriteLine("Usage: ClipboardDelayedRenderingExperiment <log file>");
            return 2;
        }

        using var log = new StreamWriter(args[0], append: true) { AutoFlush = true };
        var window = new RenderWindow(line =>
        {
            var text = $"{DateTime.Now:HH:mm:ss.fff} {line}";
            Console.WriteLine(text);
            log.WriteLine(text);
        });

        var input = new Thread(() =>
        {
            while (true)
            {
                Console.WriteLine("Enter = place the text again; q = quit");
                if (Console.ReadLine() is null or "q") break;
                window.BeginInvoke(window.Place);
            }

            window.BeginInvoke(window.Close);
        })
        { IsBackground = true };

        window.HandleCreated += (_, _) => input.Start();
        Application.Run(new HiddenContext(window));
        return 0;
    }

    private sealed class HiddenContext : ApplicationContext
    {
        public HiddenContext(RenderWindow window)
        {
            window.FormClosed += (_, _) => ExitThread();
            _ = window.Handle;
        }
    }

    private sealed class RenderWindow(Action<string> write) : Form
    {
        private const int WmRenderFormat = 0x0305;
        private const int WmRenderAllFormats = 0x0306;
        private const int WmDestroyClipboard = 0x0307;
        private const uint CfUnicodeText = 13;

        public void Place()
        {
            if (!OpenClipboard(Handle)) { write("open failed"); return; }
            EmptyClipboard();
            SetClipboardData(CfUnicodeText, IntPtr.Zero);
            CloseClipboard();
            write("placed (no data yet)");
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WmRenderFormat && (uint)m.WParam == CfUnicodeText)
            {
                write($"render asked by: {Opener()}");
                Render();
            }
            else if (m.Msg == WmRenderAllFormats)
            {
                write("render all formats (this process is ending)");
                if (OpenClipboard(Handle))
                {
                    Render();
                    CloseClipboard();
                }
            }
            else if (m.Msg == WmDestroyClipboard)
            {
                write("emptied by another copy");
            }

            base.WndProc(ref m);
        }

        private static void Render()
        {
            var bytes = System.Text.Encoding.Unicode.GetBytes(Synthetic + "\0");
            var handle = GlobalAlloc(0x0002, (nuint)bytes.Length);
            if (handle == IntPtr.Zero) return;
            var pointer = GlobalLock(handle);
            Marshal.Copy(bytes, 0, pointer, bytes.Length);
            GlobalUnlock(handle);
            SetClipboardData(CfUnicodeText, handle);
        }

        private static string Opener()
        {
            var opener = GetOpenClipboardWindow();
            if (opener == IntPtr.Zero) return "unknown (no window)";
            GetWindowThreadProcessId(opener, out uint id);
            try { return $"{Process.GetProcessById((int)id).ProcessName} ({id})"; }
            catch (ArgumentException) { return $"process {id}"; }
        }

        [DllImport("user32.dll")] private static extern bool OpenClipboard(IntPtr owner);
        [DllImport("user32.dll")] private static extern bool EmptyClipboard();
        [DllImport("user32.dll")] private static extern bool CloseClipboard();
        [DllImport("user32.dll")] private static extern IntPtr SetClipboardData(uint format, IntPtr handle);
        [DllImport("user32.dll")] private static extern IntPtr GetOpenClipboardWindow();
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);
        [DllImport("kernel32.dll")] private static extern IntPtr GlobalAlloc(uint flags, nuint bytes);
        [DllImport("kernel32.dll")] private static extern IntPtr GlobalLock(IntPtr handle);
        [DllImport("kernel32.dll")] private static extern bool GlobalUnlock(IntPtr handle);
    }
}
