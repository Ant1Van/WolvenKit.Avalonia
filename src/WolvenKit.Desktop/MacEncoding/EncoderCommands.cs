#if WK_ENCODER_IPC
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using WolvenKit.Core.Compression;
using WolvenKit.Sandbox.Mac;

namespace WolvenKit.Desktop.MacEncoding;

[SupportedOSPlatform("macos")]
internal static class EncoderCommands
{
    internal static EncoderClient CreateClient()
    {
        var root = AppContext.BaseDirectory;
        using var resource = typeof(EncoderCommands).Assembly.GetManifestResourceStream("Encoder.SHA256")
            ?? throw new InvalidOperationException("The encoder manifest is missing.");
        using var reader = new StreamReader(resource);
        return new(new MacEncoderProcess(Path.Combine(root, "encoder", "wk-kraken-encoder"),
            Path.Combine(root, "wk-macos-supervisor"), Convert.FromHexString(reader.ReadToEnd().Trim())),
            TimeSpan.FromSeconds(45));
    }

    internal static int Run(string[] args)
    {
        using var cancellation = new CancellationTokenSource();
        ConsoleCancelEventHandler cancel = (_, e) => { e.Cancel = true; cancellation.Cancel(); };
        Console.CancelKeyPress += cancel;
        try
        {
            var client = CreateClient();
            var token = cancellation.Token;
            switch (args)
            {
#if WK_ENCODER_IPC_VALIDATION
                case ["--kraken-validate-ipc", var archive, var inputs, var scratch, var fixtures]:
                    EncoderValidation.RunAsync(archive, inputs, scratch, fixtures, token).GetAwaiter().GetResult();
                    break;
#endif
                case ["--kraken-encode", var source, var destination]:
                    if (string.Equals(Path.GetFullPath(source), Path.GetFullPath(destination),
                            StringComparison.OrdinalIgnoreCase))
                        throw new IOException("Choose a separate destination for encoded output.");
                    var bytes = ReadInput(source);
                    var payload = client.EncodeAsync(bytes, 4, token).GetAwaiter().GetResult();
                    WriterOperations.Publish(destination, output => output.Write(payload), token);
                    break;
                case ["--kraken-rewrite-cr2w", var input, var output]:
                    InstallWriterDecoder();
                    new WriterOperations(client).RewriteCr2wAsync(input, output, token).GetAwaiter().GetResult();
                    break;
                case ["--kraken-build-archive", var folder, var output]:
                    InstallWriterDecoder();
                    new WriterOperations(client).BuildArchiveAsync(folder, output, token).GetAwaiter().GetResult();
                    break;
                default:
                    throw new ArgumentException("Expected --kraken-encode, --kraken-rewrite-cr2w or --kraken-build-archive and input/output paths.");
            }
            return 0;
        }
        catch (OperationCanceledException) { return 130; }
        catch (Exception error)
        {
            Console.Error.WriteLine(error.Message);
            return 1;
        }
        finally { Console.CancelKeyPress -= cancel; }
    }

    private static byte[] ReadInput(string path)
    {
        using var source = File.OpenRead(path);
        var length = source.Length;
        if (length is <= 0 or > EncoderClient.MaxInput)
            throw new ArgumentOutOfRangeException(nameof(path), "Input exceeds the IPC v1 size range.");
        var input = new byte[(int)length];
        source.ReadExactly(input);
        if (source.ReadByte() != -1)
            throw new IOException("The encoder input changed while it was being read.");
        return input;
    }

    internal static void InstallWriterDecoder()
    {
        var library = NativeLibrary.Load(Path.Combine(AppContext.BaseDirectory,
            "worker", "native", "osx-arm64", "libwkcodec.dylib"));
        NativeLibrary.SetDllImportResolver(typeof(KrakenNative).Assembly,
            (name, _, _) => name == "kraken" ? library : IntPtr.Zero);
    }
}
#endif
