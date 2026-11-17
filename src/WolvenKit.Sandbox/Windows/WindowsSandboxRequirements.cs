namespace WolvenKit.Sandbox.Windows;

public static class WindowsSandboxRequirements
{
    public const string Unavailable =
        "Windows sandbox startup is disabled until AppContainer, Job Object and original archive file access are verified.";

    public static IReadOnlyList<string> ValidationCases { get; } = Array.AsReadOnly(new[]
    {
        "Read the selected fixture through the original archive file source.",
        "Deny reads of an existing canary and a second existing archive.",
        "Deny writes to the selected fixture and a protected host fixture.",
        "Deny IPv4 and IPv6 TCP and UDP access to proven host listeners.",
        "Keep the synthetic host environment sentinel out of the worker.",
        "Contain native crash and terminate all Job descendants on timeout or cancellation.",
        "Close the allowlisted inherited handles and reap the Job on disposal.",
        "Fail closed if AppContainer, Job assignment or file access cannot be established."
    });
}
