using System.IO.Pipes;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Threading;

namespace AiryView;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        // PDF隔離プロセスにはウィンドウやアプリのXAMLリソースが不要。
        if (args.Contains("--pdf-worker"))
        {
            try { return PdfWorker.Run(); }
            catch { return 1; }
        }

        if (args.All(arg => !arg.StartsWith("--", StringComparison.Ordinal)) &&
            FileLaunch.TryForwardToRunningInstance(args))
            return 0;

        return RunApplication();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int RunApplication()
    {
        var app = new App();
        app.InitializeComponent();
        return app.Run();
    }
}

internal static class FileLaunch
{
    // 同じWindowsセッションでも別ユーザーの起動が互いのファイル転送を奪わないようにする。
    private static readonly string InstanceOwner = WindowsIdentity.GetCurrent().User?.Value
        ?? throw new InvalidOperationException("Windowsユーザーを識別できませんでした。");
    internal static string MutexName => "Local\\AiryView.SingleInstance.v2." + InstanceOwner;
    internal static string PipeName => "AiryView.OpenFiles.v2." + InstanceOwner;

    [DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(int processId);

    internal static string[] ExistingPaths(IEnumerable<string> args) =>
        args.Where(File.Exists).Select(System.IO.Path.GetFullPath).ToArray();

    internal static bool TryForwardToRunningInstance(string[] args)
    {
        if (!Mutex.TryOpenExisting(MutexName, out var mutex)) return false;
        using (mutex)
        {
            // 起動・終了と重なった場合は通常の起動処理で再判定する。
            return ForwardFilesAsync(ExistingPaths(args), attempts: 1).GetAwaiter().GetResult();
        }
    }

    internal static async Task<bool> ForwardFilesAsync(string[] files, int attempts = 20, string? pipeName = null)
    {
        AllowSetForegroundWindow(-1);
        for (int attempt = 0; attempt < attempts; attempt++)
        {
            try
            {
                using var pipe = new NamedPipeClientStream(".", pipeName ?? PipeName,
                    PipeDirection.Out, PipeOptions.Asynchronous);
                await pipe.ConnectAsync(150).ConfigureAwait(false);
                using var writer = new BinaryWriter(pipe, System.Text.Encoding.UTF8, leaveOpen: true);
                writer.Write(files.Length);
                foreach (string file in files) writer.Write(file);
                writer.Flush();
                await pipe.FlushAsync().ConfigureAwait(false);
                return true;
            }
            catch (TimeoutException) { }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }

            if (attempt + 1 < attempts) await Task.Delay(100).ConfigureAwait(false);
        }
        return false;
    }
}