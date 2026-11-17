using WolvenKit.WindowsValidation;
using System.Text.Json;

try
{
    if (args is ["--w4-local-index", var path] && !OperatingSystem.IsWindows())
    {
        Console.WriteLine(JsonSerializer.Serialize(ArchiveIndexSmoke.Read(path)));
        return 0;
    }
    if (args is ["core-kraken"])
    {
        Console.WriteLine("BLOCKED: no approved Windows x64 decoder and compressed known-answer fixture in this package.");
        return 2;
    }
    if (args is ["--self-test"] && !OperatingSystem.IsWindows())
    {
        CoreRed4Smoke.VerifyNegativeControls();
        var damaged = Directory.CreateTempSubdirectory("wk-damaged-");
        try
        {
            foreach (var name in CoreRed4Smoke.FixtureNames)
            {
                var bytes = CoreRed4Smoke.ReadFixture(AppContext.BaseDirectory, name);
                bytes.AsSpan(0, 4).Clear();
                File.WriteAllBytes(Path.Combine(damaged.FullName, name), bytes);
            }
            Console.WriteLine(CoreRed4Smoke.ReadDamaged(damaged.FullName));
        }
        finally { damaged.Delete(recursive: true); }
        return 0;
    }
    if (args.Length != 0)
    {
        Console.Error.WriteLine("Usage: WolvenKit.WindowsCoreRed4Smoke [core-kraken]");
        return 1;
    }

    Console.WriteLine($"Process architecture: {System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture}");
    Console.WriteLine($"Runtime: {System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription}");
    Console.WriteLine(CoreRed4Smoke.Read());
    Console.WriteLine("PASS: Core/RED4 uncompressed smoke.");
    return 0;
}
catch (Exception error)
{
    Console.Error.WriteLine($"FAIL: {error.GetType().Name}: {error.Message}");
    return 1;
}
