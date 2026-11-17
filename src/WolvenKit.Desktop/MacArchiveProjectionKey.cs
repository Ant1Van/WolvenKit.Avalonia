using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace WolvenKit.Desktop;

internal static class MacArchiveProjectionKey
{
    private const string Security = "/System/Library/Frameworks/Security.framework/Security";
    private const string CoreFoundation = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
    private const int Missing = -25300, Duplicate = -25299;
    private static readonly byte[] Service = "local.wolvenkit.avalonia.archive-projection.v1"u8.ToArray();
    private static readonly byte[] Account = "hmac-sha256"u8.ToArray();

    // Called once before the Desktop starts accessing other platform services.
    public static byte[]? TryGetOrCreate(Action<string>? trace)
    {
        if (!OperatingSystem.IsMacOS() || RuntimeInformation.ProcessArchitecture != Architecture.Arm64) return null;
        var status = SecKeychainGetUserInteractionAllowed(out var previous);
        if (status != 0 || SecKeychainSetUserInteractionAllowed(0) != 0) return null;
        try
        {
            status = Find(out var key);
            if (status == Missing)
            {
                var candidate = RandomNumberGenerator.GetBytes(32);
                try
                {
                    status = SecKeychainAddGenericPassword(0, (uint)Service.Length, Service,
                        (uint)Account.Length, Account, (uint)candidate.Length, candidate, out var item);
                    if (item != 0) CFRelease(item);
                    if (status is 0 or Duplicate) status = Find(out key);
                }
                finally { CryptographicOperations.ZeroMemory(candidate); }
            }
            trace?.Invoke($"projection key status={status} available={key is not null}");
            return key;
        }
        finally { _ = SecKeychainSetUserInteractionAllowed(previous); }
    }

    private static int Find(out byte[]? key)
    {
        key = null;
        var status = SecKeychainFindGenericPassword(0, (uint)Service.Length, Service,
            (uint)Account.Length, Account, out var length, out var data, out var item);
        try
        {
            if (status == 0 && length == 32 && data != 0)
            {
                key = new byte[32];
                Marshal.Copy(data, key, 0, key.Length);
            }
            return status;
        }
        finally
        {
            if (data != 0) _ = SecKeychainItemFreeContent(0, data);
            if (item != 0) CFRelease(item);
        }
    }

    [DllImport(Security)] private static extern int SecKeychainGetUserInteractionAllowed(out byte allowed);
    [DllImport(Security)] private static extern int SecKeychainSetUserInteractionAllowed(byte allowed);
    [DllImport(Security)] private static extern int SecKeychainFindGenericPassword(nint keychain, uint serviceLength, byte[] service,
        uint accountLength, byte[] account, out uint length, out nint data, out nint item);
    [DllImport(Security)] private static extern int SecKeychainAddGenericPassword(nint keychain, uint serviceLength, byte[] service,
        uint accountLength, byte[] account, uint length, byte[] data, out nint item);
    [DllImport(Security)] private static extern int SecKeychainItemFreeContent(nint attributes, nint data);
    [DllImport(CoreFoundation)] private static extern void CFRelease(nint value);
}
